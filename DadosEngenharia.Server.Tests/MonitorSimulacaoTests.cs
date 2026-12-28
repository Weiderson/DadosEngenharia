using System.Diagnostics;
using DadosEngenharia.Server.Controllers;
using DadosEngenharia.Server.Tests.Suporte;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace DadosEngenharia.Server.Tests;

public sealed class MonitorSimulacaoTests : IDisposable
{
    private readonly PastaTesteIsolada pasta = new();
    private readonly RelogioFalso relogio = new();
    private readonly MonitorSimulacao monitor;

    public MonitorSimulacaoTests()
    {
        monitor = new MonitorSimulacao(
            pasta.Armazenamento,
            NullLogger<MonitorSimulacao>.Instance,
            relogio);
    }

    public void Dispose() => pasta.Dispose();

    [Fact]
    public void Iniciar_ComAmbosOnline_EntraEmExecucaoCom300Segundos()
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);

        var status = monitor.Atualizar(iniciar: true);

        Assert.True(status.ServicoOnline);
        Assert.True(status.Ativa);
        Assert.Equal("emExecucao", status.Estado);
        Assert.Equal(300, status.SegundosRestantes);
        Assert.True(File.Exists(pasta.Armazenamento.FlagAtiva));
        Assert.False(File.Exists(pasta.Armazenamento.ArquivoRestante));
    }

    [Theory]
    [InlineData(false, false, "Coletor e processador ETL offline.")]
    [InlineData(false, true, "Coletor de dados offline.")]
    [InlineData(true, false, "Processador ETL offline.")]
    public void Iniciar_ComServicoOffline_PermaneceParadaEMensagemEspecifica(
        bool coletorOnline, bool etlOnline, string trechoMensagem)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        if (coletorOnline) pasta.AtualizarHeartbeat("coletor.online", agora);
        if (etlOnline) pasta.AtualizarHeartbeat("processador.online", agora);

        var status = monitor.Atualizar(iniciar: true);

        Assert.False(status.ServicoOnline);
        Assert.False(status.Ativa);
        Assert.Equal("parada", status.Estado);
        Assert.Equal(0, status.SegundosRestantes);
        Assert.Contains(trechoMensagem, status.Mensagem);
        Assert.False(File.Exists(pasta.Armazenamento.FlagAtiva));
    }

    [Fact]
    public void Expiracao300Segundos_ConcluiSemReiniciarAutomaticamente()
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        // 299,5 s: ainda em execução com 1 segundo restante (Math.Ceiling).
        relogio.Avancar(TimeSpan.FromMilliseconds(299_500));
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var quaseFim = monitor.Atualizar();
        Assert.Equal("emExecucao", quaseFim.Estado);
        Assert.Equal(1, quaseFim.SegundosRestantes);

        // +0,5 s (exatamente 300,0 s): conclui e remove flag.
        relogio.Avancar(TimeSpan.FromMilliseconds(500));
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var concluida = monitor.Atualizar();
        Assert.Equal("concluida", concluida.Estado);
        Assert.False(concluida.Ativa);
        Assert.Equal(0, concluida.SegundosRestantes);
        Assert.False(File.Exists(pasta.Armazenamento.FlagAtiva));
        Assert.True(File.Exists(pasta.Armazenamento.ArquivoRestante));

        // Mesmo após os serviços caírem e voltarem, NÃO reinicia sozinha.
        relogio.Avancar(TimeSpan.FromSeconds(15));
        var offline = monitor.Atualizar();
        Assert.Equal("concluida", offline.Estado);

        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var aposRetorno = monitor.Atualizar();
        Assert.Equal("concluida", aposRetorno.Estado);
        Assert.False(aposRetorno.Ativa);

        // Novo início explícito inicia outra sessão de 300 s.
        var reiniciada = monitor.Atualizar(iniciar: true);
        Assert.Equal("emExecucao", reiniciada.Estado);
        Assert.Equal(300, reiniciada.SegundosRestantes);
    }

    [Fact]
    public void InicioIdempotente_DuranteExecucao_NaoReiniciaCronometro()
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        relogio.Avancar(TimeSpan.FromSeconds(45));
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);

        var status = monitor.Atualizar(iniciar: true);

        Assert.Equal("emExecucao", status.Estado);
        Assert.Equal(255, status.SegundosRestantes);
    }

    [Fact]
    public void LimiteExpiracaoHeartbeat_10SegundosOnline_MaisQue10SegundosOffline()
    {
        var t0 = relogio.GetUtcNow().UtcDateTime;
        pasta.AtualizarAmbosHeartbeats(t0);
        monitor.Atualizar(iniciar: true);

        // Exatamente 10,000 s desde o último heartbeat: ainda <= 10 s (online).
        relogio.Avancar(TimeSpan.FromSeconds(10));
        var noLimite = monitor.Atualizar();
        Assert.True(noLimite.ColetorOnline);
        Assert.True(noLimite.ProcessadorOnline);
        Assert.Equal("emExecucao", noLimite.Estado);
        Assert.Equal(290, noLimite.SegundosRestantes);

        // +1 ms (10,001 s): expira ambos e pausa preservando tempo restante.
        relogio.Avancar(TimeSpan.FromMilliseconds(1));
        var expirado = monitor.Atualizar();
        Assert.False(expirado.ColetorOnline);
        Assert.False(expirado.ProcessadorOnline);
        Assert.Equal("pausadaPorFalha", expirado.Estado);
        Assert.Equal(290, expirado.SegundosRestantes);
    }

    [Theory]
    [InlineData("coletor.online", false, true)]
    [InlineData("processador.online", true, false)]
    public void FalhaIndividualDeHeartbeat_PausaPreservaTempoERetomaQuandoVolta(
        string arquivoRemovido, bool coletorEsperado, bool etlEsperado)
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        relogio.Avancar(TimeSpan.FromSeconds(20));
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        pasta.RemoverHeartbeat(arquivoRemovido);

        var pausada = monitor.Atualizar();
        Assert.Equal("pausadaPorFalha", pausada.Estado);
        Assert.Equal(coletorEsperado, pausada.ColetorOnline);
        Assert.Equal(etlEsperado, pausada.ProcessadorOnline);
        Assert.Equal(280, pausada.SegundosRestantes);

        // Avança 5 minutos durante a falha: tempo restante permanece congelado.
        relogio.Avancar(TimeSpan.FromMinutes(5));
        if (coletorEsperado) pasta.AtualizarHeartbeat("coletor.online", relogio.GetUtcNow().UtcDateTime);
        if (etlEsperado) pasta.AtualizarHeartbeat("processador.online", relogio.GetUtcNow().UtcDateTime);

        var aindaPausada = monitor.Atualizar();
        Assert.Equal("pausadaPorFalha", aindaPausada.Estado);
        Assert.Equal(280, aindaPausada.SegundosRestantes);

        // Retorno do serviço faltante retoma automaticamente.
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var retomada = monitor.Atualizar();
        Assert.Equal("emExecucao", retomada.Estado);
        Assert.Equal(280, retomada.SegundosRestantes);
    }

    [Fact]
    public void FalhaSimultanea_RecuperacaoParcialMantemPausa_RetornoTotalRetomaComFracaoDeSegundo()
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        // Consome 10,4 s -> restam exatamente 289,6 s (290 s no ceiling).
        relogio.Avancar(TimeSpan.FromMilliseconds(10_400));
        pasta.RemoverHeartbeat("coletor.online");
        pasta.RemoverHeartbeat("processador.online");

        var pausaDupla = monitor.Atualizar();
        Assert.Equal("pausadaPorFalha", pausaDupla.Estado);
        Assert.False(pausaDupla.ColetorOnline);
        Assert.False(pausaDupla.ProcessadorOnline);
        Assert.Equal(290, pausaDupla.SegundosRestantes);

        // Só o coletor volta após 10 min: permanece pausada com o mesmo saldo.
        relogio.Avancar(TimeSpan.FromMinutes(10));
        pasta.AtualizarHeartbeat("coletor.online", relogio.GetUtcNow().UtcDateTime);
        var parcial = monitor.Atualizar();
        Assert.Equal("pausadaPorFalha", parcial.Estado);
        Assert.True(parcial.ColetorOnline);
        Assert.False(parcial.ProcessadorOnline);
        Assert.Equal(290, parcial.SegundosRestantes);

        // ETL também volta -> retoma com 289,6 s preservados.
        pasta.AtualizarHeartbeat("processador.online", relogio.GetUtcNow().UtcDateTime);
        var retomada = monitor.Atualizar();
        Assert.Equal("emExecucao", retomada.Estado);
        Assert.Equal(290, retomada.SegundosRestantes);

        // Consome mais 0,6 s (total 11,0 s) -> agora restam exatamente 289,0 s.
        relogio.Avancar(TimeSpan.FromMilliseconds(600));
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var depois = monitor.Atualizar();
        Assert.Equal("emExecucao", depois.Estado);
        Assert.Equal(289, depois.SegundosRestantes);
    }

    [Fact]
    public void ParadaManualDurantePausa_CancelaRetomadaAutomatica()
    {
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        relogio.Avancar(TimeSpan.FromSeconds(15));
        pasta.RemoverHeartbeat("processador.online");
        Assert.Equal("pausadaPorFalha", monitor.Atualizar().Estado);

        monitor.Parar();
        var aposParar = monitor.Atualizar();
        Assert.Equal("parada", aposParar.Estado);
        Assert.Equal(0, aposParar.SegundosRestantes);

        // Serviços retornam -> permanece parada.
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var aposRetorno = monitor.Atualizar();
        Assert.Equal("parada", aposRetorno.Estado);
        Assert.False(aposRetorno.Ativa);
    }

    [Fact]
    public void LimpezaDurantePausa_CancelaRetomadaEHttp409ComEtlOcupadoPreservaEstado()
    {
        var repo = new RepositorioParquet(pasta.Armazenamento);
        var controller = new SimulacaoController(monitor, pasta.Armazenamento, repo);

        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        monitor.Atualizar(iniciar: true);

        // Simula arquivos de dados gerados.
        Directory.CreateDirectory(pasta.Armazenamento.PastaEntrada);
        File.WriteAllText(Path.Combine(pasta.Armazenamento.PastaEntrada, "amostra.txt"), "teste");
        File.WriteAllBytes(pasta.Armazenamento.ArquivoParquet, [1, 2, 3]);

        // Limpeza durante execução retorna 400 BadRequest.
        Assert.IsType<BadRequestObjectResult>(controller.LimparDados());

        // Pausa por falha do ETL.
        relogio.Avancar(TimeSpan.FromSeconds(30));
        pasta.RemoverHeartbeat("processador.online");
        var pausada = monitor.Atualizar();
        Assert.Equal("pausadaPorFalha", pausada.Estado);
        Assert.Equal(270, pausada.SegundosRestantes);

        // Com .processamento.lock ocupado (no Linux em processo separado por causa do POSIX F_SETLK por PID),
        // limpeza retorna 409 Conflict e preserva tempo restante e arquivos.
        using (SegurarTravaProcessamentoExterna(pasta.Armazenamento.Caminho(".processamento.lock")))
        {
            Assert.IsType<ConflictObjectResult>(controller.LimparDados());
            Assert.True(File.Exists(pasta.Armazenamento.ArquivoParquet));
            Assert.True(File.Exists(pasta.Armazenamento.ArquivoRestante));
        }

        // Após liberar .processamento.lock, limpeza aceita (200 OK), apaga dados e cancela retomada.
        Assert.IsType<OkObjectResult>(controller.LimparDados());
        Assert.False(File.Exists(pasta.Armazenamento.ArquivoParquet));
        Assert.Empty(Directory.GetFiles(pasta.Armazenamento.PastaEntrada, "*.txt"));
        Assert.False(File.Exists(pasta.Armazenamento.ArquivoRestante));

        // Retorno dos serviços mantém simulação parada.
        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var final = monitor.Atualizar();
        Assert.Equal("parada", final.Estado);
        Assert.Equal(0, final.SegundosRestantes);
    }

    [Fact]
    public void RelogioAdiantadoNaFlag_LimitaTempoRestanteEm300Segundos()
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        pasta.AtualizarAmbosHeartbeats(agora);
        File.WriteAllText(pasta.Armazenamento.FlagAtiva, "futuro");
        File.SetLastWriteTimeUtc(pasta.Armazenamento.FlagAtiva, agora.AddMinutes(5));

        var status = monitor.Atualizar();

        Assert.Equal("emExecucao", status.Estado);
        Assert.Equal(300, status.SegundosRestantes);
    }

    [Fact]
    public void SimulacaoController_ObterStatusIniciarEParar_RespeitaEstadoDosServicos()
    {
        var repo = new RepositorioParquet(pasta.Armazenamento);
        var controller = new SimulacaoController(monitor, pasta.Armazenamento, repo);

        var inicial = controller.ObterStatus();
        Assert.Equal("parada", inicial.Estado);
        Assert.False(inicial.ServicoOnline);

        var inicioOffline = controller.Iniciar();
        Assert.IsType<BadRequestObjectResult>(inicioOffline.Result);

        pasta.AtualizarAmbosHeartbeats(relogio.GetUtcNow().UtcDateTime);
        var inicioOnline = controller.Iniciar();
        Assert.Null(inicioOnline.Result);
        Assert.NotNull(inicioOnline.Value);
        Assert.Equal("emExecucao", inicioOnline.Value.Estado);

        var parada = controller.Parar();
        Assert.Equal("parada", parada.Estado);
        Assert.False(parada.Ativa);
    }

    private static IDisposable SegurarTravaProcessamentoExterna(string caminhoLock)
    {
        if (OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException();

        if (OperatingSystem.IsWindows())
            return new TravaWindowsLocal(caminhoLock);

        return new TravaPosixProcessoFilho(caminhoLock);
    }

    private sealed class TravaWindowsLocal : IDisposable
    {
        private readonly FileStream fluxo;

        public TravaWindowsLocal(string caminhoLock)
        {
            fluxo = new FileStream(caminhoLock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            if (OperatingSystem.IsWindows())
                fluxo.Lock(0, 1);
        }

        public void Dispose()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                    fluxo.Unlock(0, 1);
            }
            finally
            {
                fluxo.Dispose();
            }
        }
    }

    private sealed class TravaPosixProcessoFilho : IDisposable
    {
        private readonly Process processo;

        public TravaPosixProcessoFilho(string caminhoLock)
        {
            // Usa fcntl(F_SETLK, F_WRLCK) no byte [0, 1) em processo filho separado (Linux POSIX lock é por PID).
            var script =
                "use strict; use Config; use Fcntl qw(F_SETLK F_WRLCK SEEK_SET); " +
                "open(my $fh, '+>>', $ARGV[0]) or die $!; " +
                "my $pad = $Config{longsize} == 8 ? 4 : 0; " +
                "my $lock = pack(\"s!s!x$pad l!l!i!\", F_WRLCK, SEEK_SET, 0, 1, 0); " +
                "fcntl($fh, F_SETLK, $lock) or die $!; " +
                "$| = 1; print \"LOCKED\\n\"; <STDIN>;";

            var psi = new ProcessStartInfo("perl")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(caminhoLock);

            processo = Process.Start(psi) ?? throw new InvalidOperationException("Falha ao iniciar processo de trava POSIX.");
            var linha = processo.StandardOutput.ReadLine();
            if (linha != "LOCKED")
            {
                var erro = processo.StandardError.ReadToEnd();
                Dispose();
                throw new InvalidOperationException($"Falha ao adquirir trava POSIX no Linux: '{linha}' ({erro})");
            }
        }

        public void Dispose()
        {
            try
            {
                if (!processo.HasExited)
                {
                    processo.StandardInput.Close();
                    if (!processo.WaitForExit(3000))
                        processo.Kill(entireProcessTree: true);
                }
            }
            finally
            {
                processo.Dispose();
            }
        }
    }
}
