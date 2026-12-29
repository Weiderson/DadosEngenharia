using System.Security.Claims;
using DadosEngenharia.Server.Seguranca;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Tests;

public sealed class HashSenhaTests
{
    [Fact]
    public void GerarEVerificar_ComPadraoOwasp_GeraSaltsDistintosEValidaCorretamente()
    {
        var hash1 = HashSenha.Gerar("SenhaForte#2026!");
        var hash2 = HashSenha.Gerar("SenhaForte#2026!");

        Assert.NotEqual(hash1, hash2);
        Assert.StartsWith($"pbkdf2-sha512${HashSenha.IteracoesMinimas}$", hash1);
        Assert.True(HashSenha.EhFormatoValido(hash1));
        Assert.True(HashSenha.Verificar("SenhaForte#2026!", hash1));
        Assert.True(HashSenha.Verificar("SenhaForte#2026!", hash2));
        Assert.False(HashSenha.Verificar("SenhaErrada#2026!", hash1));
        Assert.False(HashSenha.Verificar(string.Empty, hash1));
    }

    [Fact]
    public void Gerar_EntradasInvalidas_LancaExcecao()
    {
        Assert.Throws<ArgumentException>(() => HashSenha.Gerar(string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => HashSenha.Gerar("abc", HashSenha.IteracoesMinimas - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HashSenha.Gerar("abc", 5_000_001));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("senha-em-texto-puro")]
    [InlineData("pbkdf2-sha256$220000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha512$100000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha512$nao_numero$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha512$220000$base64_invalido!$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha512$220000$AAAA$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // salt < 16 bytes
    [InlineData("pbkdf2-sha512$220000$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")] // chave < 32 bytes
    public void VerificarEEhFormatoValido_RejeitamHashesMalformadosOuAbaixoDoMinimo(string? hashInvalido)
    {
        Assert.False(HashSenha.EhFormatoValido(hashInvalido));
        Assert.False(HashSenha.Verificar("qualquer-senha", hashInvalido));
    }

    [Fact]
    public void EqualizarTempoVerificacao_AceitaSenhaVaziaOuPreenchidaSemExcecao()
    {
        var erroVazia = Record.Exception(() => HashSenha.EqualizarTempoVerificacao(string.Empty));
        var erroPreenchida = Record.Exception(() => HashSenha.EqualizarTempoVerificacao("senha-teste"));

        Assert.Null(erroVazia);
        Assert.Null(erroPreenchida);
    }

    [Fact]
    public void ServicoAutenticacao_ValidaCredenciaisRejeitaInvalidosEDuplicadosECriaSidUnico()
    {
        var hashOp = HashSenha.Gerar("Operador#2026!");
        var hashVis = HashSenha.Gerar("Visitante#2026!");
        var opcoes = Options.Create(new OpcoesAutenticacao
        {
            Usuarios =
            [
                new UsuarioConfigurado { Usuario = "operador", NomeExibicao = "Operador Demo", Perfil = PerfisAcesso.Operador, SenhaHash = hashOp },
                new UsuarioConfigurado { Usuario = "visitante", NomeExibicao = "", Perfil = PerfisAcesso.Visitante, SenhaHash = hashVis },
                new UsuarioConfigurado { Usuario = "perfilruim", Perfil = "Admin", SenhaHash = hashOp },
                new UsuarioConfigurado { Usuario = "hashruim", Perfil = PerfisAcesso.Visitante, SenhaHash = "texto-puro" },
                new UsuarioConfigurado { Usuario = "dup", Perfil = PerfisAcesso.Visitante, SenhaHash = hashVis },
                new UsuarioConfigurado { Usuario = "DUP", Perfil = PerfisAcesso.Operador, SenhaHash = hashOp }
            ]
        });

        var servico = new ServicoAutenticacao(opcoes, NullLogger<ServicoAutenticacao>.Instance);

        Assert.True(servico.PossuiUsuariosValidos);

        // Login válido (case-insensitive no nome de usuário)
        var op = servico.ValidarCredenciais("  OPERADOR ", "Operador#2026!");
        Assert.NotNull(op);
        Assert.Equal("operador", op.Usuario);
        Assert.Equal("Operador Demo", op.NomeExibicao);
        Assert.Equal(PerfisAcesso.Operador, op.Perfil);

        // NomeExibicao vazio usa o próprio usuário como fallback
        var vis = servico.ValidarCredenciais("visitante", "Visitante#2026!");
        Assert.NotNull(vis);
        Assert.Equal("visitante", vis.NomeExibicao);

        // Rejeições fail-closed
        Assert.Null(servico.ValidarCredenciais("operador", "errada"));
        Assert.Null(servico.ValidarCredenciais("", "Operador#2026!"));
        Assert.Null(servico.ValidarCredenciais("operador", ""));
        Assert.Null(servico.ValidarCredenciais("inexistente", "Operador#2026!"));
        Assert.Null(servico.ValidarCredenciais("perfilruim", "Operador#2026!"));
        Assert.Null(servico.ValidarCredenciais("hashruim", "texto-puro"));
        Assert.Null(servico.ValidarCredenciais("dup", "Visitante#2026!"));
        Assert.Null(servico.ValidarCredenciais("dup", "Operador#2026!"));

        // ClaimsPrincipal inclui sid único a cada sessão
        var p1 = ServicoAutenticacao.CriarPrincipal(op);
        var p2 = ServicoAutenticacao.CriarPrincipal(op);
        var sid1 = p1.FindFirstValue(ServicoAutenticacao.ClaimSessaoId);
        var sid2 = p2.FindFirstValue(ServicoAutenticacao.ClaimSessaoId);
        Assert.False(string.IsNullOrWhiteSpace(sid1));
        Assert.False(string.IsNullOrWhiteSpace(sid2));
        Assert.NotEqual(sid1, sid2);
        Assert.Equal(PerfisAcesso.Operador, p1.FindFirstValue(ClaimTypes.Role));
    }

    [Fact]
    public void ServicoAutenticacao_SemUsuariosValidos_PossuiUsuariosValidosRetornaFalse()
    {
        var opcoes = Options.Create(new OpcoesAutenticacao
        {
            Usuarios =
            [
                new UsuarioConfigurado { Usuario = "u1", Perfil = PerfisAcesso.Operador, SenhaHash = "invalido" },
                new UsuarioConfigurado { Usuario = "u2", Perfil = "Outro", SenhaHash = HashSenha.Gerar("Senha#2026!") }
            ]
        });

        var servico = new ServicoAutenticacao(opcoes, NullLogger<ServicoAutenticacao>.Instance);
        Assert.False(servico.PossuiUsuariosValidos);
    }

    [Fact]
    public void ProvedorDadosSessaoCsrf_VinculaTokenAoUsuarioPerfilESid()
    {
        var provedor = new ProvedorDadosSessaoCsrf();
        var ctxAnon = new DefaultHttpContext();
        var dadosAnon = provedor.GetAdditionalData(ctxAnon);
        Assert.Equal("anon", dadosAnon);
        Assert.True(provedor.ValidateAdditionalData(ctxAnon, dadosAnon));

        var p1 = ServicoAutenticacao.CriarPrincipal(new UsuarioAutenticado("operador", "Op", PerfisAcesso.Operador));
        var p2 = ServicoAutenticacao.CriarPrincipal(new UsuarioAutenticado("operador", "Op", PerfisAcesso.Operador));
        var ctx1 = new DefaultHttpContext { User = p1 };
        var ctx2 = new DefaultHttpContext { User = p2 };

        var dados1 = provedor.GetAdditionalData(ctx1);
        var dados2 = provedor.GetAdditionalData(ctx2);

        Assert.NotEqual(dados1, dados2);
        Assert.True(provedor.ValidateAdditionalData(ctx1, dados1));
        Assert.False(provedor.ValidateAdditionalData(ctx1, dados2)); // outra sessão do mesmo usuário
        Assert.False(provedor.ValidateAdditionalData(ctx1, dadosAnon)); // token pré-login
        Assert.False(provedor.ValidateAdditionalData(ctxAnon, dados1)); // pós-logout
    }

    [Fact]
    public void OpcoesAutenticacao_AplicaPadroesESobrescritasDeDuracaoEJanela()
    {
        var padrao = new OpcoesAutenticacao();
        Assert.Equal(TimeSpan.FromMinutes(30), padrao.ObterDuracaoSessao());
        Assert.Equal(TimeSpan.FromMinutes(5), padrao.ObterJanelaBloqueio());
        Assert.Equal(4_096, padrao.ObterMaxEntradasLimitador());

        var invalido = new OpcoesAutenticacao
        {
            ExpiracaoSessaoMinutos = 0,
            JanelaBloqueioMinutos = -2,
            MaxEntradasLimitadorLogin = 5
        };
        Assert.Equal(TimeSpan.FromMinutes(30), invalido.ObterDuracaoSessao());
        Assert.Equal(TimeSpan.FromMinutes(5), invalido.ObterJanelaBloqueio());
        Assert.Equal(32, invalido.ObterMaxEntradasLimitador());

        var emSegundos = new OpcoesAutenticacao
        {
            ExpiracaoSessaoSegundos = 15,
            JanelaBloqueioSegundos = 10
        };
        Assert.Equal(TimeSpan.FromSeconds(15), emSegundos.ObterDuracaoSessao());
        Assert.Equal(TimeSpan.FromSeconds(10), emSegundos.ObterJanelaBloqueio());
    }

    [Fact]
    public void ServicoAutenticacao_RegistraLogsEstruturadosSemExporCredenciaisERespeitaNivelHabilitado()
    {
        const string senhaSegredo = "Operador#Segredo2026!";
        var hashOp = HashSenha.Gerar(senhaSegredo);
        var opcoes = Options.Create(new OpcoesAutenticacao
        {
            Usuarios =
            [
                new UsuarioConfigurado { Usuario = "operador", NomeExibicao = "Operador Demo", Perfil = PerfisAcesso.Operador, SenhaHash = hashOp },
                new UsuarioConfigurado { Usuario = "hashruim", Perfil = PerfisAcesso.Visitante, SenhaHash = "texto-puro-secreto" },
                new UsuarioConfigurado { Usuario = "dup", Perfil = PerfisAcesso.Visitante, SenhaHash = hashOp },
                new UsuarioConfigurado { Usuario = "DUP", Perfil = PerfisAcesso.Operador, SenhaHash = hashOp }
            ]
        });

        var loggerAtivo = new LoggerCaptura<ServicoAutenticacao>(habilitado: true);
        var servicoAtivo = new ServicoAutenticacao(opcoes, loggerAtivo);

        Assert.NotNull(servicoAtivo.ValidarCredenciais("  operador ", senhaSegredo));
        Assert.Null(servicoAtivo.ValidarCredenciais("hashruim", senhaSegredo));
        Assert.Null(servicoAtivo.ValidarCredenciais("dup", senhaSegredo));

        Assert.Equal(3, loggerAtivo.Registros.Count);
        Assert.Contains(loggerAtivo.Registros, r => r.Nivel == LogLevel.Information && r.Mensagem.Contains("operador") && r.Mensagem.Contains(PerfisAcesso.Operador));
        Assert.Contains(loggerAtivo.Registros, r => r.Nivel == LogLevel.Warning && r.Mensagem.Contains("hashruim") && r.Mensagem.Contains("PBKDF2-SHA512"));
        Assert.Contains(loggerAtivo.Registros, r => r.Nivel == LogLevel.Warning && r.Mensagem.Contains("dup"));
        Assert.All(loggerAtivo.Registros, r =>
        {
            Assert.DoesNotContain(senhaSegredo, r.Mensagem);
            Assert.DoesNotContain(hashOp, r.Mensagem);
            Assert.DoesNotContain("texto-puro-secreto", r.Mensagem);
        });

        // Quando logging está desabilitado, LoggerMessage não registra entradas nem avalia argumentos extras
        var loggerDesabilitado = new LoggerCaptura<ServicoAutenticacao>(habilitado: false);
        var servicoDesabilitado = new ServicoAutenticacao(opcoes, loggerDesabilitado);
        Assert.NotNull(servicoDesabilitado.ValidarCredenciais("operador", senhaSegredo));
        Assert.Empty(loggerDesabilitado.Registros);
    }

    private sealed class LoggerCaptura<T>(bool habilitado) : ILogger<T>
    {
        public List<(LogLevel Nivel, string Mensagem)> Registros { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => habilitado;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Registros.Add((logLevel, formatter(state, exception)));
        }
    }
}
