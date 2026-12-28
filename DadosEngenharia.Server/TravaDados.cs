using System.Collections.Concurrent;

namespace DadosEngenharia.Server;

// No Linux a trava de registro pertence ao processo. Serializar também as
// requisições locais por diretório antes de abrir qualquer descritor do arquivo de trava.
internal sealed class TravaDados : IDisposable
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locais = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly FileStream arquivo;

    private TravaDados(string pastaNormalizada, CancellationToken ct)
    {
        Directory.CreateDirectory(pastaNormalizada);
        arquivo = new FileStream(Path.Combine(pastaNormalizada, ".simulacao.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            if (OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException();
            for (int tentativa = 0; ; tentativa++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    arquivo.Lock(0, 1);
                    break;
                }
                catch (IOException) when (tentativa < 500)
                {
                    Thread.Sleep(20);
                }
            }
        }
        catch
        {
            arquivo.Dispose();
            throw;
        }
    }

    public static T Executar<T>(string pasta, Func<TravaDados, T> acao, CancellationToken ct = default)
    {
        var pastaNormalizada = Path.GetFullPath(pasta);
        var local = Locais.GetOrAdd(pastaNormalizada, static _ => new SemaphoreSlim(1, 1));
        local.Wait(ct);
        try
        {
            using var trava = new TravaDados(pastaNormalizada, ct);
            return acao(trava);
        }
        finally
        {
            local.Release();
        }
    }

    public static void Executar(string pasta, Action<TravaDados> acao, CancellationToken ct = default)
    {
        Executar<object?>(pasta, trava =>
        {
            acao(trava);
            return null;
        }, ct);
    }

    // Chamar sob a trava de estado, que serializa as limpezas locais no Linux.
    // Não esperar pelo ETL com o estado bloqueado.
    internal FileStream? TentarBloquearProcessamento()
    {
        var pasta = Path.GetDirectoryName(arquivo.Name)!;
        var fluxo = new FileStream(Path.Combine(pasta, ".processamento.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            if (OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException();
            fluxo.Lock(0, 1);
            return fluxo;
        }
        catch (IOException)
        {
            fluxo.Dispose();
            return null;
        }
        catch
        {
            fluxo.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        arquivo.Dispose();
    }
}
