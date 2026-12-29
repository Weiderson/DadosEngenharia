using System.Net;
using System.Net.Http.Json;
using DadosEngenharia.Server.Seguranca;
using DadosEngenharia.Server.Tests.Suporte;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Tests;

public sealed class InicializacaoAplicacaoTests
{
    private sealed class FabricaAplicacaoIsolada : WebApplicationFactory<Program>
    {
        private readonly string _ambiente;
        private readonly Dictionary<string, string?> _configuracoes;
        private readonly RelogioFalso? _relogio;
        public string PastaTemporaria { get; }

        public FabricaAplicacaoIsolada(
            string ambiente,
            Dictionary<string, string?>? configuracoes = null,
            RelogioFalso? relogio = null)
        {
            _ambiente = ambiente;
            _relogio = relogio;
            PastaTemporaria = Path.Combine(Path.GetTempPath(), $"de-init-{Guid.NewGuid():N}");
            Directory.CreateDirectory(PastaTemporaria);

            _configuracoes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Dados:PastaBase"] = Path.Combine(PastaTemporaria, "dados"),
                ["HTTPS_PORT"] = "",
                ["ANCM_HTTPS_PORT"] = "",
                ["HTTPS_PORTS"] = "",
                ["urls"] = "",
            };

            if (configuracoes is not null)
            {
                foreach (var par in configuracoes)
                {
                    _configuracoes[par.Key] = par.Value;
                }
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(_ambiente);
            foreach (var par in _configuracoes)
            {
                builder.UseSetting(par.Key, par.Value);
            }

            if (_relogio is not null)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_relogio);
                    services.PostConfigure<CookieAuthenticationOptions>(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        options => options.TimeProvider = _relogio);
                });
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(PastaTemporaria))
            {
                try { Directory.Delete(PastaTemporaria, recursive: true); } catch { /* limpeza best-effort */ }
            }
        }
    }

    private static HttpClient CriarClienteSemRedirect(WebApplicationFactory<Program> fabrica, string baseUrl = "http://localhost")
        => fabrica.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseUrl),
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    [Fact]
    public async Task Development_ComHttpsPortConfigurada_RegistraPortaERedirecionaHttpCom307()
    {
        using var fabrica = new FabricaAplicacaoIsolada("Development", new()
        {
            ["HTTPS_PORT"] = "7443"
        });
        using var cliente = CriarClienteSemRedirect(fabrica);

        var opcoesHttps = fabrica.Services.GetRequiredService<IOptions<HttpsRedirectionOptions>>().Value;
        Assert.Equal(7443, opcoesHttps.HttpsPort);

        using var respostaHttp = await cliente.GetAsync("/api/auth/sessao");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, respostaHttp.StatusCode);
        Assert.Equal("https://localhost:7443/api/auth/sessao", respostaHttp.Headers.Location?.ToString());

        using var reqEncaminhada = new HttpRequestMessage(HttpMethod.Get, "/api/auth/sessao");
        reqEncaminhada.Headers.Add("X-Forwarded-Proto", "https");
        using var respostaEncaminhada = await cliente.SendAsync(reqEncaminhada);
        Assert.Equal(HttpStatusCode.OK, respostaEncaminhada.StatusCode);
        Assert.Contains("private", respostaEncaminhada.Headers.CacheControl?.ToString() ?? string.Empty);
        Assert.Contains("no-store", respostaEncaminhada.Headers.CacheControl?.ToString() ?? string.Empty);
        Assert.Contains("Cookie", respostaEncaminhada.Headers.Vary, StringComparer.OrdinalIgnoreCase);

        var cookiesDevHttps = respostaEncaminhada.Headers.TryGetValues("Set-Cookie", out var valoresDevHttps)
            ? valoresDevHttps.ToList()
            : [];
        var antiDevHttps = Assert.Single(cookiesDevHttps, c => c.StartsWith("DadosEngenharia.Antiforgery=", StringComparison.Ordinal));
        Assert.Contains("httponly", antiDevHttps, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", antiDevHttps, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", antiDevHttps, StringComparison.OrdinalIgnoreCase);

        var xsrfDevHttps = Assert.Single(cookiesDevHttps, c => c.StartsWith($"{CookiesCsrf.NomeCookieLegivel}=", StringComparison.Ordinal));
        Assert.DoesNotContain("httponly", xsrfDevHttps, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", xsrfDevHttps, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", xsrfDevHttps, StringComparison.OrdinalIgnoreCase);

        using var reqHealth = new HttpRequestMessage(HttpMethod.Get, "/healthz");
        reqHealth.Headers.Add("X-Forwarded-Proto", "https");
        using var respostaHealth = await cliente.SendAsync(reqHealth);
        Assert.Equal(HttpStatusCode.OK, respostaHealth.StatusCode);
        Assert.Equal("no-store", respostaHealth.Headers.CacheControl?.ToString());

        using var reqRaiz = new HttpRequestMessage(HttpMethod.Get, "/");
        reqRaiz.Headers.Add("X-Forwarded-Proto", "https");
        using var respostaRaiz = await cliente.SendAsync(reqRaiz);
        Assert.Equal(HttpStatusCode.Redirect, respostaRaiz.StatusCode);
        Assert.Equal("/scalar/v1", respostaRaiz.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Development_ComUrlHttpsEmUrls_ResolvePortaAntesDoBindERedirecionaCom307()
    {
        using var fabrica = new FabricaAplicacaoIsolada("Development", new()
        {
            ["urls"] = "http://127.0.0.1:5002;https://localhost:8443"
        });
        using var cliente = CriarClienteSemRedirect(fabrica);

        var opcoesHttps = fabrica.Services.GetRequiredService<IOptions<HttpsRedirectionOptions>>().Value;
        Assert.Equal(8443, opcoesHttps.HttpsPort);

        using var resposta = await cliente.GetAsync("/api/auth/sessao");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, resposta.StatusCode);
        Assert.Equal("https://localhost:8443/api/auth/sessao", resposta.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Development_SemPortaHttpsConfigurada_NaoRedirecionaEMantemAutenticacaoAtiva()
    {
        using var fabrica = new FabricaAplicacaoIsolada("Development");
        using var cliente = CriarClienteSemRedirect(fabrica);

        var opcoesHttps = fabrica.Services.GetRequiredService<IOptions<HttpsRedirectionOptions>>().Value;
        Assert.Null(opcoesHttps.HttpsPort);

        Assert.NotNull(fabrica.Services.GetService<ArmazenamentoDados>());
        Assert.NotNull(fabrica.Services.GetService<RepositorioParquet>());
        Assert.NotNull(fabrica.Services.GetService<MonitorSimulacao>());
        Assert.NotNull(fabrica.Services.GetService<ServicoAutenticacao>());
        Assert.NotNull(fabrica.Services.GetService<LimitadorTentativasLogin>());

        using var respostaSessao = await cliente.GetAsync("/api/auth/sessao");
        Assert.Equal(HttpStatusCode.OK, respostaSessao.StatusCode);

        var cookiesDevHttp = respostaSessao.Headers.TryGetValues("Set-Cookie", out var valoresDevHttp)
            ? valoresDevHttp.ToList()
            : [];
        var antiDevHttp = Assert.Single(cookiesDevHttp, c => c.StartsWith("DadosEngenharia.Antiforgery=", StringComparison.Ordinal));
        Assert.Contains("httponly", antiDevHttp, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", antiDevHttp, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", antiDevHttp, StringComparison.OrdinalIgnoreCase);

        var xsrfDevHttp = Assert.Single(cookiesDevHttp, c => c.StartsWith($"{CookiesCsrf.NomeCookieLegivel}=", StringComparison.Ordinal));
        Assert.DoesNotContain("httponly", xsrfDevHttp, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", xsrfDevHttp, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", xsrfDevHttp, StringComparison.OrdinalIgnoreCase);

        using var respostaStatus = await cliente.GetAsync("/api/simulacao/status");
        Assert.Equal(HttpStatusCode.Unauthorized, respostaStatus.StatusCode);
        Assert.Contains("no-store", respostaStatus.Headers.CacheControl?.ToString() ?? string.Empty);
    }

    [Fact]
    public async Task Production_IgnoraRedirecionamentoDesenvolvimentoEConfiguraSegurancaEProxyReverso()
    {
        var pastaChaves = Path.Combine(Path.GetTempPath(), $"de-chaves-{Guid.NewGuid():N}");
        var senhaVisitante = $"V!sit-{Guid.NewGuid():N}";
        var hashVisitante = HashSenha.Gerar(senhaVisitante);

        try
        {
            using var fabrica = new FabricaAplicacaoIsolada("Production", new()
            {
                ["HTTPS_PORT"] = "7443",
                ["AllowedHosts"] = "",
                ["Seguranca:PastaChavesDataProtection"] = pastaChaves,
                ["ProxyReverso:LimiteEncaminhamentos"] = "2",
                ["ProxyReverso:ProxiesConfiaveis:0"] = "172.30.240.2",
                ["ProxyReverso:ProxiesConfiaveis:1"] = "ip-invalido",
                ["ProxyReverso:RedesConfiaveis:0"] = "172.30.240.0/24",
                ["ProxyReverso:RedesConfiaveis:1"] = "rede-invalida",
                ["Autenticacao:Usuarios:0:Usuario"] = "visitante_teste",
                ["Autenticacao:Usuarios:0:NomeExibicao"] = "Visitante Teste",
                ["Autenticacao:Usuarios:0:Perfil"] = "Visitante",
                ["Autenticacao:Usuarios:0:SenhaHash"] = hashVisitante,
            });

            using var cliente = fabrica.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = true
            });

            var opcoesHttps = fabrica.Services.GetRequiredService<IOptions<HttpsRedirectionOptions>>().Value;
            Assert.Null(opcoesHttps.HttpsPort);

            var opcoesCookie = fabrica.Services
                .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            Assert.Equal(CookieSecurePolicy.Always, opcoesCookie.Cookie.SecurePolicy);
            Assert.Equal(SameSiteMode.Strict, opcoesCookie.Cookie.SameSite);
            Assert.True(opcoesCookie.Cookie.HttpOnly);

            var opcoesAntiforgery = fabrica.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
            Assert.Equal(CookieSecurePolicy.Always, opcoesAntiforgery.Cookie.SecurePolicy);

            var opcoesHosts = fabrica.Services.GetRequiredService<IOptions<HostFilteringOptions>>().Value;
            Assert.Contains("localhost", opcoesHosts.AllowedHosts);
            Assert.Contains("127.0.0.1", opcoesHosts.AllowedHosts);
            Assert.Contains("[::1]", opcoesHosts.AllowedHosts);

            var opcoesProxy = fabrica.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
            Assert.Equal(2, opcoesProxy.ForwardLimit);
            Assert.Contains(IPAddress.Parse("172.30.240.2"), opcoesProxy.KnownProxies);
            Assert.Contains(System.Net.IPNetwork.Parse("172.30.240.0/24"), opcoesProxy.KnownIPNetworks);
            Assert.True(Directory.Exists(pastaChaves));

            // Em Production, requisição HTTP direta não sofre 307 do middleware de Development (Caddy termina TLS na borda).
            using var clienteHttp = CriarClienteSemRedirect(fabrica, "http://localhost");
            using var healthHttp = await clienteHttp.GetAsync("/healthz");
            Assert.Equal(HttpStatusCode.OK, healthHttp.StatusCode);

            // Sem HTTPS (nem X-Forwarded-Proto confiável), /api/auth/sessao é protegido por CookieSecurePolicy.Always no IAntiforgery.
            await Assert.ThrowsAsync<InvalidOperationException>(() => clienteHttp.GetAsync("/api/auth/sessao"));

            // Com HTTPS real, /api/auth/sessao responde 200 OK com proteção anti-cache compartilhado e cookies coerentes.
            using var sessaoHttps = await cliente.GetAsync("/api/auth/sessao");
            Assert.Equal(HttpStatusCode.OK, sessaoHttps.StatusCode);
            Assert.Contains("private", sessaoHttps.Headers.CacheControl?.ToString() ?? string.Empty);
            Assert.Contains("Cookie", sessaoHttps.Headers.Vary, StringComparer.OrdinalIgnoreCase);

            var setCookiesSessao = sessaoHttps.Headers.TryGetValues("Set-Cookie", out var valoresCookie)
                ? valoresCookie.ToList()
                : [];
            var cookieAnti = Assert.Single(setCookiesSessao, c => c.StartsWith("DadosEngenharia.Antiforgery=", StringComparison.Ordinal));
            Assert.Contains("httponly", cookieAnti, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookieAnti, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookieAnti, StringComparison.OrdinalIgnoreCase);

            var cookieXsrf = Assert.Single(setCookiesSessao, c => c.StartsWith($"{CookiesCsrf.NomeCookieLegivel}=", StringComparison.Ordinal));
            Assert.DoesNotContain("httponly", cookieXsrf, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookieXsrf, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookieXsrf, StringComparison.OrdinalIgnoreCase);

            // Sem token CSRF, login é bloqueado com 400 BadRequest.
            using var respLoginSemCsrf = await cliente.PostAsJsonAsync("/api/auth/login", new
            {
                usuario = "visitante_teste",
                senha = senhaVisitante
            });
            Assert.Equal(HttpStatusCode.BadRequest, respLoginSemCsrf.StatusCode);

            // Obtém token CSRF nativo e autentica como Visitante.
            var respCsrf = await cliente.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
            Assert.NotNull(respCsrf);
            Assert.True(respCsrf.TryGetValue("token", out var tokenCsrf) && !string.IsNullOrWhiteSpace(tokenCsrf));

            using var reqLogin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { usuario = "visitante_teste", senha = senhaVisitante })
            };
            reqLogin.Headers.Add(CookiesCsrf.NomeCabecalho, tokenCsrf);
            using var respLogin = await cliente.SendAsync(reqLogin);
            Assert.Equal(HttpStatusCode.OK, respLogin.StatusCode);

            using var respStatus = await cliente.GetAsync("/api/simulacao/status");
            Assert.Equal(HttpStatusCode.OK, respStatus.StatusCode);

            using var respRestrita = await cliente.PostAsync("/api/simulacao/iniciar", content: null);
            Assert.Equal(HttpStatusCode.Forbidden, respRestrita.StatusCode);
            Assert.Contains("no-store", respRestrita.Headers.CacheControl?.ToString() ?? string.Empty);
        }
        finally
        {
            if (Directory.Exists(pastaChaves))
            {
                try { Directory.Delete(pastaChaves, recursive: true); } catch { /* limpeza best-effort */ }
            }
        }
    }

    private static (FabricaAplicacaoIsolada Fabrica, HttpClient Cliente, string Senha) CriarAmbienteOperadorProduction(
        RelogioFalso? relogio = null,
        Dictionary<string, string?>? extras = null)
    {
        var senhaOperador = $"Op#Seg-{Guid.NewGuid():N}";
        var configuracoes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Autenticacao:Usuarios:0:Usuario"] = "operador_teste",
            ["Autenticacao:Usuarios:0:NomeExibicao"] = "Operador Teste",
            ["Autenticacao:Usuarios:0:Perfil"] = "Operador",
            ["Autenticacao:Usuarios:0:SenhaHash"] = HashSenha.Gerar(senhaOperador),
        };
        if (extras is not null)
        {
            foreach (var par in extras)
            {
                configuracoes[par.Key] = par.Value;
            }
        }

        var fabrica = new FabricaAplicacaoIsolada("Production", configuracoes, relogio);
        var cliente = fabrica.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        return (fabrica, cliente, senhaOperador);
    }

    private static async Task<string> ObterTokenCsrfAsync(HttpClient cliente)
    {
        var payload = await cliente.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
        var token = Assert.Contains("token", payload!);
        Assert.False(string.IsNullOrWhiteSpace(token));
        return token;
    }

    private static async Task<(string TokenPreLogin, List<string> CookiesLogin)> AutenticarOperadorAsync(
        HttpClient cliente, string senhaOperador)
    {
        var tokenPreLogin = await ObterTokenCsrfAsync(cliente);
        using var reqLogin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { usuario = "operador_teste", senha = senhaOperador })
        };
        reqLogin.Headers.Add(CookiesCsrf.NomeCabecalho, tokenPreLogin);
        using var respLogin = await cliente.SendAsync(reqLogin);
        Assert.Equal(HttpStatusCode.OK, respLogin.StatusCode);

        var cookiesLogin = respLogin.Headers.TryGetValues("Set-Cookie", out var valores)
            ? valores.ToList()
            : [];
        return (tokenPreLogin, cookiesLogin);
    }

    [Fact]
    public async Task Production_CsrfOperador_RejeitaAusenteInvalidoPreLoginEAceitaTokenSessao()
    {
        var (fabrica, cliente, senhaOperador) = CriarAmbienteOperadorProduction();
        using var _f = fabrica;
        using var _c = cliente;

        var (tokenPreLogin, cookiesLogin) = await AutenticarOperadorAsync(cliente, senhaOperador);

        var cookieSessao = Assert.Single(cookiesLogin, c => c.StartsWith("DadosEngenharia.Sessao=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookieSessao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookieSessao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookieSessao, StringComparison.OrdinalIgnoreCase);

        var cookieXsrfLogin = Assert.Single(cookiesLogin, c => c.StartsWith($"{CookiesCsrf.NomeCookieLegivel}=", StringComparison.Ordinal));
        Assert.DoesNotContain("httponly", cookieXsrfLogin, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookieXsrfLogin, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookieXsrfLogin, StringComparison.OrdinalIgnoreCase);

        using var respSemCsrf = await cliente.PostAsync("/api/simulacao/parar", content: null);
        Assert.Equal(HttpStatusCode.BadRequest, respSemCsrf.StatusCode);

        using var reqInvalido = new HttpRequestMessage(HttpMethod.Post, "/api/simulacao/parar");
        reqInvalido.Headers.Add(CookiesCsrf.NomeCabecalho, "token-forjado-invalido");
        using var respInvalido = await cliente.SendAsync(reqInvalido);
        Assert.Equal(HttpStatusCode.BadRequest, respInvalido.StatusCode);

        using var reqPreLogin = new HttpRequestMessage(HttpMethod.Post, "/api/simulacao/parar");
        reqPreLogin.Headers.Add(CookiesCsrf.NomeCabecalho, tokenPreLogin);
        using var respPreLogin = await cliente.SendAsync(reqPreLogin);
        Assert.Equal(HttpStatusCode.BadRequest, respPreLogin.StatusCode);

        var tokenAuth = await ObterTokenCsrfAsync(cliente);
        Assert.NotEqual(tokenPreLogin, tokenAuth);

        using var reqValido = new HttpRequestMessage(HttpMethod.Post, "/api/simulacao/parar");
        reqValido.Headers.Add(CookiesCsrf.NomeCabecalho, tokenAuth);
        using var respValido = await cliente.SendAsync(reqValido);
        Assert.Equal(HttpStatusCode.OK, respValido.StatusCode);
    }

    [Fact]
    public async Task Production_Logout_DescartaCookieSessaoBloqueiaAcessoEReusoDeTokenCsrf()
    {
        var (fabrica, cliente, senhaOperador) = CriarAmbienteOperadorProduction();
        using var _f = fabrica;
        using var _c = cliente;

        await AutenticarOperadorAsync(cliente, senhaOperador);
        var tokenAuth = await ObterTokenCsrfAsync(cliente);

        using var reqLogout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        reqLogout.Headers.Add(CookiesCsrf.NomeCabecalho, tokenAuth);
        using var respLogout = await cliente.SendAsync(reqLogout);
        Assert.Equal(HttpStatusCode.OK, respLogout.StatusCode);

        var cookiesLogout = respLogout.Headers.TryGetValues("Set-Cookie", out var setCookiesLogout)
            ? setCookiesLogout.ToList()
            : [];
        var sessaoDescartada = Assert.Single(cookiesLogout, c => c.StartsWith("DadosEngenharia.Sessao=;", StringComparison.Ordinal));
        Assert.Contains("expires=Thu, 01 Jan 1970", sessaoDescartada, StringComparison.OrdinalIgnoreCase);

        using var statusPosLogout = await cliente.GetAsync("/api/simulacao/status");
        Assert.Equal(HttpStatusCode.Unauthorized, statusPosLogout.StatusCode);

        using var reqReusoPosLogout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        reqReusoPosLogout.Headers.Add(CookiesCsrf.NomeCabecalho, tokenAuth);
        using var respReusoPosLogout = await cliente.SendAsync(reqReusoPosLogout);
        Assert.Equal(HttpStatusCode.BadRequest, respReusoPosLogout.StatusCode);
    }

    [Fact]
    public async Task Production_ExpiracaoSessao_ComSlidingExpirationDesativadoNaoRenovaComAtividadeIntermediaria()
    {
        var relogio = new RelogioFalso(DateTimeOffset.UtcNow);
        var (fabrica, cliente, senhaOperador) = CriarAmbienteOperadorProduction(
            relogio,
            new() { ["Autenticacao:ExpiracaoSessaoMinutos"] = "30" });
        using var _f = fabrica;
        using var _c = cliente;

        await AutenticarOperadorAsync(cliente, senhaOperador);

        // Avança além da metade da sessão de 30 min (20 min) e confirma acesso válido sem renovação do cookie.
        relogio.Avancar(TimeSpan.FromMinutes(20));
        using var respMeioSessao = await cliente.GetAsync("/api/simulacao/status");
        Assert.Equal(HttpStatusCode.OK, respMeioSessao.StatusCode);
        var cookiesMeioSessao = respMeioSessao.Headers.TryGetValues("Set-Cookie", out var valoresMeio)
            ? valoresMeio.ToList()
            : [];
        Assert.DoesNotContain(cookiesMeioSessao, c => c.StartsWith("DadosEngenharia.Sessao=", StringComparison.Ordinal));

        // Avança +11 min (31 min desde o login, mas apenas 11 min após a atividade intermediária):
        // se SlidingExpiration fosse true, a sessão ainda estaria válida por mais 19 min; como é false, expira (401).
        relogio.Avancar(TimeSpan.FromMinutes(11));
        using var respExpirada = await cliente.GetAsync("/api/simulacao/status");
        Assert.Equal(HttpStatusCode.Unauthorized, respExpirada.StatusCode);
    }
}
