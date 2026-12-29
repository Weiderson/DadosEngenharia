using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Seguranca;

public sealed record UsuarioAutenticado(string Usuario, string NomeExibicao, string Perfil);

public sealed partial class ServicoAutenticacao(
    IOptions<OpcoesAutenticacao> opcoes,
    ILogger<ServicoAutenticacao> logger)
{
    public const string ClaimSessaoId = "sid";

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Configuração ambígua: usuário duplicado {Usuario}. Login recusado.")]
    private static partial void LogUsuarioDuplicado(ILogger logger, string usuario);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Usuário {Usuario} possui perfil inválido ou SenhaHash fora do padrão PBKDF2-SHA512 (>= {MinIteracoes} iterações).")]
    private static partial void LogConfiguracaoUsuarioInvalida(ILogger logger, string usuario, int minIteracoes);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Autenticação concluída para usuário {Usuario} com perfil {Perfil}.")]
    private static partial void LogAutenticacaoConcluida(ILogger logger, string usuario, string perfil);

    public bool PossuiUsuariosValidos
    {
        get
        {
            var usuarios = opcoes.Value.Usuarios;
            var contagemNomes = usuarios
                .Where(u => !string.IsNullOrWhiteSpace(u.Usuario))
                .GroupBy(u => u.Usuario.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            return usuarios.Any(u =>
                !string.IsNullOrWhiteSpace(u.Usuario) &&
                contagemNomes.GetValueOrDefault(u.Usuario.Trim()) == 1 &&
                PerfisAcesso.EhValido(u.Perfil) &&
                HashSenha.EhFormatoValido(u.SenhaHash));
        }
    }

    public UsuarioAutenticado? ValidarCredenciais(string? usuario, string? senha)
    {
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrEmpty(senha))
            return null;

        var nomeNormalizado = usuario.Trim();
        var correspondencias = opcoes.Value.Usuarios
            .Where(u => string.Equals(u.Usuario?.Trim(), nomeNormalizado, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (correspondencias.Count != 1)
        {
            if (correspondencias.Count > 1)
            {
                LogUsuarioDuplicado(logger, nomeNormalizado);
            }
            HashSenha.EqualizarTempoVerificacao(senha);
            return null;
        }

        var encontrado = correspondencias[0];
        if (!PerfisAcesso.EhValido(encontrado.Perfil) || !HashSenha.EhFormatoValido(encontrado.SenhaHash))
        {
            LogConfiguracaoUsuarioInvalida(logger, nomeNormalizado, HashSenha.IteracoesMinimas);
            HashSenha.EqualizarTempoVerificacao(senha);
            return null;
        }

        if (!HashSenha.Verificar(senha, encontrado.SenhaHash))
            return null;

        var usuarioNormalizado = encontrado.Usuario.Trim();
        var exibicao = string.IsNullOrWhiteSpace(encontrado.NomeExibicao)
            ? usuarioNormalizado
            : encontrado.NomeExibicao.Trim();

        LogAutenticacaoConcluida(logger, usuarioNormalizado, encontrado.Perfil);

        return new UsuarioAutenticado(usuarioNormalizado, exibicao, encontrado.Perfil);
    }

    public static ClaimsPrincipal CriarPrincipal(UsuarioAutenticado usuario)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, usuario.Usuario),
            new(ClaimTypes.Name, usuario.Usuario),
            new("nome_exibicao", usuario.NomeExibicao),
            new(ClaimTypes.Role, usuario.Perfil),
            new(ClaimSessaoId, Guid.NewGuid().ToString("N"))
        };
        var identidade = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identidade);
    }
}
