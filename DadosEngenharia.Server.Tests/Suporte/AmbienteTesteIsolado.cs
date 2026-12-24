using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace DadosEngenharia.Server.Tests.Suporte;

internal sealed class RelogioFalso : TimeProvider
{
    private long ticksUtc;

    public RelogioFalso(DateTimeOffset? instanteInicial = null)
    {
        ticksUtc = (instanteInicial ?? new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero)).UtcTicks;
    }

    public override DateTimeOffset GetUtcNow() =>
        new(Interlocked.Read(ref ticksUtc), TimeSpan.Zero);

    public void Avancar(TimeSpan delta) =>
        Interlocked.Add(ref ticksUtc, delta.Ticks);

    public void Definir(DateTimeOffset instante) =>
        Interlocked.Exchange(ref ticksUtc, instante.UtcTicks);
}

internal sealed class PastaTesteIsolada : IDisposable
{
    public string Caminho { get; }
    public ArmazenamentoDados Armazenamento { get; }

    public PastaTesteIsolada()
    {
        Caminho = Path.Combine(Path.GetTempPath(), $"dadoseng_xunit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Caminho);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Dados:PastaBase"] = Caminho
            })
            .Build();

        Armazenamento = new ArmazenamentoDados(new AmbienteWebFalso(Caminho), config);
        Armazenamento.GarantirPastaBase();
    }

    public void AtualizarHeartbeat(string nomeArquivo, DateTime instanteUtc)
    {
        var caminho = Armazenamento.Caminho(nomeArquivo);
        File.WriteAllText(caminho, string.Empty);
        File.SetLastWriteTimeUtc(caminho, instanteUtc);
    }

    public void AtualizarAmbosHeartbeats(DateTime instanteUtc)
    {
        AtualizarHeartbeat("coletor.online", instanteUtc);
        AtualizarHeartbeat("processador.online", instanteUtc);
    }

    public void RemoverHeartbeat(string nomeArquivo)
    {
        File.Delete(Armazenamento.Caminho(nomeArquivo));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Caminho))
                Directory.Delete(Caminho, recursive: true);
        }
        catch (IOException)
        {
            // Ignora erro transitório na limpeza de pasta temporária.
        }
    }

    private sealed class AmbienteWebFalso(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DadosEngenharia.Server.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
