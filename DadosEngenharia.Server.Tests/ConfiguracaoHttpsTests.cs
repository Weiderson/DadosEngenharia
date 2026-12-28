using DadosEngenharia.Server.Seguranca;
using Microsoft.Extensions.Configuration;

namespace DadosEngenharia.Server.Tests;

public sealed class ConfiguracaoHttpsTests
{
    private static IConfiguration CriarConfig(Dictionary<string, string?> valores)
        => new ConfigurationBuilder().AddInMemoryCollection(valores).Build();

    [Fact]
    public void ObterPortaHttpsConfigurada_PriorizaHttpsPortEAncmHttpsPort()
    {
        var cfg1 = CriarConfig(new() { ["HTTPS_PORT"] = "7043", ["urls"] = "http://127.0.0.1:5000;https://localhost:8443" });
        var cfg2 = CriarConfig(new() { ["ANCM_HTTPS_PORT"] = "7443" });

        Assert.Equal(7043, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfg1));
        Assert.Equal(7443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfg2));
    }

    [Fact]
    public void ObterPortaHttpsConfigurada_ExtraiPortaUnicaDeUrlsKestrel()
    {
        var cfgLocalhost = CriarConfig(new() { ["urls"] = "http://127.0.0.1:5002;https://localhost:7002" });
        var cfgCuringa = CriarConfig(new() { ["urls"] = "http://+:8080;https://+:8443" });
        var cfgHttpsPorts = CriarConfig(new() { ["HTTPS_PORTS"] = "9443" });

        Assert.Equal(7002, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgLocalhost));
        Assert.Equal(8443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgCuringa));
        Assert.Equal(9443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgHttpsPorts));
    }

    [Fact]
    public void ObterPortaHttpsConfigurada_RetornaNuloSemHttpsComPortaDinamicaOuAmbigua()
    {
        var cfgApenasHttp = CriarConfig(new() { ["urls"] = "http://127.0.0.1:5002" });
        var cfgDinamica = CriarConfig(new() { ["urls"] = "http://127.0.0.1:5002;https://localhost:0" });
        var cfgAmbigua = CriarConfig(new() { ["urls"] = "https://localhost:7001;https://localhost:7002" });
        var cfgInvalida = CriarConfig(new() { ["HTTPS_PORT"] = "99999" });

        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgApenasHttp));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgDinamica));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgAmbigua));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgInvalida));
    }
}
