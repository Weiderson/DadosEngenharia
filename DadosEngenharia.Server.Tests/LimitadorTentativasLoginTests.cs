using DadosEngenharia.Server.Seguranca;
using DadosEngenharia.Server.Tests.Suporte;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Tests;

public sealed class LimitadorTentativasLoginTests
{
    private static LimitadorTentativasLogin CriarLimitador(
        RelogioFalso relogio,
        int maxTentativas = 3,
        int janelaSegundos = 60,
        int maxEntradas = 64)
    {
        var opcoes = Options.Create(new OpcoesAutenticacao
        {
            MaxTentativasLogin = maxTentativas,
            JanelaBloqueioSegundos = janelaSegundos,
            MaxEntradasLimitadorLogin = maxEntradas
        });
        return new LimitadorTentativasLogin(opcoes, relogio);
    }

    [Fact]
    public void BloqueiaAposLimite_RetornaSegundosRestantes_ELiberaAposExpiracaoDaJanela()
    {
        var relogio = new RelogioFalso();
        var limitador = CriarLimitador(relogio, maxTentativas: 3, janelaSegundos: 60);

        Assert.False(limitador.VerificarBloqueio("10.0.0.1", "operador").Bloqueado);

        limitador.RegistrarFalha("10.0.0.1", "operador");
        limitador.RegistrarFalha("10.0.0.1", "operador");
        Assert.False(limitador.VerificarBloqueio("10.0.0.1", "operador").Bloqueado);

        // 3ª falha atinge limite
        limitador.RegistrarFalha("10.0.0.1", "operador");
        var bloqueio = limitador.VerificarBloqueio("10.0.0.1", "operador");
        Assert.True(bloqueio.Bloqueado);
        Assert.Equal(60, bloqueio.SegundosRestantes);

        // Outro usuário no mesmo IP continua liberado enquanto abaixo do limite global por IP (3 * 3 = 9)
        Assert.False(limitador.VerificarBloqueio("10.0.0.1", "visitante").Bloqueado);

        // Avança 25 s: ainda bloqueado com 35 s restantes
        relogio.Avancar(TimeSpan.FromSeconds(25));
        var parcial = limitador.VerificarBloqueio("10.0.0.1", "operador");
        Assert.True(parcial.Bloqueado);
        Assert.Equal(35, parcial.SegundosRestantes);

        // Avança mais 35 s (total 60 s): janela expirou, volta liberado e limpa entrada expirada
        relogio.Avancar(TimeSpan.FromSeconds(35));
        var liberado = limitador.VerificarBloqueio("10.0.0.1", "operador");
        Assert.False(liberado.Bloqueado);
        Assert.Equal(0, liberado.SegundosRestantes);
    }

    [Fact]
    public void LimparUsuario_RemoveBloqueioDoUsuarioMantendoContagemDoIp()
    {
        var relogio = new RelogioFalso();
        var limitador = CriarLimitador(relogio, maxTentativas: 2, janelaSegundos: 120);

        limitador.RegistrarFalha("10.0.0.2", "operador");
        limitador.RegistrarFalha("10.0.0.2", "operador");
        Assert.True(limitador.VerificarBloqueio("10.0.0.2", "operador").Bloqueado);

        limitador.LimparUsuario("10.0.0.2", "OPERADOR");
        Assert.False(limitador.VerificarBloqueio("10.0.0.2", "operador").Bloqueado);
    }

    [Fact]
    public void FloodDeUsuariosAleatorios_RespeitaTetoDeMemoriaEPreservaBloqueioPorIp()
    {
        var relogio = new RelogioFalso();
        var limitador = CriarLimitador(relogio, maxTentativas: 3, janelaSegundos: 300, maxEntradas: 32);

        // 100 usuários distintos (inclusive strings muito longas) do mesmo IP
        for (int i = 0; i < 100; i++)
        {
            var usuarioLongo = $"atacante_{i}_" + new string('x', 180);
            limitador.RegistrarFalha("198.51.100.9", usuarioLongo);
        }

        // Controle rígido do crescimento de memória (teto = 32)
        Assert.InRange(limitador.ContagemEntradas, 1, 32);

        // Mesmo após eviction das chaves de usuário, o bloqueio global por IP (limite 9) continua ativo
        var bloqIp = limitador.VerificarBloqueio("198.51.100.9", "usuario_novo");
        Assert.True(bloqIp.Bloqueado);
        Assert.True(bloqIp.SegundosRestantes > 0);

        // Após expiração + nova tentativa de outro IP, as entradas expiradas são limpas
        relogio.Avancar(TimeSpan.FromSeconds(301));
        Assert.False(limitador.VerificarBloqueio("198.51.100.9", "usuario_novo").Bloqueado);
    }

    [Fact]
    public async Task TentativasConcorrentes_ThreadSafeRespeitaLimiteETetoDeMemoria()
    {
        var relogio = new RelogioFalso();
        var limitador = CriarLimitador(relogio, maxTentativas: 5, janelaSegundos: 120, maxEntradas: 32);

        // 16 tarefas paralelas batendo no mesmo (IP, usuário) e em 80 usuários aleatórios
        var tarefas = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                limitador.RegistrarFalha("192.0.2.10", "operador");
                _ = limitador.VerificarBloqueio("192.0.2.10", "operador");
                limitador.RegistrarFalha("192.0.2.20", $"rand_{worker}_{i}");
            }
        }));

        await Task.WhenAll(tarefas);

        Assert.True(limitador.VerificarBloqueio("192.0.2.10", "operador").Bloqueado);
        Assert.True(limitador.VerificarBloqueio("192.0.2.20", "qualquer").Bloqueado);
        Assert.InRange(limitador.ContagemEntradas, 1, 32);
    }
}
