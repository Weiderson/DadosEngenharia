"""Integração local após dotnet build DadosEngenharia.Server -p:ApiOnly=true."""
import concurrent.futures as futures
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

import polars as pl

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import ClienteAutenticado, env_usuarios_teste

root = Path(__file__).resolve().parents[1]
dll = root / "DadosEngenharia.Server/bin/Debug/net10.0/DadosEngenharia.Server.dll"


def testar(pasta):
    scripts = pasta / "scripts"
    scripts.mkdir()
    for padrao in ("*.py", "sensores.json", "controlar.ps1"):
        for origem in (root / "Scripts_ETL").glob(padrao):
            shutil.copy(origem, scripts)
    dados = pasta / "dados"
    dados.mkdir()
    os.environ.update(DADOS_PASTA_BASE=str(dados), Dados__PastaBase=str(dados),
                      ASPNETCORE_ENVIRONMENT="Development", DOTNET_ENVIRONMENT="Development")
    os.environ.update(env_usuarios_teste())
    for k in list(os.environ):
        if k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES")):
            os.environ.pop(k, None)
    sys.path.insert(0, str(scripts))
    import heartbeat as hb
    assert hb.dados == dados.resolve()
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        url = "http://127.0.0.1:" + str(sock.getsockname()[1])

    auth_headers = {}

    def api(acao, esperado=200):
        rota = "RegistrosParquet" if acao == "ler" else "Simulacao/" + acao
        corpo = None if acao in ("ler", "status") else b""
        req = Request(url + "/api/" + rota, data=corpo, headers=auth_headers)
        try:
            with urlopen(req, timeout=15) as resp:
                assert resp.status == esperado, (acao, resp.status, esperado)
                return json.load(resp)
        except HTTPError as erro:
            if erro.code != esperado:
                raise

    def controlar(nome, acao):
        shell = "powershell.exe" if os.name == "nt" else "pwsh"
        subprocess.run([shell, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                        str(scripts / "controlar.ps1"), nome, acao], check=True, timeout=25)

    def aguardar(condicao):
        for _ in range(150):
            if condicao():
                return
            time.sleep(.1)
        raise TimeoutError(condicao)

    servidor = subprocess.Popen(["dotnet", str(dll), "--urls", url,
                                 "--Logging:LogLevel:Default", "Warning"], cwd=pasta)
    gerente = None
    try:
        aguardar(lambda: socket.create_connection(("127.0.0.1", int(url.rsplit(":", 1)[1])), timeout=0.2).close() is None
                 if _porta_aberta(int(url.rsplit(":", 1)[1])) else False)
        cliente = ClienteAutenticado(url)
        cliente.login_operador()
        auth_headers.update(cliente.cabecalhos_autenticados(incluir_csrf=True))
        gerente = subprocess.Popen([sys.executable, "-u", "rodar_teste_local.py"], cwd=scripts)
        aguardar(lambda: hb.online(hb.coletor) and hb.online(hb.processador))
        assert api("status")["servicoOnline"]
        with futures.ThreadPoolExecutor(6) as pool:
            with hb.trava():
                inicio = pool.submit(api, "iniciar")
                time.sleep(.4)
                assert not inicio.done() and not hb.flag.exists()
            assert 299 <= inicio.result()["segundosRestantes"] <= 300
            marca = hb.flag.stat().st_mtime_ns
            assert all(r["ativa"] for r in pool.map(api, ["iniciar"] * 8))
            assert marca == hb.flag.stat().st_mtime_ns
            api("limpar", 400)
            parquet = dados / "dados_campo.parquet"
            aguardar(parquet.exists)
            assert len(api("ler")) >= 3
            list(pool.map(api, ["ler", "parar", "status"] * 5))
            api("limpar")
            time.sleep(2.4)
            api("ler", 404)
            assert not list(dados.rglob("*.txt"))
            print("OK trava, início idempotente, leitura, parada e limpeza")
        entrada = dados / "entrada" / "antigo.txt"
        with hb.trava():
            entrada.write_text("DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor\n"
                               "2000-01-01 00:00:00;A;S;G;U;3.5\n")
        aguardar(parquet.exists)
        assert pl.read_parquet(parquet).is_empty()
        api("iniciar")
        with hb.trava():
            antigo = time.time() - 301
            os.utime(hb.flag, (antigo, antigo))
        assert not api("status")["ativa"]
        print("OK retenção e expiração")
        for nome, chave in [("etl", "processadorOnline"), ("coletor", "coletorOnline")]:
            api("iniciar")
            controlar(nome, "parar")
            status = api("status")
            assert not status[chave] and not status["ativa"]
            assert status["processadorOnline"] != status["coletorOnline"]
            api("iniciar", 400)
            controlar(nome, "iniciar")
            assert api("status")["servicoOnline"]
        print("OK heartbeats e controle independente")
    finally:
        servidor.terminate()
        servidor.wait()
        if gerente:
            for nome in ("etl", "coletor"):
                (scripts / ".controle").mkdir(exist_ok=True)
                (scripts / ".controle" / (nome + ".parar")).touch()
            try:
                aguardar(lambda: len(list((scripts / ".controle").glob("*.parado"))) == 2)
            finally:
                gerente.terminate()
                gerente.wait()


def _porta_aberta(port):
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=0.2):
            return True
    except OSError:
        return False


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        testar(Path(tmp))
