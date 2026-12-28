"""Após dotnet build DadosEngenharia.Server -p:ApiOnly=true. Requer certificado HTTPS de desenvolvimento."""
from contextlib import contextmanager
from http.client import HTTPConnection
from pathlib import Path
import os
import socket
import subprocess
import tempfile
import time

DLL = Path(__file__).resolve().parents[1] / "DadosEngenharia.Server/bin/Debug/net10.0/DadosEngenharia.Server.dll"
STATUS = "/api/simulacao/status"
SESSAO = "/api/auth/sessao"
AVISO = "Failed to determine the https port for redirect"


def porta():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


@contextmanager
def servidor(ambiente, destino=None, tls=False):
    with tempfile.TemporaryDirectory() as pasta:
        http = porta()
        urls = f"http://127.0.0.1:{http}"
        if tls:
            urls += f";https://localhost:{destino}"
        env = {k: v for k, v in os.environ.items()
               if not k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES"))}
        env.update(ASPNETCORE_ENVIRONMENT=ambiente, DOTNET_ENVIRONMENT=ambiente, Dados__PastaBase=pasta)
        if destino and not tls:
            env["ASPNETCORE_HTTPS_PORT"] = str(destino)
        with tempfile.TemporaryFile() as log:
            proc = subprocess.Popen(["dotnet", str(DLL), "--urls", urls], env=env, cwd=pasta,
                                    stdout=log, stderr=subprocess.STDOUT)
            try:
                for _ in range(150):
                    if proc.poll() is not None:
                        raise RuntimeError("Falha ao iniciar a API. Verifique o certificado de desenvolvimento.")
                    try:
                        with socket.create_connection(("127.0.0.1", http), timeout=.3):
                            pass
                        if tls:
                            with socket.create_connection(("localhost", destino), timeout=.3):
                                pass
                        break
                    except OSError:
                        time.sleep(.1)
                yield http
            finally:
                if proc.poll() is None:
                    proc.terminate()
                proc.wait(timeout=10)
                log.seek(0)
                assert AVISO.encode() not in log.read(), AVISO


def consultar(port, caminho=STATUS, headers=None):
    conn = HTTPConnection("127.0.0.1", port, timeout=5)
    try:
        conn.request("GET", caminho, headers=headers or {})
        resposta = conn.getresponse()
        resposta.read()
        return resposta.status, resposta.getheader("Location")
    finally:
        conn.close()


if __name__ == "__main__":
    with servidor("Development") as http:
        assert consultar(http, SESSAO)[0] == consultar(http, "/scalar/v1")[0] == 200
        assert consultar(http, STATUS)[0] == 401
    print("OK HTTP local, Scalar e 401 sem autenticação sem aviso")
    for tls in (False, True):
        https = porta()
        with servidor("Development", https, tls) as http:
            recebido = consultar(http, SESSAO)
            esperado = (307, f"https://127.0.0.1:{https}{SESSAO}")
            assert recebido == esperado, f"Redirecionamento HTTPS (tls={tls}): esperado {esperado}, recebido {recebido}"
            fwd_sessao = consultar(http, SESSAO, headers={"X-Forwarded-Proto": "https"})
            assert fwd_sessao[0] == 200, f"X-Forwarded-Proto sessao (tls={tls}): recebido {fwd_sessao}"
            fwd_status = consultar(http, STATUS, headers={"X-Forwarded-Proto": "https"})
            assert fwd_status[0] == 401, f"X-Forwarded-Proto status (tls={tls}): recebido {fwd_status}"
        print("OK redirecionamento 307 e protocolo encaminhado", "Kestrel TLS" if tls else "porta explícita")
    with servidor("Production") as http:
        assert consultar(http, SESSAO, headers={"X-Forwarded-Proto": "https"})[0] == 200
        assert consultar(http, STATUS, headers={"X-Forwarded-Proto": "https"})[0] == 401
    print("OK Production via proxy com autenticação exigida")
