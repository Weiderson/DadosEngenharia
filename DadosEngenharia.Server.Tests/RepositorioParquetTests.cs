using DadosEngenharia.Server.Models;
using DadosEngenharia.Server.Tests.Suporte;
using Parquet.Serialization;

namespace DadosEngenharia.Server.Tests;

public sealed class RepositorioParquetTests : IDisposable
{
    private sealed class RegistroLegado7Colunas
    {
        public long? Id { get; set; }
        public DateTime? DataHora { get; set; }
        public string? Equipamento { get; set; }
        public string? Sensor { get; set; }
        public string? Grandeza { get; set; }
        public string? Unidade { get; set; }
        public double? Valor { get; set; }
    }

    private readonly PastaTesteIsolada pasta = new();
    private readonly RepositorioParquet repositorio;

    public RepositorioParquetTests()
    {
        repositorio = new RepositorioParquet(pasta.Armazenamento);
    }

    public void Dispose() => pasta.Dispose();

    private async Task EscreverParquetCompletoAsync(IReadOnlyList<RegistrosParquet> linhas, DateTime? mtimeUtc = null)
    {
        var tmp = pasta.Armazenamento.ArquivoParquet + ".tmp";
        await ParquetSerializer.SerializeAsync(linhas, tmp);
        if (mtimeUtc.HasValue)
            File.SetLastWriteTimeUtc(tmp, mtimeUtc.Value);
        File.Move(tmp, pasta.Armazenamento.ArquivoParquet, overwrite: true);
    }

