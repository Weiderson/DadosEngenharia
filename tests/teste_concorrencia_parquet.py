"""Teste permanente de concorrência Parquet (API .NET × ETL), ETag 304, legado e quarentena.

Execução a partir da raiz após compilar a API:
    dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Release
    python tests/teste_concorrencia_parquet.py
"""
from datetime import datetime, timedelta
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

import polars as pl

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import ClienteAutenticado, env_usuarios_teste
from _comparacao import assert_medicao_proxima, validar_limites_comparacao_float

ROOT = Path(__file__).resolve().parents[1]
SCRIPTS = ROOT / "Scripts_ETL"


def localizar_dll():
    candidatos = (
        ROOT / "DadosEngenharia.Server/bin/Release/net10.0/DadosEngenharia.Server.dll",
        ROOT / "DadosEngenharia.Server/bin/Debug/net10.0/DadosEngenharia.Server.dll",
    )
    for caminho in candidatos:
        if caminho.is_file():
            return caminho
    raise FileNotFoundError(
        "DadosEngenharia.Server.dll não encontrada. Execute "
        "'dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Release' antes do teste."
    )


def porta_livre():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def aguardar_porta(port):
    for _ in range(150):
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=0.2):
                return
        except OSError:
            time.sleep(0.1)
    raise TimeoutError(f"API não respondeu na porta {port}")


