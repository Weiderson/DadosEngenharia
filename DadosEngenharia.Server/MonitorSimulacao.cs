namespace DadosEngenharia.Server;

// O monitor e os comandos HTTP usam a mesma máquina de estados sob .simulacao.lock.
public sealed class MonitorSimulacao(ArmazenamentoDados armazenamento, ILogger<MonitorSimulacao> logger,
    TimeProvider relogio) : BackgroundService
{
    public string Pasta => armazenamento.PastaBase;
    private string Flag => armazenamento.FlagAtiva;
    private string ArquivoRestante => armazenamento.ArquivoRestante;
    private static readonly TimeSpan Duracao = TimeSpan.FromSeconds(300);

    public record StatusSimulacao(bool ColetorOnline, bool ProcessadorOnline,
        string Estado, int SegundosRestantes, string Mensagem)
    {
        public bool ServicoOnline => ColetorOnline && ProcessadorOnline;
        public bool Ativa => Estado == "emExecucao";
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var trava = TravaDados.Adquirir(Pasta, ct);
                Atualizar();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Falha ao verificar a sessão. Nova tentativa no próximo ciclo.");
            }
        }
    }

    // A data da flag representa o início ajustado, também lido pelo coletor.
    private void Executar(DateTime agora, TimeSpan restante)
    {
        var inicio = agora - (Duracao - restante);
        var tmp = Flag + ".tmp";
        File.WriteAllText(tmp, $"Início ajustado {inicio:O}");
        File.SetLastWriteTimeUtc(tmp, inicio);
        File.Move(tmp, Flag, true);
        File.Delete(ArquivoRestante);
    }

    internal void Parar()
    {
        File.Delete(ArquivoRestante);
        File.Delete(Flag);
    }

    // Somente o estado atual. Tempo restante zero indica conclusão, ausência de ambos indica parada.
    internal StatusSimulacao Atualizar(bool iniciar = false)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        bool Online(string nome) =>
            agora - File.GetLastWriteTimeUtc(armazenamento.Caminho(nome)) <= TimeSpan.FromSeconds(10);
        var coletor = Online("coletor.online");
        var etl = Online("processador.online");
        var falha = (coletor, etl) switch
        {
            (false, false) => "Coletor e processador ETL offline.",
            (false, true) => "Coletor de dados offline.",
            (true, false) => "Processador ETL offline.",
            _ => ""
        };
        var online = coletor && etl;
        var ativa = File.Exists(Flag);
        TimeSpan restante = TimeSpan.Zero;
        if (ativa)
        {
            restante = Duracao - (agora - File.GetLastWriteTimeUtc(Flag));
            if (restante > Duracao) restante = Duracao;
            if (!online || restante <= TimeSpan.Zero)
            {
                // Preservar frações de segundo durante pausas sucessivas.
                var tmp = ArquivoRestante + ".tmp";
                File.WriteAllText(tmp, Math.Max(0, restante.Ticks).ToString());
                File.Move(tmp, ArquivoRestante, true);
                File.Delete(Flag);
                ativa = false;
            }
        }
        else if (File.Exists(ArquivoRestante))
        {
            var valor = File.ReadAllText(ArquivoRestante);
            if (long.TryParse(valor, out var ticks) && ticks > 0 && ticks <= Duracao.Ticks)
                restante = TimeSpan.FromTicks(ticks);
        }

        if (!ativa && online && (restante > TimeSpan.Zero || iniciar))
        {
            if (restante <= TimeSpan.Zero) restante = Duracao;
            Executar(agora, restante);
            ativa = true;
        }

        int segundos = (int)Math.Ceiling(restante.TotalSeconds);
        if (ativa) return new(coletor, etl, "emExecucao", segundos, "Simulação em execução.");
        if (segundos > 0)
            return new(coletor, etl, "pausadaPorFalha", segundos,
                $"{falha} A simulação será retomada quando os dois serviços estiverem online.");
        var concluida = File.Exists(ArquivoRestante);
        var mensagem = concluida ? "Simulação concluída." : "Simulação parada.";
        return new(coletor, etl, concluida ? "concluida" : "parada", 0,
            online ? mensagem : $"{mensagem} {falha}");
    }
}
