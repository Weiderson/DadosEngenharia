"""Suíte completa de segurança (Etapa 5 / A-03 + Revisão Complementar) sem bypass.

Valida:
1. PBKDF2-HMAC-SHA512 com mínimo OWASP (220.000 iterações) via CLI --gerar-hash e rejeição de hashes < 220.000.
2. Credenciais ausentes, texto puro, perfil inválido, usuário duplicado e cookie forjado -> 401.
3. Sem bypass em Development e Production (401 em todas as rotas protegidas).
4. Proteção CSRF nativa do ASP.NET Core vinculada à sessão (IAntiforgery + sid):
   - Rejeição de token ausente/inválido e de ataque double-submit simples (cookie == header forjado).
   - Rejeição de token de outra sessão anônima no login.
   - Rejeição de token pré-login após autenticação.
   - Rejeição de token de outra sessão autenticada do mesmo usuário.
   - Alternância de usuário (Visitante -> Operador): token anterior rejeitado e novo token aceito.
   - Logout + novo login do mesmo usuário: token da sessão anterior rejeitado após logout e na nova sessão.
5. Limitador de tentativas de login: 429 + Retry-After, expiração real do bloqueio e teto de memória sob flood.
6. Expiração real da sessão por cookie (HTTP 401).
7. Proteção contra cache compartilhado (Cache-Control private/no-store + Vary: Cookie) em todas as rotas /api/*.
8. AllowedHosts fail-closed (HTTP 400) e cookies Secure + HttpOnly + SameSite=Strict em Production.
"""
from contextlib import contextmanager
from datetime import datetime
from http.client import HTTPConnection
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time

import polars as pl

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import (
    ClienteAutenticado,
    ITERACOES_OWASP_MINIMAS,
    SENHA_OPERADOR,
    SENHA_VISITANTE,
    USUARIO_OPERADOR,
    USUARIO_VISITANTE,
    env_usuarios_teste,
    gerar_hash_pbkdf2,
)

ROOT = Path(__file__).resolve().parents[1]


def localizar_dll():
    for cfg in ("Release", "Debug"):
        caminho = ROOT / f"DadosEngenharia.Server/bin/{cfg}/net10.0/DadosEngenharia.Server.dll"
        if caminho.is_file():
            return caminho
    raise FileNotFoundError("Compile a API antes: dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Release")


def porta_livre():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def cabecalho(hdrs: dict, nome: str) -> str:
    alvo = nome.lower()
    for k, v in hdrs.items():
        if k.lower() == alvo:
            return v
    return ""


def afirmar_sem_cache_compartilhado(hdrs: dict, exigir_no_store: bool = True, contexto: str = ""):
    cc = cabecalho(hdrs, "Cache-Control").lower()
    vary = cabecalho(hdrs, "Vary").lower()
    assert "public" not in cc, f"{contexto}: Cache-Control não pode conter public ({cc})"
    assert "private" in cc, f"{contexto}: Cache-Control deve conter private ({cc})"
    if exigir_no_store:
        assert "no-store" in cc, f"{contexto}: Cache-Control deve conter no-store ({cc})"
    else:
        assert "no-cache" in cc, f"{contexto}: Cache-Control deve conter no-cache ({cc})"
    vary_itens = [item.strip() for item in vary.split(",") if item.strip()]
    assert "cookie" in vary_itens, f"{contexto}: Vary deve conter Cookie ({vary})"


