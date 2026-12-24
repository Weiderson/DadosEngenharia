using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DadosEngenharia.Server.Models;
using Microsoft.Net.Http.Headers;
using Parquet;
using Parquet.Schema;
using Parquet.Serialization;

namespace DadosEngenharia.Server;

internal readonly record struct VersaoArquivo(long Ticks, long Tamanho);

internal sealed record RespostaPainel(
    EntityTagHeaderValue ETag,
    PainelTelemetria? Painel);

internal sealed record RespostaRegistros(
    EntityTagHeaderValue ETag,
    IList<RegistrosParquet>? Registros);

// Lê o Parquet com fechamento rápido do descritor (A-01) e mantém índice compacto em memória
// por versão do arquivo, invalidando automaticamente em nova publicação ou limpeza.
public sealed class RepositorioParquet(ArmazenamentoDados armazenamento)
{
    private const int LimiteUltimosRegistros = 15;
    private const int LimiteSerieGrafico = 30;
    private static readonly StringComparer ComparadorEquipamento =
        StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), ignoreCase: false);

    private readonly SemaphoreSlim sincronizacaoCache = new(1, 1);
    private IndicePainel? cache;

    public void InvalidarCache()
    {
        Volatile.Write(ref cache, null);
    }

    internal async Task<RespostaRegistros> ObterTodosRegistrosAsync(
        Func<EntityTagHeaderValue, bool> etagCorresponde,
        CancellationToken ct)
    {
        var (versao, conteudo) = await LerSnapshotSeNecessarioAsync(
            v => CriarETagVersao(v),
            etagCorresponde,
            ct);
        var tag = CriarETagVersao(versao);
        if (conteudo is null)
            return new(tag, null);

        await using (conteudo)
        {
            var resultado = await ParquetSerializer.DeserializeAsync<RegistrosParquet>(conteudo, cancellationToken: ct);
            return new(tag, resultado.Data);
        }
    }

    internal async Task<RespostaPainel> ObterPainelAsync(
        string? equipamento,
        string? sensor,
        Func<EntityTagHeaderValue, bool> etagCorresponde,
        CancellationToken ct)
    {
        var indice = await ObterOuIndexarAsync(ct);
        var (eqEfetivo, snEfetivo, serie) = indice.SelecionarSerie(equipamento, sensor);
        var tag = CriarETagPainel(indice.Versao, eqEfetivo, snEfetivo);

        if (etagCorresponde(tag))
            return new(tag, null);

        var painel = new PainelTelemetria(
            indice.TotalRegistros,
            indice.ResumoSensores,
            indice.UltimosRegistros,
            eqEfetivo,
            snEfetivo,
            serie);
        return new(tag, painel);
    }

    private async Task<IndicePainel> ObterOuIndexarAsync(CancellationToken ct)
    {
        var versaoAtual = ObterVersaoArquivo(ct);
        var atual = Volatile.Read(ref cache);
        if (atual is not null && atual.Versao == versaoAtual)
            return atual;

        await sincronizacaoCache.WaitAsync(ct);
        try
        {
            var (versaoLida, conteudo) = await LerSnapshotSeNecessarioAsync(
                v => CriarETagVersao(v),
                _ => false,
                ct);

            atual = Volatile.Read(ref cache);
            if (atual is not null && atual.Versao == versaoLida)
            {
                if (conteudo is not null) await conteudo.DisposeAsync();
                return atual;
            }

            if (conteudo is null)
                throw new FileNotFoundException("Arquivo Parquet não encontrado.", armazenamento.ArquivoParquet);

            await using (conteudo)
            {
                var novoIndice = await IndexarParquetAsync(versaoLida, conteudo, ct);
                Volatile.Write(ref cache, novoIndice);
                return novoIndice;
            }
        }
        finally
        {
            sincronizacaoCache.Release();
        }
    }

    private VersaoArquivo ObterVersaoArquivo(CancellationToken ct)
    {
        try
        {
            using var str = AbrirVersao(ct);
            var ticks = File.GetLastWriteTimeUtc(str.SafeFileHandle).Ticks;
            return new VersaoArquivo(ticks, str.Length);
        }
        catch (FileNotFoundException)
        {
            InvalidarCache();
            throw;
        }
    }

    private async Task<(VersaoArquivo Versao, MemoryStream? Conteudo)> LerSnapshotSeNecessarioAsync(
        Func<VersaoArquivo, EntityTagHeaderValue> gerarTag,
        Func<EntityTagHeaderValue, bool> etagCorresponde,
        CancellationToken ct)
    {
        try
        {
            // Copia os bytes e fecha o descritor imediatamente para não bloquear os.replace() no Windows.
            await using var str = AbrirVersao(ct);
            var ticks = File.GetLastWriteTimeUtc(str.SafeFileHandle).Ticks;
            var tamanho = str.Length;
            var versao = new VersaoArquivo(ticks, tamanho);
            var tag = gerarTag(versao);

            if (etagCorresponde(tag))
                return (versao, null);

            var capacidade = tamanho is > 0 and <= int.MaxValue ? (int)tamanho : 0;
            var buffer = new MemoryStream(capacidade);
            try
            {
                await str.CopyToAsync(buffer, ct);
                buffer.Position = 0;
                return (versao, buffer);
            }
            catch
            {
                await buffer.DisposeAsync();
                throw;
            }
        }
        catch (FileNotFoundException)
        {
            InvalidarCache();
            throw;
        }
    }

    private FileStream AbrirVersao(CancellationToken ct)
    {
        using var trava = TravaDados.Adquirir(armazenamento.PastaBase, ct);
        return new FileStream(armazenamento.ArquivoParquet, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
    }

    private static EntityTagHeaderValue CriarETagVersao(VersaoArquivo versao) =>
        new($"\"{versao.Ticks:x}-{versao.Tamanho:x}\"", isWeak: true);

    private static EntityTagHeaderValue CriarETagPainel(
        VersaoArquivo versao, string? equipamento, string? sensor)
    {
        var bytes = Encoding.UTF8.GetBytes($"{equipamento ?? ""}\0{sensor ?? ""}");
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
        return new($"\"{versao.Ticks:x}-{versao.Tamanho:x}-{hash}\"", isWeak: true);
    }

    private static async Task<IndicePainel> IndexarParquetAsync(
        VersaoArquivo versao, MemoryStream stream, CancellationToken ct)
    {
        await using var reader = await ParquetReader.CreateAsync(stream, cancellationToken: ct);
        var campos = reader.Schema.GetDataFields()
            .ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

        campos.TryGetValue("Id", out var fId);
        campos.TryGetValue("DataHora", out var fDataHora);
        campos.TryGetValue("Equipamento", out var fEquipamento);
        campos.TryGetValue("Sensor", out var fSensor);
        campos.TryGetValue("Grandeza", out var fGrandeza);
        campos.TryGetValue("Unidade", out var fUnidade);
        campos.TryGetValue("Valor", out var fValor);
        campos.TryGetValue("ValorReferencia", out var fValorRef);
        campos.TryGetValue("DesvioReferencia", out var fDesvioRef);

        int total = 0;
        var ultimosGlobal = new PriorityQueue<RegistrosParquet, long>();
        var seriesGlobal = new Dictionary<(string Equipamento, string Sensor), PriorityQueue<RegistrosParquet, long>>();

        for (int g = 0; g < reader.RowGroupCount; g++)
        {
            ct.ThrowIfCancellationRequested();
            using var rg = reader.OpenRowGroupReader(g);
            var nLinhas = checked((int)rg.RowCount);
            if (nLinhas == 0) continue;
            total += nLinhas;

            var colId = await LerLongOpcionalAsync(rg, fId, nLinhas, ct);
            var colEq = await LerStringOpcionalAsync(rg, fEquipamento, nLinhas, ct);
            var colSn = await LerStringOpcionalAsync(rg, fSensor, nLinhas, ct);

            // Seleciona apenas os índices necessários neste RowGroup antes de ler colunas de payload
            // e materializar objetos RegistrosParquet (reduz drasticamente alocações em 24h).
            var topUltimos = new PriorityQueue<int, long>();
            var topSeries = new Dictionary<(string Equipamento, string Sensor), PriorityQueue<int, long>>();

            for (int i = 0; i < nLinhas; i++)
            {
                var id = colId?[i] ?? (long)(total - nLinhas + i + 1);
                InserirTopK(topUltimos, i, id, LimiteUltimosRegistros);

                var eq = colEq?[i] ?? string.Empty;
                var sn = colSn?[i] ?? string.Empty;
                var chave = (eq, sn);
                if (!topSeries.TryGetValue(chave, out var fila))
                {
                    fila = new PriorityQueue<int, long>();
                    topSeries[chave] = fila;
                }
                InserirTopK(fila, i, id, LimiteSerieGrafico);
            }

            var indicesNecessarios = new HashSet<int>();
            var listaUltimosIdx = new List<(int Idx, long Id)>(topUltimos.Count);
            while (topUltimos.TryDequeue(out var idx, out var id))
            {
                indicesNecessarios.Add(idx);
                listaUltimosIdx.Add((idx, id));
            }

            var listasSeriesIdx = new Dictionary<(string, string), List<(int Idx, long Id)>>(topSeries.Count);
            foreach (var (chave, fila) in topSeries)
            {
                var lista = new List<(int Idx, long Id)>(fila.Count);
                while (fila.TryDequeue(out var idx, out var id))
                {
                    indicesNecessarios.Add(idx);
                    lista.Add((idx, id));
                }
                listasSeriesIdx[chave] = lista;
            }

            var colDataHora = await LerDateTimeOpcionalAsync(rg, fDataHora, nLinhas, ct);
            var colGrandeza = await LerStringOpcionalAsync(rg, fGrandeza, nLinhas, ct);
            var colUnidade = await LerStringOpcionalAsync(rg, fUnidade, nLinhas, ct);
            var colValor = await LerDoubleOpcionalAsync(rg, fValor, nLinhas, ct);
            var colValorRef = await LerDoubleOpcionalAsync(rg, fValorRef, nLinhas, ct);
            var colDesvioRef = await LerDoubleOpcionalAsync(rg, fDesvioRef, nLinhas, ct);

            var materializados = new Dictionary<int, RegistrosParquet>(indicesNecessarios.Count);
            foreach (var idx in indicesNecessarios)
            {
                materializados[idx] = new RegistrosParquet
                {
                    Id = colId?[idx],
                    DataHora = colDataHora?[idx],
                    Equipamento = colEq?[idx] ?? string.Empty,
                    Sensor = colSn?[idx] ?? string.Empty,
                    Grandeza = colGrandeza?[idx] ?? string.Empty,
                    Unidade = colUnidade?[idx] ?? string.Empty,
                    Valor = colValor?[idx],
                    ValorReferencia = colValorRef?[idx],
                    DesvioReferencia = colDesvioRef?[idx],
                };
            }

            foreach (var (idx, id) in listaUltimosIdx)
                InserirTopK(ultimosGlobal, materializados[idx], id, LimiteUltimosRegistros);

            foreach (var (chave, lista) in listasSeriesIdx)
            {
                if (!seriesGlobal.TryGetValue(chave, out var filaGlobal))
                {
                    filaGlobal = new PriorityQueue<RegistrosParquet, long>();
                    seriesGlobal[chave] = filaGlobal;
                }
                foreach (var (idx, id) in lista)
                    InserirTopK(filaGlobal, materializados[idx], id, LimiteSerieGrafico);
            }
        }

        var ultimosOrdenados = ExtrairOrdenado(ultimosGlobal, decrescente: true);
        var seriesOrdenadas = new Dictionary<(string Equipamento, string Sensor), IReadOnlyList<RegistrosParquet>>(seriesGlobal.Count);
        var resumo = new List<RegistrosParquet>(seriesGlobal.Count);

        foreach (var (chave, fila) in seriesGlobal)
        {
            var pontos = ExtrairOrdenado(fila, decrescente: false);
            seriesOrdenadas[chave] = pontos;
            if (pontos.Count > 0)
                resumo.Add(pontos[^1]);
        }

        resumo.Sort((a, b) =>
        {
            var cmpEq = ComparadorEquipamento.Compare(a.Equipamento ?? string.Empty, b.Equipamento ?? string.Empty);
            return cmpEq != 0
                ? cmpEq
                : ComparadorEquipamento.Compare(a.Sensor ?? string.Empty, b.Sensor ?? string.Empty);
        });

        return new IndicePainel(versao, total, resumo, ultimosOrdenados, seriesOrdenadas);
    }

    private static async Task<long?[]?> LerLongOpcionalAsync(
        ParquetRowGroupReader rg, DataField? field, int nLinhas, CancellationToken ct)
    {
        if (field is null) return null;
        var dados = new long?[nLinhas];
        await rg.ReadAsync(field, dados.AsMemory(), cancellationToken: ct);
        return dados;
    }

    private static async Task<string?[]?> LerStringOpcionalAsync(
        ParquetRowGroupReader rg, DataField? field, int nLinhas, CancellationToken ct)
    {
        if (field is null) return null;
        var dados = new string?[nLinhas];
        await rg.ReadAsync(field, dados.AsMemory(), cancellationToken: ct);
        return dados;
    }

    private static async Task<double?[]?> LerDoubleOpcionalAsync(
        ParquetRowGroupReader rg, DataField? field, int nLinhas, CancellationToken ct)
    {
        if (field is null) return null;
        var dados = new double?[nLinhas];
        await rg.ReadAsync(field, dados.AsMemory(), cancellationToken: ct);
        return dados;
    }

    private static async Task<DateTime?[]?> LerDateTimeOpcionalAsync(
        ParquetRowGroupReader rg, DataField? field, int nLinhas, CancellationToken ct)
    {
        if (field is null) return null;
        var dados = new DateTime?[nLinhas];
        await rg.ReadAsync(field, dados.AsMemory(), cancellationToken: ct);
        for (int i = 0; i < dados.Length; i++)
        {
            if (dados[i] is { } dt && dt.Kind == DateTimeKind.Unspecified)
                dados[i] = DateTime.SpecifyKind(dt, DateTimeKind.Local);
        }
        return dados;
    }

    private static void InserirTopK<T>(PriorityQueue<T, long> fila, T item, long chave, int limite)
    {
        if (fila.Count < limite)
        {
            fila.Enqueue(item, chave);
            return;
        }
        if (fila.TryPeek(out _, out var menor) && chave > menor)
            fila.EnqueueDequeue(item, chave);
    }

    private static List<RegistrosParquet> ExtrairOrdenado(
        PriorityQueue<RegistrosParquet, long> fila, bool decrescente)
    {
        var itens = new List<(RegistrosParquet Reg, long Id)>(fila.Count);
        while (fila.TryDequeue(out var reg, out var id))
            itens.Add((reg, id));
        itens.Sort((a, b) => decrescente ? b.Id.CompareTo(a.Id) : a.Id.CompareTo(b.Id));
        var resultado = new List<RegistrosParquet>(itens.Count);
        foreach (var (reg, _) in itens)
            resultado.Add(reg);
        return resultado;
    }

    private sealed class IndicePainel(
        VersaoArquivo versao,
        int totalRegistros,
        IReadOnlyList<RegistrosParquet> resumoSensores,
        IReadOnlyList<RegistrosParquet> ultimosRegistros,
        Dictionary<(string Equipamento, string Sensor), IReadOnlyList<RegistrosParquet>> series)
    {
        public VersaoArquivo Versao { get; } = versao;
        public int TotalRegistros { get; } = totalRegistros;
        public IReadOnlyList<RegistrosParquet> ResumoSensores { get; } = resumoSensores;
        public IReadOnlyList<RegistrosParquet> UltimosRegistros { get; } = ultimosRegistros;

        public (string? Equipamento, string? Sensor, IReadOnlyList<RegistrosParquet> Serie) SelecionarSerie(
            string? equipamento, string? sensor)
        {
            if (!string.IsNullOrEmpty(equipamento) && !string.IsNullOrEmpty(sensor) &&
                series.TryGetValue((equipamento, sensor), out var serieSolicitada))
            {
                return (equipamento, sensor, serieSolicitada);
            }

            if (ResumoSensores.Count > 0)
            {
                var primeiro = ResumoSensores[0];
                var eq = primeiro.Equipamento ?? string.Empty;
                var sn = primeiro.Sensor ?? string.Empty;
                return (eq, sn, series.TryGetValue((eq, sn), out var fallback) ? fallback : []);
            }

            return (null, null, []);
        }
    }
}
