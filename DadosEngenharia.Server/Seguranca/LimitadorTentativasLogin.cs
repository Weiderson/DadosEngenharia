using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace DadosEngenharia.Server.Seguranca;

public readonly record struct ResultadoLimiteLogin(bool Bloqueado, int SegundosRestantes);

// Limita tentativas falhas de login por (IP, usuário) e por IP, com expiração de janela,
// normalização de chaves e teto rígido de entradas em memória contra DoS por flood de usuários.
public sealed class LimitadorTentativasLogin(
    IOptions<OpcoesAutenticacao> opcoes,
    TimeProvider relogio)
{
    private const int TamanhoMaximoIp = 64;
    private const int TamanhoMaximoUsuario = 64;
    private static readonly TimeSpan IntervaloMinimoVarredura = TimeSpan.FromSeconds(30);

    private sealed class RegistroTentativa
    {
        public int Falhas;
        public DateTimeOffset JanelaExpiraEm;
    }

    private readonly ConcurrentDictionary<string, RegistroTentativa> registros = new(StringComparer.OrdinalIgnoreCase);
    private readonly object travaManutencao = new();
    private DateTimeOffset ultimaVarredura = DateTimeOffset.MinValue;

    public int ContagemEntradas => registros.Count;

    public ResultadoLimiteLogin VerificarBloqueio(string chaveIp, string usuario)
    {
        var agora = relogio.GetUtcNow();
        var limite = Math.Max(1, opcoes.Value.MaxTentativasLogin);
        var limiteIp = limite * 3;

        var ipNorm = NormalizarIp(chaveIp);
        var bloqUsuario = VerificarChave(ChaveUsuario(ipNorm, usuario), limite, agora);
        if (bloqUsuario.Bloqueado) return bloqUsuario;

        return VerificarChave(ChaveIp(ipNorm), limiteIp, agora);
    }

    public void RegistrarFalha(string chaveIp, string usuario)
    {
        var agora = relogio.GetUtcNow();
        var janela = opcoes.Value.ObterJanelaBloqueio();
        var ipNorm = NormalizarIp(chaveIp);

        GarantirCapacidade(agora);
        Incrementar(ChaveIp(ipNorm), agora, janela);
        Incrementar(ChaveUsuario(ipNorm, usuario), agora, janela);
        GarantirCapacidade(agora);
    }

    public void LimparUsuario(string chaveIp, string usuario)
    {
        registros.TryRemove(ChaveUsuario(NormalizarIp(chaveIp), usuario), out _);
    }

    private ResultadoLimiteLogin VerificarChave(string chave, int limite, DateTimeOffset agora)
    {
        if (!registros.TryGetValue(chave, out var registro))
            return new(false, 0);

        lock (registro)
        {
            if (agora >= registro.JanelaExpiraEm)
            {
                registros.TryRemove(new KeyValuePair<string, RegistroTentativa>(chave, registro));
                return new(false, 0);
            }

            if (registro.Falhas >= limite)
            {
                var segundos = (int)Math.Ceiling((registro.JanelaExpiraEm - agora).TotalSeconds);
                return new(true, Math.Max(1, segundos));
            }

            return new(false, 0);
        }
    }

    private void Incrementar(string chave, DateTimeOffset agora, TimeSpan janela)
    {
        var registro = registros.GetOrAdd(chave, _ => new RegistroTentativa { JanelaExpiraEm = agora + janela });
        lock (registro)
        {
            if (agora >= registro.JanelaExpiraEm)
            {
                registro.Falhas = 0;
                registro.JanelaExpiraEm = agora + janela;
            }
            registro.Falhas++;
        }
    }

    private void GarantirCapacidade(DateTimeOffset agora)
    {
        var maxEntradas = opcoes.Value.ObterMaxEntradasLimitador();
        var acimaDoTeto = registros.Count >= maxEntradas;
        var precisaVarreduraPeriodica =
            registros.Count >= Math.Max(32, maxEntradas / 4) &&
            agora - ultimaVarredura >= IntervaloMinimoVarredura;

        if (!acimaDoTeto && !precisaVarreduraPeriodica)
            return;

        lock (travaManutencao)
        {
            // 1. Remove todas as entradas expiradas.
            foreach (var par in registros)
            {
                bool expirado;
                lock (par.Value) { expirado = agora >= par.Value.JanelaExpiraEm; }
                if (expirado)
                    registros.TryRemove(par);
            }

            ultimaVarredura = agora;

            // 2. Se ainda exceder o teto em memória, remove excedente priorizando chaves de usuário (u:)
            //    mais próximas de expirar para preservar bloqueios ativos por IP (ip:).
            if (registros.Count < maxEntradas)
                return;

            var limiteAlvo = Math.Max(1, (int)(maxEntradas * 0.85));
            var excedente = registros.Count - limiteAlvo;
            if (excedente <= 0)
                return;

            var candidatos = registros
                .Select(par =>
                {
                    DateTimeOffset expira;
                    lock (par.Value) { expira = par.Value.JanelaExpiraEm; }
                    var ehChaveIp = par.Key.StartsWith("ip:", StringComparison.OrdinalIgnoreCase);
                    return (par, ehChaveIp, expira);
                })
                .OrderBy(item => item.ehChaveIp) // false (u:) antes de true (ip:)
                .ThenBy(item => item.expira)
                .Take(excedente)
                .ToList();

            foreach (var item in candidatos)
            {
                registros.TryRemove(item.par);
            }
        }
    }

    private static string NormalizarIp(string ip)
    {
        var limpo = (ip ?? string.Empty).Trim();
        if (limpo.Length == 0) return "desconhecido";
        return limpo.Length <= TamanhoMaximoIp ? limpo : limpo[..TamanhoMaximoIp];
    }

    private static string NormalizarUsuario(string usuario)
    {
        var limpo = (usuario ?? string.Empty).Trim().ToLowerInvariant();
        if (limpo.Length <= TamanhoMaximoUsuario)
            return limpo;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(limpo)))[..16];
        return $"{limpo[..32]}#{hash}";
    }

    private static string ChaveUsuario(string ipNorm, string usuario) =>
        $"u:{ipNorm}:{NormalizarUsuario(usuario)}";

    private static string ChaveIp(string ipNorm) => $"ip:{ipNorm}";
}