@contextmanager
def servidor_isolado(ambiente: str, extra_env: dict | None = None, incluir_usuarios_padrao: bool = True):
    dll = localizar_dll()
    with tempfile.TemporaryDirectory(prefix="dadoseng_seg_") as tmp:
        dados = Path(tmp) / "dados"
        dados.mkdir()
        pl.DataFrame(
            [(1, datetime.now().replace(microsecond=0), "Forno 01", "TT-01", "Temperatura", "°C", 1465.0, 1465.0, 0.0)],
            orient="row",
            schema={
                "Id": pl.Int64, "DataHora": pl.Datetime("ms"), "Equipamento": pl.String,
                "Sensor": pl.String, "Grandeza": pl.String, "Unidade": pl.String,
                "Valor": pl.Float64, "ValorReferencia": pl.Float64, "DesvioReferencia": pl.Float64,
            },
        ).write_parquet(dados / "dados_campo.parquet")

        port = porta_livre()
        env = {k: v for k, v in os.environ.items()
               if not k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES"))}
        env.update(
            ASPNETCORE_ENVIRONMENT=ambiente,
            DOTNET_ENVIRONMENT=ambiente,
            Dados__PastaBase=str(dados),
        )
        if incluir_usuarios_padrao:
            env.update(env_usuarios_teste(extra_env))
        elif extra_env:
            env.update(extra_env)

        proc = subprocess.Popen(
            ["dotnet", str(dll), "--urls", f"http://127.0.0.1:{port}", "--Logging:LogLevel:Default", "Warning"],
            cwd=tmp,
            env=env,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        try:
            for _ in range(150):
                try:
                    with socket.create_connection(("127.0.0.1", port), timeout=0.2):
                        break
                except OSError:
                    time.sleep(0.1)
            yield f"http://127.0.0.1:{port}", port, dados
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)


def testar_cli_gerar_hash_owasp():
    dll = localizar_dll()
    res = subprocess.run(
        ["dotnet", str(dll), "--gerar-hash"],
        input="Senha#OWASP2026!\n",
        capture_output=True,
        text=True,
        timeout=30,
    )
    assert res.returncode == 0, (res.returncode, res.stderr)
    saida = res.stdout.strip()
    partes = saida.split("$")
    assert len(partes) == 4 and partes[0] == "pbkdf2-sha512", saida
    iteracoes = int(partes[1])
    assert iteracoes >= ITERACOES_OWASP_MINIMAS, f"Esperado >= {ITERACOES_OWASP_MINIMAS}, gerado {iteracoes}"
    print(f"OK CLI --gerar-hash gera PBKDF2-HMAC-SHA512 com {iteracoes} iterações (>= {ITERACOES_OWASP_MINIMAS})")


def testar_credenciais_ausentes_e_invalidas():
    # 1. Sem usuários configurados -> nenhum acesso permitido
    with servidor_isolado("Development", incluir_usuarios_padrao=False) as (base, _, _):
        cli = ClienteAutenticado(base)
        cli.obter_csrf()
        assert cli.login("qualquer", "qualquer")[0] == 401
        assert cli.login("", "")[0] == 401
        assert cli.request("GET", "/api/simulacao/status")[0] == 401
        # Cookie de sessão forjado também é rejeitado (401)
        st_forj, _, _ = cli.request(
            "GET", "/api/simulacao/status",
            headers={"Cookie": "DadosEngenharia.Sessao=CfDJ8ForjadoInvalido123456"},
        )
        assert st_forj == 401, st_forj
    print("OK sem usuários configurados e cookie forjado retornam 401")

    # 2. Configurações inválidas: hash < 220k, texto puro, hash vazio, perfil inválido e usuário duplicado
    cfg_invalida = {
        "Autenticacao__MaxTentativasLogin": "50",
        "Autenticacao__Usuarios__0__Usuario": "fraco",
        "Autenticacao__Usuarios__0__Perfil": "Operador",
        "Autenticacao__Usuarios__0__SenhaHash": gerar_hash_pbkdf2("SenhaFraca123!", iteracoes=100_000),
        "Autenticacao__Usuarios__1__Usuario": "textopuro",
        "Autenticacao__Usuarios__1__Perfil": "Operador",
        "Autenticacao__Usuarios__1__SenhaHash": "SenhaEmTextoPuro!",
        "Autenticacao__Usuarios__2__Usuario": "semhash",
        "Autenticacao__Usuarios__2__Perfil": "Visitante",
        "Autenticacao__Usuarios__2__SenhaHash": "",
        "Autenticacao__Usuarios__3__Usuario": "perfilruim",
        "Autenticacao__Usuarios__3__Perfil": "Administrador",
        "Autenticacao__Usuarios__3__SenhaHash": gerar_hash_pbkdf2("SenhaValida123!"),
        "Autenticacao__Usuarios__4__Usuario": "duplicado",
        "Autenticacao__Usuarios__4__Perfil": "Visitante",
        "Autenticacao__Usuarios__4__SenhaHash": gerar_hash_pbkdf2("SenhaDup1!"),
        "Autenticacao__Usuarios__5__Usuario": "duplicado",
        "Autenticacao__Usuarios__5__Perfil": "Operador",
        "Autenticacao__Usuarios__5__SenhaHash": gerar_hash_pbkdf2("SenhaDup2!"),
    }
    with servidor_isolado("Development", extra_env=cfg_invalida, incluir_usuarios_padrao=False) as (base, _, _):
        cli = ClienteAutenticado(base)
        cli.obter_csrf()
        for u, s in [
            ("fraco", "SenhaFraca123!"),
            ("textopuro", "SenhaEmTextoPuro!"),
            ("semhash", ""),
            ("semhash", "x"),
            ("perfilruim", "SenhaValida123!"),
            ("duplicado", "SenhaDup1!"),
            ("duplicado", "SenhaDup2!"),
        ]:
            st, _, _ = cli.login(u, s)
            assert st == 401, f"Credencial inválida ({u}) deveria retornar 401, recebeu {st}"
    print("OK hash < 220k, texto puro, hash vazio, perfil inválido e usuário duplicado rejeitados (401)")


def testar_csrf_vinculado_a_sessao_e_cache():
    with servidor_isolado("Development", {
        "Autenticacao__MaxTentativasLogin": "20",
    }) as (base, port, _):
        # 1. Sem bypass em Development (401) + cabeçalhos anti-cache compartilhado em 401
        anon_a = ClienteAutenticado(base)
        st_s, hdr_s, raw_s = anon_a.request("GET", "/api/auth/sessao")
        assert st_s == 200 and json.loads(raw_s)["autenticado"] is False
        afirmar_sem_cache_compartilhado(hdr_s, exigir_no_store=True, contexto="GET /api/auth/sessao")

        for metodo, rota in [
            ("GET", "/api/simulacao/status"),
            ("GET", "/api/registrosparquet"),
            ("GET", "/api/registrosparquet/painel"),
            ("POST", "/api/simulacao/iniciar"),
            ("POST", "/api/simulacao/parar"),
            ("POST", "/api/simulacao/limpar"),
        ]:
            st, hdr, _ = anon_a.request(metodo, rota, enviar_csrf=False)
            assert st == 401, f"Esperado 401 em {metodo} {rota}, recebido {st}"
            afirmar_sem_cache_compartilhado(hdr, exigir_no_store=True, contexto=f"401 {metodo} {rota}")
        print("OK sem bypass em Development (401) com Cache-Control no-store e Vary: Cookie")

        # 2. Tentativa de bypass por comparação simples (cookie XSRF-TOKEN == header X-XSRF-TOKEN forjados)
        conn = HTTPConnection("127.0.0.1", port, timeout=5)
        try:
            payload = json.dumps({"usuario": USUARIO_OPERADOR, "senha": SENHA_OPERADOR}).encode("utf-8")
            conn.request("POST", "/api/auth/login", body=payload, headers={
                "Content-Type": "application/json",
                "Cookie": "XSRF-TOKEN=token-arbitrario-123",
                "X-XSRF-TOKEN": "token-arbitrario-123",
            })
            r_fake = conn.getresponse()
            r_fake.read()
            assert r_fake.status == 400, f"Bypass double-submit simples deveria falhar (400), recebeu {r_fake.status}"
        finally:
            conn.close()

        # 3. Token anônimo do Cliente A não serve para o Cliente B fazer login
        token_anon_a = anon_a.obter_csrf()
        anon_b = ClienteAutenticado(base)
        anon_b.obter_csrf()
        st_cross_anon, _, _ = anon_b.request(
            "POST", "/api/auth/login",
            body=json.dumps({"usuario": USUARIO_OPERADOR, "senha": SENHA_OPERADOR}).encode("utf-8"),
            headers={"Content-Type": "application/json", "X-XSRF-TOKEN": token_anon_a},
            enviar_csrf=False,
        )
        assert st_cross_anon == 400, f"Token anônimo de outra sessão deveria retornar 400, recebeu {st_cross_anon}"

        # 4. Login válido como Operador A -> token pré-login (anônimo) NÃO vale após login!
        st_login, hdr_login, raw_login = anon_a.login(USUARIO_OPERADOR, SENHA_OPERADOR)
        assert st_login == 200 and json.loads(raw_login)["perfil"] == "Operador"
        afirmar_sem_cache_compartilhado(hdr_login, exigir_no_store=True, contexto="POST /api/auth/login")
        token_op_a = anon_a.token_xsrf()
        assert token_op_a and token_op_a != token_anon_a

        assert anon_a.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": token_anon_a}, enviar_csrf=False)[0] == 400
        assert anon_a.request("POST", "/api/auth/logout", headers={"X-XSRF-TOKEN": token_anon_a}, enviar_csrf=False)[0] == 400
        assert anon_a.request("POST", "/api/simulacao/parar", enviar_csrf=False)[0] == 400
        assert anon_a.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": "token-falso"}, enviar_csrf=False)[0] == 400

        # 5. Segunda sessão autenticada do MESMO usuário (Operador B): token do Operador A rejeitado em B!
        op_b = ClienteAutenticado(base)
        op_b.login_operador()
        token_op_b = op_b.token_xsrf()
        assert token_op_b and token_op_b != token_op_a
        st_cross_op, _, _ = op_b.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": token_op_a}, enviar_csrf=False)
        assert st_cross_op == 400, f"Token de outra sessão do mesmo usuário deveria retornar 400, recebeu {st_cross_op}"
        assert op_b.request("POST", "/api/simulacao/parar")[0] == 200
        print("OK CSRF rejeita double-submit forjado, token pré-login e token de outra sessão (mesmo usuário)")

        # 6. Alternância de usuário (Visitante -> Operador): token do Visitante rejeitado após troca
        troca = ClienteAutenticado(base)
        assert troca.login_visitante()["perfil"] == "Visitante"
        token_vis = troca.token_xsrf()
        assert troca.request("POST", "/api/simulacao/parar")[0] == 403  # Visitante bloqueado antes do CSRF
        st_sw, _, raw_sw = troca.login(USUARIO_OPERADOR, SENHA_OPERADOR)
        assert st_sw == 200 and json.loads(raw_sw)["perfil"] == "Operador"
        token_pos_troca = troca.token_xsrf()
        assert token_pos_troca and token_pos_troca != token_vis
        # Token antigo do Visitante rejeitado (400) após alternar para Operador
        assert troca.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": token_vis}, enviar_csrf=False)[0] == 400
        assert troca.request("POST", "/api/auth/logout", headers={"X-XSRF-TOKEN": token_vis}, enviar_csrf=False)[0] == 400
        # Novo token emitido na alternância funciona (200)
        assert troca.request("POST", "/api/simulacao/parar")[0] == 200
        print("OK alternância Visitante -> Operador rotaciona token e invalida token do Visitante")

        # 7. Logout + novo login do mesmo usuário: token da sessão 1 rejeitado pós-logout e na sessão 2 (sid único!)
        st_lo_bad, _, _ = anon_a.logout(enviar_csrf=False)
        assert st_lo_bad == 400
        st_lo_ok, hdr_lo, _ = anon_a.logout(enviar_csrf=True)
        assert st_lo_ok == 200
        afirmar_sem_cache_compartilhado(hdr_lo, exigir_no_store=True, contexto="POST /api/auth/logout")
        assert anon_a.request("GET", "/api/simulacao/status")[0] == 401
        token_pos_logout = anon_a.token_xsrf()
        assert token_pos_logout and token_pos_logout != token_op_a

        # Token da sessão 1 rejeitado ao tentar novo login após logout
        st_old_login, _, _ = anon_a.request(
            "POST", "/api/auth/login",
            body=json.dumps({"usuario": USUARIO_OPERADOR, "senha": SENHA_OPERADOR}).encode("utf-8"),
            headers={"Content-Type": "application/json", "X-XSRF-TOKEN": token_op_a},
            enviar_csrf=False,
        )
        assert st_old_login == 400, f"Token pré-logout deveria falhar no novo login, recebeu {st_old_login}"

        # Novo login do MESMO Operador no MESMO cliente (sessão 2 com novo sid)
        assert anon_a.login_operador()["perfil"] == "Operador"
        token_op_a2 = anon_a.token_xsrf()
        assert token_op_a2 not in (token_op_a, token_pos_logout)
        assert anon_a.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": token_op_a}, enviar_csrf=False)[0] == 400
        assert anon_a.request("POST", "/api/simulacao/parar", headers={"X-XSRF-TOKEN": token_pos_logout}, enviar_csrf=False)[0] == 400
        assert anon_a.request("POST", "/api/simulacao/parar")[0] == 200
        print("OK logout + relogin do mesmo usuário invalida token da sessão anterior (sid vinculado)")

        # 8. Proteção contra cache compartilhado nas respostas autenticadas de simulação e telemetria
        st_st, hdr_st, _ = anon_a.request("GET", "/api/simulacao/status")
        assert st_st == 200
        afirmar_sem_cache_compartilhado(hdr_st, exigir_no_store=True, contexto="GET /api/simulacao/status")

        st_pm, hdr_pm, _ = anon_a.request("POST", "/api/simulacao/parar")
        assert st_pm == 200
        afirmar_sem_cache_compartilhado(hdr_pm, exigir_no_store=True, contexto="POST /api/simulacao/parar")

        st_pnl, hdr_pnl, _ = anon_a.request("GET", "/api/registrosparquet/painel", headers={"Accept-Encoding": "gzip"})
        assert st_pnl == 200
        afirmar_sem_cache_compartilhado(hdr_pnl, exigir_no_store=False, contexto="GET /api/registrosparquet/painel")
        vary_pnl = [x.strip().lower() for x in cabecalho(hdr_pnl, "Vary").split(",")]
        assert "accept-encoding" in vary_pnl and "cookie" in vary_pnl, hdr_pnl
        etag = cabecalho(hdr_pnl, "ETag")
        assert etag

        st_304, hdr_304, _ = anon_a.request("GET", "/api/registrosparquet/painel", headers={"If-None-Match": etag})
        assert st_304 == 304
        afirmar_sem_cache_compartilhado(hdr_304, exigir_no_store=False, contexto="304 /api/registrosparquet/painel")

        # Limpeza + 404 com no-store e Vary: Cookie
        assert anon_a.request("POST", "/api/simulacao/limpar")[0] == 200
        st_404, hdr_404, _ = anon_a.request("GET", "/api/registrosparquet/painel")
        assert st_404 == 404
        afirmar_sem_cache_compartilhado(hdr_404, exigir_no_store=True, contexto="404 /api/registrosparquet/painel")
        print("OK proteção contra cache compartilhado (private/no-store + Vary: Cookie) em todas as rotas /api/*")

        # 9. AllowedHosts bloqueia Host não autorizado
        conn2 = HTTPConnection("127.0.0.1", port, timeout=5)
        try:
            conn2.request("GET", "/api/auth/sessao", headers={"Host": "invasor.example.com"})
            resp = conn2.getresponse()
            resp.read()
            assert resp.status == 400, f"Host não autorizado deveria retornar 400, recebeu {resp.status}"
        finally:
            conn2.close()
        print("OK AllowedHosts bloqueia Host não autorizado (400)")


def testar_limitador_expiracao_e_flood():
    with servidor_isolado("Development", {
        "Autenticacao__MaxTentativasLogin": "3",
        "Autenticacao__JanelaBloqueioSegundos": "2",
        "Autenticacao__MaxEntradasLimitadorLogin": "32",
    }) as (base, _, _):
        cli = ClienteAutenticado(base)
        cli.obter_csrf()

        # 1. Bloqueio por usuário após 3 falhas -> 429 + Retry-After
        for i in range(3):
            assert cli.login(USUARIO_VISITANTE, f"errada-{i}")[0] == 401
        st_429, hdr_429, _ = cli.login(USUARIO_VISITANTE, SENHA_VISITANTE)
        assert st_429 == 429, st_429
        assert any(k.lower() == "retry-after" for k in hdr_429), hdr_429
        afirmar_sem_cache_compartilhado(hdr_429, exigir_no_store=True, contexto="429 /api/auth/login")

        # 2. Expiração real da janela de bloqueio (2 s) libera login válido
        time.sleep(2.3)
        st_ok, _, raw_ok = cli.login(USUARIO_VISITANTE, SENHA_VISITANTE)
        assert st_ok == 200 and json.loads(raw_ok)["perfil"] == "Visitante", (st_ok, raw_ok)
        cli.logout()

        # 3. Flood de 45 usuários aleatórios acima de MaxEntradasLimitadorLogin=32:
        #    limite por IP (3 * 3 = 9) dispara 429 e permanece ativo mesmo após acionar a eviction de memória.
        cli_flood = ClienteAutenticado(base)
        cli_flood.obter_csrf()
        bloqueios = 0
        for i in range(45):
            st_f, _, _ = cli_flood.login(f"usuario_flood_{i}_{'x' * 90}", "senha-errada")
            if st_f == 429:
                bloqueios += 1
            else:
                assert st_f == 401, st_f
        assert bloqueios >= 30, f"Esperado bloqueio persistente por IP sob flood, mas só bloqueou {bloqueios}/45"

        # Após expiração da janela de bloqueio do IP (2 s), acesso legítimo volta normalmente
        time.sleep(2.3)
        st_rec, _, _ = cli_flood.login(USUARIO_OPERADOR, SENHA_OPERADOR)
        assert st_rec == 200, f"Após expirar janela de flood, login deveria voltar a 200, recebeu {st_rec}"
        print("OK limitador de login: 429 + Retry-After, expiração real e proteção de memória/IP sob flood")


def testar_visitante_e_expiracao_sessao():
    with servidor_isolado("Development", {
        "Autenticacao__ExpiracaoSessaoSegundos": "2",
    }) as (base, _, _):
        vis = ClienteAutenticado(base)
        assert vis.login_visitante()["perfil"] == "Visitante"

        assert vis.request("GET", "/api/simulacao/status")[0] == 200
        assert vis.request("GET", "/api/registrosparquet")[0] == 200
        assert vis.request("GET", "/api/registrosparquet/painel")[0] == 200

        for rota in ("/api/simulacao/iniciar", "/api/simulacao/parar", "/api/simulacao/limpar"):
            st, hdr, _ = vis.request("POST", rota)
            assert st == 403, f"Visitante em POST {rota}: esperado 403, recebeu {st}"
            afirmar_sem_cache_compartilhado(hdr, exigir_no_store=True, contexto=f"403 {rota}")

        time.sleep(2.4)
        st_exp, hdr_exp, _ = vis.request("GET", "/api/simulacao/status")
        assert st_exp == 401, f"Sessão expirada deveria retornar 401, recebeu {st_exp}"
        afirmar_sem_cache_compartilhado(hdr_exp, exigir_no_store=True, contexto="401 expirada")
        print("OK Visitante (200 leitura / 403 operação) e expiração real da sessão (401)")


def testar_production_cookies_seguros():
    with servidor_isolado("Production") as (_, port, _):
        conn = HTTPConnection("127.0.0.1", port, timeout=5)
        try:
            conn.request("GET", "/api/simulacao/status", headers={"X-Forwarded-Proto": "https"})
            r0 = conn.getresponse()
            r0.read()
            assert r0.status == 401, r0.status

            conn.request("GET", "/api/auth/csrf", headers={"X-Forwarded-Proto": "https"})
            r1 = conn.getresponse()
            body1 = r1.read()
            assert r1.status == 200, r1.status
            token = json.loads(body1)["token"]
            set_cookies_1 = r1.headers.get_all("Set-Cookie") or []
            assert any("DadosEngenharia.Antiforgery=" in c and "httponly" in c.lower() and "secure" in c.lower() and "samesite=strict" in c.lower() for c in set_cookies_1), set_cookies_1
            assert any("XSRF-TOKEN=" in c and "secure" in c.lower() and "samesite=strict" in c.lower() for c in set_cookies_1), set_cookies_1
            cookie_hdr = "; ".join(c.split(";", 1)[0] for c in set_cookies_1)

            payload = json.dumps({"usuario": USUARIO_OPERADOR, "senha": SENHA_OPERADOR}).encode("utf-8")
            conn.request("POST", "/api/auth/login", body=payload, headers={
                "Content-Type": "application/json",
                "X-Forwarded-Proto": "https",
                "Cookie": cookie_hdr,
                "X-XSRF-TOKEN": token,
            })
            r2 = conn.getresponse()
            r2.read()
            assert r2.status == 200, r2.status
            set_cookies_2 = r2.headers.get_all("Set-Cookie") or []
            sessao_cookie = [c for c in set_cookies_2 if "DadosEngenharia.Sessao=" in c]
            assert sessao_cookie, set_cookies_2
            low = sessao_cookie[0].lower()
            assert "httponly" in low and "secure" in low and "samesite=strict" in low, sessao_cookie[0]
        finally:
            conn.close()
        print("OK Production emite cookies Secure + HttpOnly + SameSite=Strict via proxy confiável")


if __name__ == "__main__":
    testar_cli_gerar_hash_owasp()
    testar_credenciais_ausentes_e_invalidas()
    testar_csrf_vinculado_a_sessao_e_cache()
    testar_limitador_expiracao_e_flood()
    testar_visitante_e_expiracao_sessao()
    testar_production_cookies_seguros()
