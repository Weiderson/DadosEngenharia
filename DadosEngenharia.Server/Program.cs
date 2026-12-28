using System.IO.Compression;
using System.Net;
using DadosEngenharia.Server;
using DadosEngenharia.Server.Seguranca;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using HeaderNames = Microsoft.Net.Http.Headers.HeaderNames;
using Scalar.AspNetCore;

// Probe interno de healthcheck para containers sem curl/wget na imagem final.
var indiceHealthcheck = Array.IndexOf(args, "--healthcheck");
if (indiceHealthcheck >= 0)
{
    var urlAlvo = indiceHealthcheck + 1 < args.Length
        ? args[indiceHealthcheck + 1]
        : "http://127.0.0.1:8080/healthz";
    try
    {
        using var clienteHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        using var resposta = await clienteHttp.GetAsync(urlAlvo);
        Environment.ExitCode = resposta.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        Environment.ExitCode = 1;
    }
    return;
}

// Utilitário CLI para gerar hash PBKDF2-SHA512 sem armazenar senhas em texto puro no repositório.
if (args.Contains("--gerar-hash", StringComparer.Ordinal))
{
    string? senha;
    if (Console.IsInputRedirected)
    {
        senha = Console.In.ReadLine();
    }
    else
    {
        Console.Error.Write("Informe a senha para gerar o hash: ");
        var chars = new List<char>();
        while (true)
        {
            var tecla = Console.ReadKey(intercept: true);
            if (tecla.Key == ConsoleKey.Enter) { Console.Error.WriteLine(); break; }
            if (tecla.Key == ConsoleKey.Backspace && chars.Count > 0) { chars.RemoveAt(chars.Count - 1); continue; }
            if (!char.IsControl(tecla.KeyChar)) chars.Add(tecla.KeyChar);
        }
        senha = new string(chars.ToArray());
    }

    if (string.IsNullOrEmpty(senha))
    {
        Console.Error.WriteLine("Senha vazia. Operação cancelada.");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine(HashSenha.Gerar(senha));
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ArmazenamentoDados>();
builder.Services.AddSingleton<RepositorioParquet>();
builder.Services.AddSingleton<MonitorSimulacao>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MonitorSimulacao>());

builder.Services.Configure<OpcoesAutenticacao>(builder.Configuration.GetSection(OpcoesAutenticacao.Secao));
builder.Services.AddSingleton<ServicoAutenticacao>();
builder.Services.AddSingleton<LimitadorTentativasLogin>();
builder.Services.AddSingleton<IAntiforgeryAdditionalDataProvider, ProvedorDadosSessaoCsrf>();

// Persiste chaves de Data Protection em volume privado separado dos dados do ETL (ex.: Docker/EC2).
var pastaChavesDataProtection = builder.Configuration["Seguranca:PastaChavesDataProtection"];
if (!string.IsNullOrWhiteSpace(pastaChavesDataProtection))
{
    Directory.CreateDirectory(pastaChavesDataProtection);
    builder.Services.AddDataProtection()
        .SetApplicationName("DadosEngenharia")
        .PersistKeysToFileSystem(new DirectoryInfo(pastaChavesDataProtection));
}

var opcoesAuth = builder.Configuration.GetSection(OpcoesAutenticacao.Secao).Get<OpcoesAutenticacao>()
    ?? new OpcoesAutenticacao();
var politicaCookieSeguro = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "DadosEngenharia.Sessao";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = politicaCookieSeguro;
        options.ExpireTimeSpan = opcoesAuth.ObterDuracaoSessao();
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = async ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Headers.CacheControl = "private, no-store, no-cache, must-revalidate";
            ctx.Response.Headers.Pragma = "no-cache";
            await ctx.Response.WriteAsJsonAsync(new { mensagem = "Autenticação necessária." });
        };
        options.Events.OnRedirectToAccessDenied = async ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.Headers.CacheControl = "private, no-store, no-cache, must-revalidate";
            ctx.Response.Headers.Pragma = "no-cache";
            await ctx.Response.WriteAsJsonAsync(new { mensagem = "Acesso restrito ao perfil Operador." });
        };
    });

builder.Services.AddAuthorization();