def testar(tmp):
    validar_limites_comparacao_float()
    dll = localizar_dll()
    work = tmp / "scripts"
    work.mkdir()
    for nome in ("processar_dados_campo.py", "heartbeat.py", "sensores.json"):
        shutil.copyfile(SCRIPTS / nome, work / nome)

    dados = tmp / "dados"
    dados.mkdir()
    os.environ["DADOS_PASTA_BASE"] = str(dados)
    sys.path.insert(0, str(work))
    import processar_dados_campo as etl

    assert etl.pasta_dados == dados.resolve()
    pq = dados / "dados_campo.parquet"
    pq_tmp = dados / "dados_campo.tmp.parquet"

    agora = datetime.now().replace(microsecond=0)
    n = 25_002
    df_carga = pl.DataFrame({
        "Id": pl.Series(range(1, n + 1), dtype=pl.Int64),
        "DataHora": pl.Series([agora - timedelta(seconds=i) for i in range(n)], dtype=pl.Datetime("ms")),
        "Equipamento": ["Forno 01"] * n,
        "Sensor": ["Termopar Superior (TT-01)"] * n,
        "Grandeza": ["Temperatura"] * n,
        "Unidade": ["°C"] * n,
        "Valor": [1465.0] * n,
        "ValorReferencia": [1465.0] * n,
        "DesvioReferencia": [0.0] * n,
    })
    df_carga.write_parquet(pq)

    port = porta_livre()
    env = {k: v for k, v in os.environ.items()
           if not k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES"))}
    env.update(
        DADOS_PASTA_BASE=str(dados),
        Dados__PastaBase=str(dados),
        ASPNETCORE_ENVIRONMENT="Development",
        DOTNET_ENVIRONMENT="Development",
    )
    env.update(env_usuarios_teste())
    api_proc = subprocess.Popen(
        ["dotnet", str(dll), "--urls", f"http://127.0.0.1:{port}", "--Logging:LogLevel:Default", "Warning"],
        cwd=tmp,
        env=env,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    try:
        aguardar_porta(port)
        cliente = ClienteAutenticado(f"http://127.0.0.1:{port}")
        cliente.login_operador()
        auth_headers = cliente.cabecalhos_autenticados(incluir_csrf=True)
        url = f"http://127.0.0.1:{port}/api/RegistrosParquet"

        # 1. A-01: 4 leitores concorrentes na API × 60 publicações atômicas no ETL
        parar_leitores = threading.Event()
        leituras_ok = [0]
        erros_leitura = []

        def leitor():
            while not parar_leitores.is_set():
                try:
                    with urlopen(Request(url, headers=auth_headers), timeout=10) as resp:
                        resp.read()
                        leituras_ok[0] += 1
                except Exception as exc:
                    erros_leitura.append(f"{type(exc).__name__}: {exc}")

        threads = [threading.Thread(target=leitor) for _ in range(4)]
        for t in threads:
            t.start()

        publicacoes_ok = 0
        erros_publicacao = []
        for i in range(60):
            df_carga.write_parquet(pq_tmp)
            try:
                etl.publicar_parquet_atomico(str(pq_tmp), str(pq))
                publicacoes_ok += 1
            except Exception as exc:
                erros_publicacao.append(f"iter {i}: {type(exc).__name__}: {exc}")
            time.sleep(0.015)

        parar_leitores.set()
        for t in threads:
            t.join(timeout=5)

        assert leituras_ok[0] > 0, "Nenhuma leitura HTTP concluída durante o teste de carga"
        assert not erros_leitura, f"Erros de leitura concorrente: {erros_leitura[:5]}"
        assert publicacoes_ok == 60 and not erros_publicacao, f"Falhas na publicação atômica: {erros_publicacao[:5]}"
        print(f"OK concorrência API × ETL: {publicacoes_ok}/60 publicações e {leituras_ok[0]} leituras sem erro")

        # 2. ETag 200 -> 304 -> invalidação após atualização
        with urlopen(Request(url, headers=auth_headers), timeout=10) as r1:
            etag1 = r1.headers.get("ETag")
            assert etag1 and r1.status == 200
            r1.read()

        req304 = Request(url, headers={**auth_headers, "If-None-Match": etag1})
        try:
            urlopen(req304, timeout=10)
            raise AssertionError("Esperado HTTP 304 Not Modified para ETag inalterado")
        except HTTPError as exc:
            assert exc.code == 304, exc.code

        # 3. Compatibilidade com Parquet legado de 7 colunas
        legado = pl.DataFrame(
            [(1, agora - timedelta(minutes=2), "Forno 01", "Termopar Superior (TT-01)", "Temperatura", "°C", 1450.25)],
            orient="row",
            schema={
                "Id": pl.Int64,
                "DataHora": pl.Datetime("ms"),
                "Equipamento": pl.String,
                "Sensor": pl.String,
                "Grandeza": pl.String,
                "Unidade": pl.String,
                "Valor": pl.Float64,
            },
        )
        legado.write_parquet(pq)
        with urlopen(Request(url, headers=auth_headers), timeout=10) as r2:
            etag2 = r2.headers.get("ETag")
            linhas_legado = json.loads(r2.read())
        assert etag2 != etag1
        assert len(linhas_legado) == 1
        assert_medicao_proxima(linhas_legado[0]["valor"], 1450.25, "valor legado")
        assert linhas_legado[0]["valorReferencia"] is None
        assert linhas_legado[0]["desvioReferencia"] is None
        print("OK ETag 304, invalidação de versão e leitura de Parquet legado (7 colunas)")

        # 4. M-01: processo ETL vivo recebendo TXT corrompido, vazio e válido no mesmo ciclo
        sinal_parar = tmp / "etl.parar"
        etl_proc = subprocess.Popen(
            [sys.executable, "-u", "processar_dados_campo.py"],
            cwd=work,
            env=dict(env, DADOS_CONTROLE_PARAR=str(sinal_parar)),
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
        )
        try:
            (dados / "entrada" / "corrompido.txt").write_text(
                "DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor\n"
                "DATA_RUIM;Forno 01;Termopar Superior (TT-01);Temperatura;°C;100\n",
                encoding="utf-8",
            )
            (dados / "entrada" / "vazio.txt").write_text("", encoding="utf-8")
            ts_valido = agora.strftime("%Y-%m-%d %H:%M:%S")
            (dados / "entrada" / "valido.txt").write_text(
                "DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor\n"
                f"{ts_valido};Forno 01;Termopar Superior (TT-01);Temperatura;°C;1467.50\n",
                encoding="utf-8",
            )

            for _ in range(80):
                if (dados / "processados" / "valido.txt").exists() and (dados / "processador.online").exists():
                    break
                time.sleep(0.1)

            assert etl_proc.poll() is None, "ETL encerrou ao receber TXT inválido/vazio"
            assert (dados / "processador.online").exists(), "Heartbeat do ETL ausente"
            assert (dados / "processados" / "valido.txt").is_file()
            quarentena = sorted(p.name for p in (dados / "quarentena").glob("*.txt"))
            assert quarentena == ["corrompido.txt", "vazio.txt"], quarentena

            with urlopen(Request(url, headers=auth_headers), timeout=10) as r3:
                linhas_finais = json.loads(r3.read())
            assert len(linhas_finais) == 2
            assert linhas_finais[0]["valorReferencia"] is None
            assert_medicao_proxima(linhas_finais[1]["valor"], 1467.5, "valor enriquecido")
            assert_medicao_proxima(linhas_finais[1]["valorReferencia"], 1465.0, "valorReferencia enriquecido")
            assert_medicao_proxima(linhas_finais[1]["desvioReferencia"], 2.5, "desvioReferencia enriquecido")
        finally:
            sinal_parar.touch()
            assert etl_proc.wait(timeout=10) == 0
        print("OK ETL vivo com quarentena de TXT inválido/vazio, heartbeat ativo e enriquecimento intacto")
    finally:
        if api_proc.poll() is None:
            api_proc.terminate()
            api_proc.wait(timeout=10)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="dadoseng_concorrencia_") as pasta:
        testar(Path(pasta))
