namespace DadosEngenharia.Server.Seguranca;

// Utilitário CLI para gerar hash PBKDF2-SHA512 sem armazenar senhas em texto puro no repositório.
internal static class UtilitarioHashCli
{
    public static async Task<int> ExecutarAsync(
        TextReader entrada,
        TextWriter saida,
        TextWriter erro,
        bool entradaRedirecionada,
        Func<ConsoleKeyInfo>? lerTecla = null,
        CancellationToken ct = default)
    {
        string? senha;
        if (entradaRedirecionada)
        {
            senha = await entrada.ReadLineAsync(ct);
        }
        else
        {
            var leitorTecla = lerTecla ?? (() => Console.ReadKey(intercept: true));
            await erro.WriteAsync("Informe a senha para gerar o hash: ");
            var chars = new List<char>();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var tecla = leitorTecla();
                if (tecla.Key == ConsoleKey.Enter)
                {
                    await erro.WriteLineAsync();
                    break;
                }
                if (tecla.Key == ConsoleKey.Backspace && chars.Count > 0)
                {
                    chars.RemoveAt(chars.Count - 1);
                    continue;
                }
                if (!char.IsControl(tecla.KeyChar))
                {
                    chars.Add(tecla.KeyChar);
                }
            }
            senha = new string(chars.ToArray());
        }

        if (string.IsNullOrEmpty(senha))
        {
            await erro.WriteLineAsync("Senha vazia. Operação cancelada.");
            return 1;
        }

        await saida.WriteLineAsync(HashSenha.Gerar(senha));
        return 0;
    }
}
