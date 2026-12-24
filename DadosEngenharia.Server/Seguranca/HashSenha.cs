using System.Security.Cryptography;
using System.Text;

namespace DadosEngenharia.Server.Seguranca;

// PBKDF2-HMAC-SHA512 sem dependências externas, com mínimo OWASP (220.000 iterações),
// salt aleatório e comparação em tempo constante.
public static class HashSenha
{
    private const string Prefixo = "pbkdf2-sha512";
    public const int IteracoesMinimas = 220_000;
    public const int IteracoesPadrao = 220_000;
    private const int IteracoesMaximas = 5_000_000;
    private const int TamanhoSalt = 16;
    private const int TamanhoChave = 32;

    // Hash fictício para equalizar o tempo de resposta quando o usuário não existe ou o hash é inválido.
    private static readonly string HashFicticio = Gerar("senha-ficticia-para-equalizacao-de-tempo");

    public static string Gerar(string senha, int iteracoes = IteracoesPadrao)
    {
        if (string.IsNullOrEmpty(senha))
            throw new ArgumentException("A senha não pode ser vazia.", nameof(senha));
        if (iteracoes < IteracoesMinimas || iteracoes > IteracoesMaximas)
            throw new ArgumentOutOfRangeException(nameof(iteracoes), $"Iterações devem ficar entre {IteracoesMinimas} e {IteracoesMaximas}.");

        var salt = RandomNumberGenerator.GetBytes(TamanhoSalt);
        var chave = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(senha),
            salt,
            iteracoes,
            HashAlgorithmName.SHA512,
            TamanhoChave);

        return $"{Prefixo}${iteracoes}${Convert.ToBase64String(salt)}${Convert.ToBase64String(chave)}";
    }

    public static bool EhFormatoValido(string? hashArmazenado) =>
        TentarAnalisar(hashArmazenado, out _, out _, out _);

    public static bool Verificar(string senha, string? hashArmazenado)
    {
        if (string.IsNullOrEmpty(senha))
            return false;

        if (!TentarAnalisar(hashArmazenado, out var iteracoes, out var salt, out var esperado))
            return false;

        var derivado = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(senha),
            salt,
            iteracoes,
            HashAlgorithmName.SHA512,
            esperado.Length);

        return CryptographicOperations.FixedTimeEquals(derivado, esperado);
    }

    public static void EqualizarTempoVerificacao(string senha)
    {
        _ = Verificar(string.IsNullOrEmpty(senha) ? "x" : senha, HashFicticio);
    }

    private static bool TentarAnalisar(
        string? hashArmazenado,
        out int iteracoes,
        out byte[] salt,
        out byte[] esperado)
    {
        iteracoes = 0;
        salt = [];
        esperado = [];

        if (string.IsNullOrWhiteSpace(hashArmazenado))
            return false;

        var partes = hashArmazenado.Trim().Split('$');
        if (partes.Length != 4 || !string.Equals(partes[0], Prefixo, StringComparison.Ordinal))
            return false;

        if (!int.TryParse(partes[1], out iteracoes) || iteracoes < IteracoesMinimas || iteracoes > IteracoesMaximas)
            return false;

        try
        {
            salt = Convert.FromBase64String(partes[2]);
            esperado = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return salt.Length >= TamanhoSalt && esperado.Length >= TamanhoChave;
    }
}