    private async Task EscreverParquetLegado7ColunasAsync()
    {
        var dt = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Unspecified);
        var linhasLegado = new[]
        {
            new RegistroLegado7Colunas { Id = 1, DataHora = dt, Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = 1450.25 },
            new RegistroLegado7Colunas { Id = 2, DataHora = dt.AddSeconds(2), Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = null }
        };
        await ParquetSerializer.SerializeAsync(linhasLegado, pasta.Armazenamento.ArquivoParquet);
    }

    [Fact]
    public async Task ObterPainelAsync_LimitesOrdenacaoFallbackETagECachePorVersao()
    {
        var baseDt = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Local);
        var linhas = new List<RegistrosParquet>();
        long id = 1;
        // 35 leituras para Forno 01 (deve truncar série do gráfico em 30)
        for (int i = 0; i < 35; i++)
        {
            linhas.Add(new RegistrosParquet
            {
                Id = id++,
                DataHora = baseDt.AddSeconds(i * 2),
                Equipamento = "Forno 01",
                Sensor = "TT-01",
                Grandeza = "Temperatura",
                Unidade = "°C",
                Valor = 1460.0 + i,
                ValorReferencia = 1465.0,
                DesvioReferencia = (1460.0 + i) - 1465.0
            });
        }
        // 4 leituras para Bancada Zero (1º em ordem alfabética pt-BR)
        for (int i = 0; i < 4; i++)
        {
            linhas.Add(new RegistrosParquet
            {
                Id = id++,
                DataHora = baseDt.AddSeconds(80 + i * 2),
                Equipamento = "Bancada Zero",
                Sensor = "Z-01",
                Grandeza = "Diferencial",
                Unidade = "Pa",
                Valor = -0.5 + i * 0.25,
                ValorReferencia = 0.0,
                DesvioReferencia = -0.5 + i * 0.25
            });
        }

        await EscreverParquetCompletoAsync(linhas, new DateTime(2026, 12, 24, 15, 5, 0, DateTimeKind.Utc));

        // 1. Consulta específica Forno 01
        var r1 = await repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None);
        Assert.NotNull(r1.Painel);
        Assert.Equal(39, r1.Painel.TotalRegistros);
        Assert.Equal(2, r1.Painel.ResumoSensores.Count);
        Assert.Equal("Bancada Zero", r1.Painel.ResumoSensores[0].Equipamento);
        Assert.Equal("Forno 01", r1.Painel.ResumoSensores[1].Equipamento);
        Assert.Equal(15, r1.Painel.UltimosRegistros.Count);
        Assert.Equal(39, r1.Painel.UltimosRegistros[0].Id); // decrescente
        Assert.Equal(25, r1.Painel.UltimosRegistros[^1].Id);
        Assert.Equal(30, r1.Painel.SerieGrafico.Count);
        Assert.Equal(6, r1.Painel.SerieGrafico[0].Id); // crescente (últimas 30 de 1..35)
        Assert.Equal(35, r1.Painel.SerieGrafico[^1].Id);

        // 2. ETag correspondente devolve Painel == null (304)
        var r304 = await repositorio.ObterPainelAsync("Forno 01", "TT-01", tag => tag.Equals(r1.ETag), CancellationToken.None);
        Assert.Null(r304.Painel);
        Assert.Equal(r1.ETag, r304.ETag);

        // 3. Troca de sensor muda ETag e serve série do cache
        var r2 = await repositorio.ObterPainelAsync("Bancada Zero", "Z-01", tag => tag.Equals(r1.ETag), CancellationToken.None);
        Assert.NotNull(r2.Painel);
        Assert.NotEqual(r1.ETag, r2.ETag);
        Assert.Equal(4, r2.Painel.SerieGrafico.Count);
        Assert.Equal(0.0, r2.Painel.SerieGrafico[0].ValorReferencia);

        // 4. Fallback quando sensor solicitado não existe -> primeiro em ordem alfabética (Bancada Zero)
        var rFallback = await repositorio.ObterPainelAsync("Inexistente", "X", _ => false, CancellationToken.None);
        Assert.NotNull(rFallback.Painel);
        Assert.Equal("Bancada Zero", rFallback.Painel.EquipamentoSelecionado);
        Assert.Equal("Z-01", rFallback.Painel.SensorSelecionado);
    }

    [Fact]
    public async Task InvalidacaoDeCache_PorNovaPublicacao_PorRemocao_EPorInvalidacaoExplicita()
    {
        var dt = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Local);
        var mtime1 = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Utc);
        await EscreverParquetCompletoAsync([
            new RegistrosParquet { Id = 1, DataHora = dt, Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = 1465.0, ValorReferencia = 1465.0, DesvioReferencia = 0.0 }
        ], mtime1);

        var r1 = await repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None);
        Assert.Equal(1, r1.Painel!.TotalRegistros);

        // Nova publicação com mtime/tamanho distintos invalida o cache automaticamente
        await EscreverParquetCompletoAsync([
            new RegistrosParquet { Id = 1, DataHora = dt, Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = 1465.0, ValorReferencia = 1465.0, DesvioReferencia = 0.0 },
            new RegistrosParquet { Id = 2, DataHora = dt.AddSeconds(2), Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = 1470.0, ValorReferencia = 1465.0, DesvioReferencia = 5.0 }
        ], mtime1.AddSeconds(5));

        var r2 = await repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None);
        Assert.Equal(2, r2.Painel!.TotalRegistros);
        Assert.NotEqual(r1.ETag, r2.ETag);

        // Invalidação explícita funciona e reindexa limpamente
        repositorio.InvalidarCache();
        var r3 = await repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None);
        Assert.Equal(2, r3.Painel!.TotalRegistros);

        // Remoção do arquivo invalida o cache e lança FileNotFoundException
        File.Delete(pasta.Armazenamento.ArquivoParquet);
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None));
    }

    [Fact]
    public async Task ParquetLegado7ColunasEValoresNulos_PreservaNulosSemConverterParaZero()
    {
        await EscreverParquetLegado7ColunasAsync();

        var painelResp = await repositorio.ObterPainelAsync("Forno 01", "TT-01", _ => false, CancellationToken.None);
        var painel = painelResp.Painel!;
        Assert.Equal(2, painel.TotalRegistros);
        Assert.Equal(1450.25, painel.SerieGrafico[0].Valor);
        Assert.Null(painel.SerieGrafico[0].ValorReferencia);
        Assert.Null(painel.SerieGrafico[0].DesvioReferencia);
        Assert.Null(painel.SerieGrafico[1].Valor);
        Assert.Null(painel.SerieGrafico[1].ValorReferencia);
        Assert.Null(painel.SerieGrafico[1].DesvioReferencia);

        var todosResp = await repositorio.ObterTodosRegistrosAsync(_ => false, CancellationToken.None);
        Assert.NotNull(todosResp.Registros);
        Assert.Equal(2, todosResp.Registros.Count);
        Assert.Equal(1450.25, todosResp.Registros[0].Valor);
        Assert.Null(todosResp.Registros[1].Valor);
        Assert.Null(todosResp.Registros[0].ValorReferencia);

        // ETag correspondente em ObterTodosRegistrosAsync retorna Registros == null (304)
        var todos304 = await repositorio.ObterTodosRegistrosAsync(tag => tag.Equals(todosResp.ETag), CancellationToken.None);
        Assert.Null(todos304.Registros);
        Assert.Equal(todosResp.ETag, todos304.ETag);
    }

    [Fact]
    public async Task ReferenciaZeroEMedicaoNula_PreservaZeroENuloSimultaneamente()
    {
        var dt = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Local);
        await EscreverParquetCompletoAsync([
            new RegistrosParquet { Id = 1, DataHora = dt, Equipamento = "Bancada Zero", Sensor = "Z-01", Grandeza = "Diferencial", Unidade = "Pa", Valor = 0.0, ValorReferencia = 0.0, DesvioReferencia = 0.0 },
            new RegistrosParquet { Id = 2, DataHora = dt.AddSeconds(2), Equipamento = "Bancada Zero", Sensor = "Z-01", Grandeza = "Diferencial", Unidade = "Pa", Valor = null, ValorReferencia = 0.0, DesvioReferencia = null },
            new RegistrosParquet { Id = 3, DataHora = dt.AddSeconds(4), Equipamento = "Bancada Zero", Sensor = "Z-01", Grandeza = "Diferencial", Unidade = "Pa", Valor = 1.25, ValorReferencia = null, DesvioReferencia = null }
        ]);

        var resp = await repositorio.ObterPainelAsync("Bancada Zero", "Z-01", _ => false, CancellationToken.None);
        var serie = resp.Painel!.SerieGrafico;

        Assert.Equal(0.0, serie[0].Valor);
        Assert.Equal(0.0, serie[0].ValorReferencia);
        Assert.Equal(0.0, serie[0].DesvioReferencia);

        Assert.Null(serie[1].Valor);
        Assert.Equal(0.0, serie[1].ValorReferencia);
        Assert.Null(serie[1].DesvioReferencia);

        Assert.Equal(1.25, serie[2].Valor);
        Assert.Null(serie[2].ValorReferencia);
        Assert.Null(serie[2].DesvioReferencia);
    }

    [Fact]
    public async Task LeiturasConcorrentesNoCache_RetornamResultadosConsistentesSemErro()
    {
        var dt = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Local);
        await EscreverParquetCompletoAsync([
            new RegistrosParquet { Id = 1, DataHora = dt, Equipamento = "Forno 01", Sensor = "TT-01", Grandeza = "Temperatura", Unidade = "°C", Valor = 1467.5, ValorReferencia = 1465.0, DesvioReferencia = 2.5 },
            new RegistrosParquet { Id = 2, DataHora = dt, Equipamento = "Forno 02", Sensor = "TT-02", Grandeza = "Temperatura", Unidade = "°C", Valor = 1420.0, ValorReferencia = 1425.0, DesvioReferencia = -5.0 }
        ]);

        var tarefas = Enumerable.Range(0, 12).Select(i =>
            repositorio.ObterPainelAsync(
                i % 2 == 0 ? "Forno 01" : "Forno 02",
                i % 2 == 0 ? "TT-01" : "TT-02",
                _ => false,
                CancellationToken.None));

        var resultados = await Task.WhenAll(tarefas);
        Assert.All(resultados, r => Assert.Equal(2, r.Painel!.TotalRegistros));
    }
}
