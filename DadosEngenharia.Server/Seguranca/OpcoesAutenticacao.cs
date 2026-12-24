namespace DadosEngenharia.Server.Seguranca;

public static class PerfisAcesso
{
    public const string Visitante = "Visitante";
    public const string Operador = "Operador";

    public static bool EhValido(string? perfil) =>
        string.Equals(perfil, Visitante, StringComparison.Ordinal) ||
        string.Equals(perfil, Operador, StringComparison.Ordinal);
}

public sealed class UsuarioConfigurado
{
    public string Usuario { get; set; } = string.Empty;
    public string NomeExibicao { get; set; } = string.Empty;
    public string Perfil { get; set; } = PerfisAcesso.Visitante;
    public string SenhaHash { get; set; } = string.Empty;
}

public sealed class OpcoesAutenticacao
{
    public const string Secao = "Autenticacao";

    public int ExpiracaoSessaoMinutos { get; set; } = 30;
    public int? ExpiracaoSessaoSegundos { get; set; }
    public int MaxTentativasLogin { get; set; } = 5;
    public int JanelaBloqueioMinutos { get; set; } = 5;
    public int? JanelaBloqueioSegundos { get; set; }
    public int MaxEntradasLimitadorLogin { get; set; } = 4_096;
    public List<UsuarioConfigurado> Usuarios { get; set; } = [];

    public TimeSpan ObterDuracaoSessao()
    {
        if (ExpiracaoSessaoSegundos is > 0)
            return TimeSpan.FromSeconds(ExpiracaoSessaoSegundos.Value);

        var minutos = ExpiracaoSessaoMinutos > 0 ? ExpiracaoSessaoMinutos : 30;
        return TimeSpan.FromMinutes(minutos);
    }

    public TimeSpan ObterJanelaBloqueio()
    {
        if (JanelaBloqueioSegundos is > 0)
            return TimeSpan.FromSeconds(JanelaBloqueioSegundos.Value);

        var minutos = JanelaBloqueioMinutos > 0 ? JanelaBloqueioMinutos : 5;
        return TimeSpan.FromMinutes(minutos);
    }

    public int ObterMaxEntradasLimitador() =>
        Math.Max(32, MaxEntradasLimitadorLogin);
}

public sealed class OpcoesProxyReverso
{
    public const string Secao = "ProxyReverso";

    public int LimiteEncaminhamentos { get; set; } = 1;
    public List<string> ProxiesConfiaveis { get; set; } = [];
    public List<string> RedesConfiaveis { get; set; } = [];
}
