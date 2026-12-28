namespace DadosEngenharia.Server.Seguranca;

/// <summary>
/// Resolve a porta HTTPS explícita informada via configuração ou URLs do Kestrel,
/// evitando condição de corrida entre o bind HTTP e o carregamento TLS no startup.
/// </summary>
public static class ConfiguracaoHttps
{
    public static int? ObterPortaHttpsConfigurada(IConfiguration configuracao)
    {
        var portaDireta = configuracao["HTTPS_PORT"] ?? configuracao["ANCM_HTTPS_PORT"];
        if (TentarPortaValida(portaDireta, out var porta))
            return porta;

        var portasHttps = ExtrairPortasDeLista(configuracao["HTTPS_PORTS"]);
        if (portasHttps.Count == 1)
            return portasHttps[0];

        var portasDeUrls = ExtrairPortasHttpsDeUrls(configuracao["urls"]);
        return portasDeUrls.Count == 1 ? portasDeUrls[0] : null;
    }

    private static List<int> ExtrairPortasDeLista(string? valor)
    {
        var resultado = new List<int>();
        if (string.IsNullOrWhiteSpace(valor))
            return resultado;

        foreach (var item in valor.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (TentarPortaValida(item, out var porta) && !resultado.Contains(porta))
                resultado.Add(porta);
        }

        return resultado;
    }

    private static List<int> ExtrairPortasHttpsDeUrls(string? urls)
    {
        var resultado = new List<int>();
        if (string.IsNullOrWhiteSpace(urls))
            return resultado;

        foreach (var item in urls.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!item.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                continue;

            // Normaliza curingas de bind do Kestrel (+ ou *) apenas para extrair a porta com Uri.
            var normalizada = item
                .Replace("https://+:", "https://localhost:", StringComparison.OrdinalIgnoreCase)
                .Replace("https://*:", "https://localhost:", StringComparison.OrdinalIgnoreCase);

            if (Uri.TryCreate(normalizada, UriKind.Absolute, out var uri) &&
                uri.Port is > 0 and <= 65535 &&
                !resultado.Contains(uri.Port))
            {
                resultado.Add(uri.Port);
            }
        }

        return resultado;
    }

    private static bool TentarPortaValida(string? texto, out int porta)
        => int.TryParse(texto, out porta) && porta is > 0 and <= 65535;
}