var portaHttpsDesenvolvimento = builder.Environment.IsDevelopment()
    ? ConfiguracaoHttps.ObterPortaHttpsConfigurada(builder.Configuration)
    : null;
if (portaHttpsDesenvolvimento.HasValue)
{
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = portaHttpsDesenvolvimento.Value);
}

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = CookiesCsrf.NomeCabecalho;
    options.Cookie.Name = "DadosEngenharia.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = politicaCookieSeguro;
});

builder.Services.AddOpenApi();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/json"]).Distinct();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});

// Fail-closed para AllowedHosts: se não houver configuração explícita, aceita apenas loopback.
builder.Services.PostConfigure<Microsoft.AspNetCore.HostFiltering.HostFilteringOptions>(options =>
{
    if (string.IsNullOrWhiteSpace(builder.Configuration["AllowedHosts"]))
    {
        options.AllowedHosts = ["localhost", "127.0.0.1", "[::1]"];
    }
});

// O Caddy pode encaminhar o protocolo original. Confia apenas em loopback e proxies/redes explicitamente configurados.
var opcoesProxy = builder.Configuration.GetSection(OpcoesProxyReverso.Secao).Get<OpcoesProxyReverso>()
    ?? new OpcoesProxyReverso();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = Math.Max(1, opcoesProxy.LimiteEncaminhamentos);
    foreach (var proxy in opcoesProxy.ProxiesConfiaveis)
    {
        if (IPAddress.TryParse(proxy?.Trim(), out var ip))
            options.KnownProxies.Add(ip);
    }
    foreach (var rede in opcoesProxy.RedesConfiaveis)
    {
        if (System.Net.IPNetwork.TryParse(rede?.Trim(), out var ipNet))
            options.KnownIPNetworks.Add(ipNet);
    }
});

var app = builder.Build();

// Aplica os cabeçalhos do proxy reverso antes de processar as rotas
app.UseForwardedHeaders();
app.UseResponseCompression();

// Proteção defensiva contra cache compartilhado em todas as rotas /api/* (autenticadas e de sessão).
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            var varyAtual = headers.Vary.ToString();
            if (!varyAtual.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Contains(HeaderNames.Cookie, StringComparer.OrdinalIgnoreCase))
            {
                headers.AppendCommaSeparatedValues(HeaderNames.Vary, HeaderNames.Cookie);
            }

            var cacheAtual = headers.CacheControl.ToString();
            if (string.IsNullOrWhiteSpace(cacheAtual) ||
                cacheAtual.Contains("public", StringComparison.OrdinalIgnoreCase) ||
                !cacheAtual.Contains("private", StringComparison.OrdinalIgnoreCase))
            {
                headers.CacheControl = "private, no-store, no-cache, must-revalidate";
                headers.Pragma = "no-cache";
            }

            return Task.CompletedTask;
        });
    }

    await next();
});

// Em produção o Caddy termina TLS e redireciona o HTTP público na borda.
if (app.Environment.IsDevelopment())
{
    // A porta explícita de HTTPS (HTTPS_PORT, HTTPS_PORTS ou --urls) é resolvida antes do bind
    // para evitar janela de corrida entre a abertura da porta HTTP e o carregamento do certificado TLS.
    var temPortaHttps = portaHttpsDesenvolvimento.HasValue;
    app.UseWhen(context => !context.Request.IsHttps &&
        (temPortaHttps || app.Urls.Any(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))),
        branch => branch.UseHttpsRedirection());

    app.MapOpenApi();
    app.MapScalarApiReference();
    app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapStaticAssets();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { status = "ok" });
}).AllowAnonymous().ExcludeFromDescription();

app.MapControllers();

app.MapFallbackToFile("/index.html");

var armazenamento = app.Services.GetRequiredService<ArmazenamentoDados>();
Console.WriteLine($"[INIT] Ambiente: {app.Environment.EnvironmentName} | Pasta de Dados: {armazenamento.PastaBase}");
if (!app.Services.GetRequiredService<ServicoAutenticacao>().PossuiUsuariosValidos)
{
    Console.WriteLine("[AVISO] Nenhum usuário válido configurado em Autenticacao:Usuarios. O login permanecerá bloqueado até configurar credenciais fora do repositório.");
}
armazenamento.GarantirPastaBase();

app.Run();
