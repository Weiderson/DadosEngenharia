using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DadosEngenharia.Server.Seguranca;

// Vincula criptograficamente o token nativo do ASP.NET Core Antiforgery ao usuário, perfil e ID único da sessão (sid).
// Assim, tokens emitidos antes do login, após logout, em outra sessão do mesmo usuário ou antes da alternância de perfil
// são rejeitados automaticamente pelo IAntiforgery.ValidateRequestAsync.
public sealed class ProvedorDadosSessaoCsrf : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return "anon";

        var usuario = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var perfil = context.User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var sid = context.User.FindFirstValue(ServicoAutenticacao.ClaimSessaoId) ?? string.Empty;
        return $"auth:{usuario}:{perfil}:{sid}";
    }

    public bool ValidateAdditionalData(HttpContext context, string additionalData)
    {
        var esperado = GetAdditionalData(context);
        var bytesEsperado = Encoding.UTF8.GetBytes(esperado);
        var bytesRecebido = Encoding.UTF8.GetBytes(additionalData ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(bytesEsperado, bytesRecebido);
    }
}

public static class CookiesCsrf
{
    public const string NomeCookieLegivel = "XSRF-TOKEN";
    public const string NomeCabecalho = "X-XSRF-TOKEN";

    public static string Emitir(HttpContext context, IAntiforgery antiforgery, bool ambienteDesenvolvimento)
    {
        // O cookie DadosEngenharia.Antiforgery (HttpOnly, protegido por Data Protection) + o RequestToken
        // vinculado a (CookieToken + User + sid via IAntiforgeryAdditionalDataProvider) são gerados pelo IAntiforgery nativo.
        // O cookie XSRF-TOKEN apenas transporta o RequestToken assinado para que o Angular o envie em X-XSRF-TOKEN.
        var tokens = antiforgery.GetAndStoreTokens(context);
        var token = tokens.RequestToken ?? string.Empty;
        context.Response.Cookies.Append(NomeCookieLegivel, token, new CookieOptions
        {
            HttpOnly = false,
            IsEssential = true,
            Path = "/",
            Expires = null,
            SameSite = SameSiteMode.Strict,
            Secure = !ambienteDesenvolvimento || context.Request.IsHttps
        });
        return token;
    }
}

// Executa como IAsyncActionFilter (após [Authorize]), preservando 401/403 antes da checagem CSRF.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ValidarCsrfAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new BadRequestObjectResult(new
            {
                mensagem = "Token de proteção CSRF ausente ou inválido. Recarregue a página e tente novamente."
            });
            return;
        }

        await next();
    }
}
