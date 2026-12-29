"""Auxiliar isolado de autenticação PBKDF2 + Cookie + CSRF para as suítes de testes Python.

Gera credenciais exclusivamente em memória para cada execução de teste, sem armazenar
senhas reais no repositório e sem criar mecanismos de bypass na API.
"""
import base64
import hashlib
from http.cookiejar import CookieJar
import json
import os
import secrets
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener

USUARIO_VISITANTE = "visitante_teste"
SENHA_VISITANTE = "Visitante#Teste2026!"
USUARIO_OPERADOR = "operador_teste"
SENHA_OPERADOR = "Operador#Teste2026!"


ITERACOES_OWASP_MINIMAS = 220_000


def gerar_hash_pbkdf2(senha: str, iteracoes: int = ITERACOES_OWASP_MINIMAS) -> str:
    salt = secrets.token_bytes(16)
    chave = hashlib.pbkdf2_hmac("sha512", senha.encode("utf-8"), salt, iteracoes, dklen=32)
    return (
        f"pbkdf2-sha512${iteracoes}$"
        f"{base64.b64encode(salt).decode('ascii')}$"
        f"{base64.b64encode(chave).decode('ascii')}"
    )


def env_usuarios_teste(extra: dict | None = None) -> dict:
    dados = {
        "Autenticacao__Usuarios__0__Usuario": USUARIO_VISITANTE,
        "Autenticacao__Usuarios__0__NomeExibicao": "Visitante de Teste",
        "Autenticacao__Usuarios__0__Perfil": "Visitante",
        "Autenticacao__Usuarios__0__SenhaHash": gerar_hash_pbkdf2(SENHA_VISITANTE),
        "Autenticacao__Usuarios__1__Usuario": USUARIO_OPERADOR,
        "Autenticacao__Usuarios__1__NomeExibicao": "Operador de Teste",
        "Autenticacao__Usuarios__1__Perfil": "Operador",
        "Autenticacao__Usuarios__1__SenhaHash": gerar_hash_pbkdf2(SENHA_OPERADOR),
    }
    if extra:
        dados.update(extra)
    return dados


class ClienteAutenticado:
    """Cliente HTTP com cookies e cabeçalho X-XSRF-TOKEN para testes reais contra a API."""

    def __init__(self, base_url: str):
        self.base_url = base_url.rstrip("/")
        self.cookies = CookieJar()
        self.opener = build_opener(HTTPCookieProcessor(self.cookies))
        self._csrf_token: str | None = None

    def token_xsrf(self) -> str | None:
        return self._csrf_token

    def _atualizar_token_json(self, path: str, raw: bytes):
        if not path.startswith("/api/auth/"):
            return
        try:
            dados = json.loads(raw)
        except Exception:
            return
        if isinstance(dados, dict):
            tok = dados.get("csrfToken") or dados.get("token")
            if isinstance(tok, str) and tok:
                self._csrf_token = tok

    def cabecalhos_autenticados(self, incluir_csrf: bool = False) -> dict:
        hdrs = {}
        pares = [f"{c.name}={c.value}" for c in self.cookies]
        if pares:
            hdrs["Cookie"] = "; ".join(pares)
        if incluir_csrf:
            token = self.token_xsrf()
            if token:
                hdrs["X-XSRF-TOKEN"] = token
        return hdrs

    def request(self, method: str, path: str, body: bytes | None = None,
                headers: dict | None = None, enviar_csrf: bool = True, timeout: float = 15):
        hdrs = dict(headers or {})
        if method.upper() in ("POST", "PUT", "PATCH", "DELETE"):
            if body is None:
                body = b""
            if enviar_csrf and "X-XSRF-TOKEN" not in hdrs:
                token = self.token_xsrf()
                if token:
                    hdrs["X-XSRF-TOKEN"] = token
        req = Request(self.base_url + path, data=body, headers=hdrs, method=method.upper())
        try:
            with self.opener.open(req, timeout=timeout) as resp:
                raw = resp.read()
                self._atualizar_token_json(path, raw)
                return resp.status, dict(resp.headers.items()), raw
        except HTTPError as exc:
            return exc.code, dict(exc.headers.items()), exc.read()

    def obter_csrf(self):
        st, hdrs, raw = self.request("GET", "/api/auth/csrf")
        assert st == 200, (st, raw)
        return json.loads(raw)["token"]

    def login(self, usuario: str, senha: str, enviar_csrf: bool = True):
        if enviar_csrf and not self.token_xsrf():
            self.obter_csrf()
        payload = json.dumps({"usuario": usuario, "senha": senha}).encode("utf-8")
        return self.request(
            "POST",
            "/api/auth/login",
            body=payload,
            headers={"Content-Type": "application/json"},
            enviar_csrf=enviar_csrf,
        )

    def login_operador(self):
        st, _, raw = self.login(USUARIO_OPERADOR, SENHA_OPERADOR)
        assert st == 200, (st, raw)
        return json.loads(raw)

    def login_visitante(self):
        st, _, raw = self.login(USUARIO_VISITANTE, SENHA_VISITANTE)
        assert st == 200, (st, raw)
        return json.loads(raw)

    def logout(self, enviar_csrf: bool = True):
        return self.request("POST", "/api/auth/logout", enviar_csrf=enviar_csrf)
