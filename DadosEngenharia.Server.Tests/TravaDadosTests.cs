using DadosEngenharia.Server.Tests.Suporte;

namespace DadosEngenharia.Server.Tests;

public sealed class TravaDadosTests : IDisposable
{
    private readonly PastaTesteIsolada pasta = new();

    public void Dispose() => pasta.Dispose();

    [Fact]
    public void Executar_ComExcecaoNoCallback_LiberaSemaforoEArquivoParaProximoChamador()
    {
        Assert.Throws<InvalidOperationException>(() =>
            TravaDados.Executar(pasta.Armazenamento.PastaBase, _ => throw new InvalidOperationException("falha simulada")));

        var resultado = TravaDados.Executar(pasta.Armazenamento.PastaBase, trava =>
        {
            using var proc = trava.TentarBloquearProcessamento();
            Assert.NotNull(proc);
            return 42;
        });

        Assert.Equal(42, resultado);
    }

    [Fact]
    public void Executar_ComTokenCancelado_NaoVazaSemaforo()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            TravaDados.Executar(pasta.Armazenamento.PastaBase, _ => 1, cts.Token));

        var executado = false;
        TravaDados.Executar(pasta.Armazenamento.PastaBase, _ => { executado = true; });
        Assert.True(executado);
    }

    [Fact]
    public async Task Executar_ChamadasConcorrentesNoMesmoDiretorio_SerializamSemSobreposicao()
    {
        int dentro = 0;
        int picoSimultaneo = 0;
        int concluidas = 0;

        var tarefas = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            TravaDados.Executar(pasta.Armazenamento.PastaBase, _ =>
            {
                var atual = Interlocked.Increment(ref dentro);
                int lido;
                do
                {
                    lido = Volatile.Read(ref picoSimultaneo);
                } while (atual > lido && Interlocked.CompareExchange(ref picoSimultaneo, atual, lido) != lido);

                Thread.Sleep(5);
                Interlocked.Decrement(ref dentro);
                Interlocked.Increment(ref concluidas);
            });
        })).ToArray();

        await Task.WhenAll(tarefas);

        Assert.Equal(1, picoSimultaneo);
        Assert.Equal(8, concluidas);
    }
}
