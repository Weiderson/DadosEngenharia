"""Teste isolado de ETL bloqueado. No Docker use uma API de teste com volume /dados vazio."""
from pathlib import Path
import os, shutil, socket, subprocess, sys, tempfile, time, json
from concurrent.futures import ThreadPoolExecutor
from urllib.request import Request, urlopen
from urllib.error import HTTPError

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import ClienteAutenticado, env_usuarios_teste

root = Path(__file__).resolve().parents[1]
docker = sys.argv[1:] == ["--docker"]
with tempfile.TemporaryDirectory() as tmp:
    work = Path(tmp)
    dados = Path("/dados") if docker else work / "dados"
    dados.mkdir(exist_ok=True)
    # O monitor da API Linux pode ter criado a trava antes do primeiro comando.
    if any(f.name != ".simulacao.lock" for f in dados.iterdir()):
        raise RuntimeError("Use um volume exclusivo sem dados de uma sessão anterior.")
    for pattern in ("*.py", "sensores.json"):
        for src in (root / "Scripts_ETL").glob(pattern):
            shutil.copy(src, work)
    etl = work / "processar_dados_campo.py"
    source = etl.read_text(encoding="utf8")
    point = "                processar_ciclo()"
    assert source.count(point) == 1
    etl.write_text(source.replace(point, """                if hb.flag.exists() and not (hb.dados / 'pausa').exists():
                    (hb.dados / 'pausa').touch()
                    time.sleep(20)
                    (hb.dados / 'liberando').touch()
""" + point), encoding="utf8")
    env = {k: v for k, v in os.environ.items()
           if not k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES"))}
    env.update(DADOS_PASTA_BASE=str(dados), Dados__PastaBase=str(dados),
               DOTNET_ENVIRONMENT="Development", ASPNETCORE_ENVIRONMENT="Development")
    env.update(env_usuarios_teste())
    port = 8080
    processes = []
    auth_headers = {}

    def launch(*args, stop=None):
        proc = subprocess.Popen(args, cwd=work, env=dict(env, DADOS_CONTROLE_PARAR=str(stop) if stop else ''),
                                stdout=subprocess.DEVNULL)
        processes.append(proc)
        return proc

    def api(action):
        path = "RegistrosParquet" if action == "ler" else "Simulacao/" + action
        start = time.monotonic()
        req = Request(
            f"http://127.0.0.1:{port}/api/" + path,
            data=None if action in ("status", "ler") else b"",
            headers=auth_headers,
        )
        try:
            with urlopen(req, timeout=3) as r:
                result = json.load(r)
                return result, round(time.monotonic()-start, 3)
        except HTTPError as exc:
            return str(exc.code), round(time.monotonic()-start, 3)
        except OSError as exc:
            return type(exc).__name__, round(time.monotonic()-start, 3)

    def wait(check):
        for _ in range(100):
            if check():
                return
            time.sleep(.1)
        raise TimeoutError()

    def age(name):
        f = dados / (name + ".online")
        return round(time.time()-f.stat().st_mtime, 2) if f.exists() else None

    flag = dados / "simulacao.ativa"
    arquivo_restante = dados / "simulacao.restante"

    def iniciar_servico(script):
        sinal = work / (script + ".parar")
        sinal.unlink(missing_ok=True)
        return launch(sys.executable, script, stop=sinal)

    def parar_servico(proc, script):
        (work / (script + ".parar")).touch()
        assert proc.wait(timeout=10) == 0

    def estado(nome):
        res = api("status")[0]
        assert res["estado"] == nome, res
        return res["segundosRestantes"]

    def limpar():
        for _ in range(20):
            resposta = api("limpar")[0]
            if resposta != "409":
                assert isinstance(resposta, dict), resposta
                return
            time.sleep(.1)
        raise TimeoutError("ETL ocupado")

    try:
        if not docker:
            with socket.socket() as sock:
                sock.bind(("127.0.0.1", 0))
                port = sock.getsockname()[1]
            launch("dotnet", str(root / "DadosEngenharia.Server/bin/Release/net10.0/DadosEngenharia.Server.dll"),
                   "--urls", f"http://127.0.0.1:{port}", "--Logging:LogLevel:Default", "Critical")
        def porta_pronta():
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=0.2):
                    return True
            except OSError:
                return False
        wait(porta_pronta)
        cliente = ClienteAutenticado(f"http://127.0.0.1:{port}")
        cliente.login_operador()
        auth_headers.update(cliente.cabecalhos_autenticados(incluir_csrf=True))
        coletor = "coletor_dados.py"
        co = iniciar_servico(coletor)
        et = iniciar_servico(etl.name)
        wait(lambda: age("coletor") is not None and age("processador") is not None)
        assert estado("parada") == 0
        assert api("iniciar")[0]["ativa"]
        wait(lambda: (dados / "pausa").exists())
        t = time.monotonic()
        samples = []
        with ThreadPoolExecutor(5) as pool:
            for sec in (2, 7, 12, 16):
                time.sleep(max(0, t + sec - time.monotonic()))
                a, b = age("coletor"), age("processador")
                actions = ["status"] if sec != 16 else ["status","ler","limpar","iniciar"]
                results = dict(zip(actions, pool.map(api, actions)))
                print(sec, a, b, results["status"][0]["estado"], flush=True)
                samples.append((a,b,results))
        assert estado("pausadaPorFalha") == samples[-2][2]["status"][0]["segundosRestantes"]
        assert results["limpar"][0] == "409" and results["iniciar"][0] == "400"
        assert results["ler"][0] == "404"
        assert all(v[1] < 3 for v in results.values())
        assert all(a is not None and a < 3 and r["status"][0]["coletorOnline"] for a,b,r in samples)
        assert all(b > 10 and not r["status"][0]["processadorOnline"] for a,b,r in samples[-2:])
        wait(lambda: (dados / "liberando").exists())
        print("pausa", (dados/"liberando").stat().st_mtime-(dados/"pausa").stat().st_mtime)
        # Nenhum GET durante a recuperação. Só o monitor pode recriar a flag.
        wait(flag.exists)
        assert co.poll() is None and et.poll() is None
        assert abs(estado("emExecucao") - results["status"][0]["segundosRestantes"]) <= 1
        wait(lambda: (dados/"dados_campo.parquet").exists())
        print("OK ETL, 409 e retomada sem navegador")

        parar_servico(co, coletor)
        wait(lambda: arquivo_restante.exists() and not flag.exists())
        congelado = estado("pausadaPorFalha")
        assert 0 < congelado < 300
        ticks = int(arquivo_restante.read_text())
        assert (congelado - 1) * 10_000_000 < ticks <= congelado * 10_000_000
        parar_servico(et, etl.name)
        # Com ambos parados, comparar a mesma versão publicada no disco e na API.
        import math
        import polars as pl
        parquet = pl.read_parquet(dados / "dados_campo.parquet")
        registros = api("ler")[0]
        assert len(registros) == parquet.height > 0
        assert parquet["ValorReferencia"].null_count() == 0
        assert parquet["DesvioReferencia"].null_count() == 0
        campos = {
            "id", "dataHora", "equipamento", "sensor", "grandeza",
            "unidade", "valor", "valorReferencia", "desvioReferencia",
        }
        assert all(set(r) == campos for r in registros)
        esperados = {
            row[0]: row[1:]
            for row in parquet.select("Id", "Valor", "ValorReferencia", "DesvioReferencia").iter_rows()
        }
        for r in registros:
            val, ref, desvio = esperados[r["id"]]
            assert r["valor"] == val
            assert r["valorReferencia"] == ref
            assert math.isclose(r["desvioReferencia"], desvio, rel_tol=1e-12, abs_tol=1e-12)
        print("OK contrato da API (9 campos), referência, desvio e valores originais")
        time.sleep(2)
        assert estado("pausadaPorFalha") == congelado
        et = iniciar_servico(etl.name)
        wait(lambda: age("processador") is not None)
        time.sleep(1)
        assert not flag.exists() and estado("pausadaPorFalha") == congelado
        assert int(arquivo_restante.read_text()) == ticks
        co = iniciar_servico(coletor)
        wait(flag.exists)
        assert abs(estado("emExecucao") - congelado) <= 1
        print("OK coletor, falha dupla, retorno parcial e tempo restante", congelado)

        parar_servico(et, etl.name)
        wait(arquivo_restante.exists)
        assert api("parar")[0]["estado"] == "parada"
        et = iniciar_servico(etl.name)
        wait(lambda: age("processador") is not None)
        time.sleep(1)
        assert not flag.exists() and estado("parada") == 0
        assert api("iniciar")[0]["ativa"]
        parar_servico(co, coletor)
        wait(arquivo_restante.exists)
        limpar()
        co = iniciar_servico(coletor)
        wait(lambda: age("coletor") is not None)
        time.sleep(2.5)
        assert not flag.exists() and estado("parada") == 0
        assert api("ler")[0] == "404" and not list(dados.rglob("*.txt"))
        print("OK parada manual e limpeza cancelam retomada")

        assert api("iniciar")[0]["ativa"]
        antigo = time.time() - 301
        os.utime(flag, (antigo, antigo))
        wait(lambda: arquivo_restante.exists() and not flag.exists())
        assert estado("concluida") == 0
        assert arquivo_restante.read_text() == "0"
        parar_servico(et, etl.name)
        et = iniciar_servico(etl.name)
        wait(lambda: age("processador") is not None)
        time.sleep(1)
        assert not flag.exists() and estado("concluida") == 0
        assert api("iniciar")[0]["segundosRestantes"] == 300
        print("PASS conclusao sem retomada e novo inicio explicito")
    finally:
        for proc in reversed(processes):
            if proc.poll() is None:
                proc.terminate()
            proc.wait()
