using DadosEngenharia.Server.Seguranca;

namespace DadosEngenharia.Server.Tests;

public sealed class UtilitarioHashCliTests
{
    [Fact]
    public async Task ExecutarAsync_EntradaRedirecionadaValida_GeraHashVerificavelERetornaZero()
    {
        using var entrada = new StringReader("SenhaForte#2026\n");
        using var saida = new StringWriter();
        using var erro = new StringWriter();

        var codigo = await UtilitarioHashCli.ExecutarAsync(
            entrada, saida, erro, entradaRedirecionada: true);

        Assert.Equal(0, codigo);
        Assert.Equal(string.Empty, erro.ToString());
        var hash = saida.ToString().Trim();
        Assert.StartsWith("pbkdf2-sha512$", hash, StringComparison.Ordinal);
        Assert.True(HashSenha.Verificar("SenhaForte#2026", hash));
    }

    [Fact]
    public async Task ExecutarAsync_EntradaRedirecionadaVazia_EscreveErroERetornaUm()
    {
        using var entrada = new StringReader(string.Empty);
        using var saida = new StringWriter();
        using var erro = new StringWriter();

        var codigo = await UtilitarioHashCli.ExecutarAsync(
            entrada, saida, erro, entradaRedirecionada: true);

        Assert.Equal(1, codigo);
        Assert.Equal(string.Empty, saida.ToString());
        Assert.Contains("Senha vazia", erro.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecutarAsync_ModoInterativo_TrataBackspaceCaracteresDeControleEGeraHash()
    {
        var teclas = new Queue<ConsoleKeyInfo>(
        [
            new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false),
            new ConsoleKeyInfo('A', ConsoleKey.A, true, false, false),
            new ConsoleKeyInfo('X', ConsoleKey.X, true, false, false),
            new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false),
            new ConsoleKeyInfo('\t', ConsoleKey.Tab, false, false, false),
            new ConsoleKeyInfo('b', ConsoleKey.B, false, false, false),
            new ConsoleKeyInfo('9', ConsoleKey.D9, false, false, false),
            new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false),
        ]);

        using var entrada = new StringReader(string.Empty);
        using var saida = new StringWriter();
        using var erro = new StringWriter();

        var codigo = await UtilitarioHashCli.ExecutarAsync(
            entrada, saida, erro, entradaRedirecionada: false, lerTecla: () => teclas.Dequeue());

        Assert.Equal(0, codigo);
        Assert.Contains("Informe a senha", erro.ToString(), StringComparison.Ordinal);
        var hash = saida.ToString().Trim();
        Assert.True(HashSenha.Verificar("Ab9", hash));
    }

    [Fact]
    public async Task ExecutarAsync_ModoInterativoSemCaracteres_RetornaUm()
    {
        var teclas = new Queue<ConsoleKeyInfo>(
        [
            new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false),
        ]);

        using var entrada = new StringReader(string.Empty);
        using var saida = new StringWriter();
        using var erro = new StringWriter();

        var codigo = await UtilitarioHashCli.ExecutarAsync(
            entrada, saida, erro, entradaRedirecionada: false, lerTecla: () => teclas.Dequeue());

        Assert.Equal(1, codigo);
        Assert.Equal(string.Empty, saida.ToString());
        Assert.Contains("Senha vazia", erro.ToString(), StringComparison.Ordinal);
    }
}
