using System.Security.Claims;
using DadosEngenharia.Server.Seguranca;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Controllers;

public sealed record RequisicaoLogin(string Usuario, string Senha);

public sealed record RespostaSessao(
    bool Autenticado,
    string? Usuario,
    string? NomeExibicao,
    string? Perfil);

[ApiController]
[Route("api/[controller]")]
public class AuthController(
    ServicoAutenticacao servicoAuth,
    LimitadorTentativasLogin limitador,
    IAntiforgery antiforgery,
    IOptions<OpcoesAutenticacao> opcoes,
    IWebHostEnvironment env,
    TimeProvider relogio) : ControllerBase
{
    [HttpGet("csrf")]
    [AllowAnonymous]
    public IActionResult ObterCsrf()
    {
        AplicarSemCache();
        var token = CookiesCsrf.Emitir(HttpContext, antiforgery, env.IsDevelopment());
        return Ok(new { token });
    }

    [HttpGet("sessao")]
    [AllowAnonymous]
    public ActionResult<RespostaSessao> ObterSessao()
    {
        AplicarSemCache();
        CookiesCsrf.Emitir(HttpContext, antiforgery, env.IsDevelopment());

        if (User.Identity?.IsAuthenticated != true)
            return Ok(new RespostaSessao(false, null, null, null));

        var usuario = User.Identity.Name;
        var nomeExibicao = User.FindFirstValue("nome_exibicao") ?? usuario;
        var perfil = User.FindFirstValue(ClaimTypes.Role);
        return Ok(new RespostaSessao(true, usuario, nomeExibicao, perfil));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ValidarCsrf]
    public async Task<ActionResult<RespostaSessao>> Login([FromBody] RequisicaoLogin? requisicao)
    {
        AplicarSemCache();
        var usuarioInformado = requisicao?.Usuario?.Trim() ?? string.Empty;
        var senhaInformada = requisicao?.Senha ?? string.Empty;
        var ipRemoto = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";

        var limite = limitador.VerificarBloqueio(ipRemoto, usuarioInformado);
        if (limite.Bloqueado)
        {
            Response.Headers.RetryAfter = limite.SegundosRestantes.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                mensagem = $"Muitas tentativas de login. Aguarde {limite.SegundosRestantes} s antes de tentar novamente."
            });
        }

        var autenticado = servicoAuth.ValidarCredenciais(usuarioInformado, senhaInformada);
        if (autenticado is null)
        {
            limitador.RegistrarFalha(ipRemoto, usuarioInformado);
            return Unauthorized(new { mensagem = "Usuário ou senha inválidos." });
        }

        limitador.LimparUsuario(ipRemoto, usuarioInformado);

        var principal = ServicoAutenticacao.CriarPrincipal(autenticado);
        var propriedades = new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = false,
            ExpiresUtc = relogio.GetUtcNow().Add(opcoes.Value.ObterDuracaoSessao())
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            propriedades);

        // Atualiza HttpContext.User antes de emitir o novo token CSRF vinculado ao usuário logado.
        HttpContext.User = principal;
        CookiesCsrf.Emitir(HttpContext, antiforgery, env.IsDevelopment());

        return Ok(new RespostaSessao(true, autenticado.Usuario, autenticado.NomeExibicao, autenticado.Perfil));
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [ValidarCsrf]
    public async Task<IActionResult> Logout()
    {
        AplicarSemCache();
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        CookiesCsrf.Emitir(HttpContext, antiforgery, env.IsDevelopment());
        return Ok(new { mensagem = "Sessão encerrada com sucesso." });
    }

    private void AplicarSemCache()
    {
        Response.Headers.CacheControl = "private, no-store, no-cache, must-revalidate";
        Response.Headers.Pragma = "no-cache";
    }
}
