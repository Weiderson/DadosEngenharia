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
        var cfgCuringaMais = CriarConfig(new() { ["urls"] = "http://+:8080;https://+:8443" });
        var cfgCuringaAsterisco = CriarConfig(new() { ["urls"] = "http://*:8080;https://*:9443" });
        var cfgUrlDuplicada = CriarConfig(new() { ["urls"] = "https://localhost:8443;https://127.0.0.1:8443" });
        var cfgHttpsPorts = CriarConfig(new() { ["HTTPS_PORTS"] = "9443" });
        var cfgHttpsPortsDuplicada = CriarConfig(new() { ["HTTPS_PORTS"] = "8443; 8443; 0; -1; invalida" });

        Assert.Equal(7002, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgLocalhost));
        Assert.Equal(8443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgCuringaMais));
        Assert.Equal(9443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgCuringaAsterisco));
        Assert.Equal(8443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgUrlDuplicada));
        Assert.Equal(9443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgHttpsPorts));
        Assert.Equal(8443, ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgHttpsPortsDuplicada));
    }

    [Fact]
    public void ObterPortaHttpsConfigurada_RetornaNuloSemHttpsComPortaDinamicaOuAmbigua()
    {
        var cfgVazia = CriarConfig(new());
        var cfgApenasHttp = CriarConfig(new() { ["urls"] = "http://127.0.0.1:5002" });
        var cfgDinamica = CriarConfig(new() { ["urls"] = "http://127.0.0.1:5002;https://localhost:0" });
        var cfgUrlInvalida = CriarConfig(new() { ["urls"] = "https://[invalida" });
        var cfgAmbigua = CriarConfig(new() { ["urls"] = "https://localhost:7001;https://localhost:7002" });
        var cfgHttpsPortsAmbigua = CriarConfig(new() { ["HTTPS_PORTS"] = "7001;7002" });
        var cfgPortaAcimaDoLimite = CriarConfig(new() { ["HTTPS_PORT"] = "99999" });
        var cfgPortaZero = CriarConfig(new() { ["HTTPS_PORT"] = "0" });
        var cfgPortaNegativa = CriarConfig(new() { ["HTTPS_PORT"] = "-443" });
        var cfgPortaNaoNumerica = CriarConfig(new() { ["ANCM_HTTPS_PORT"] = "abc" });

        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgVazia));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgApenasHttp));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgDinamica));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgUrlInvalida));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgAmbigua));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgHttpsPortsAmbigua));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgPortaAcimaDoLimite));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgPortaZero));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgPortaNegativa));
        Assert.Null(ConfiguracaoHttps.ObterPortaHttpsConfigurada(cfgPortaNaoNumerica));
    }
}
