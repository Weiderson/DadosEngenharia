"""Teste permanente e benchmark do endpoint otimizado /api/RegistrosParquet/painel (M-02).

Valida paridade com o endpoint legado /api/RegistrosParquet, ETag 200/304, troca de sensores,
compressão HTTP (gzip), invalidação de cache após nova publicação e após limpeza, Parquet legado
e benchmark comparativo com 129.600 linhas (janela contínua de 24h).

Uso:
    dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Release
    python tests/teste_painel_otimizado.py
    python tests/teste_painel_otimizado.py --benchmark
"""
from datetime import datetime, timedelta
import gzip
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

import numpy as np
import polars as pl

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import ClienteAutenticado, env_usuarios_teste
from _comparacao import assert_medicao_proxima, validar_limites_comparacao_float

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


def aguardar_porta(port):
    for _ in range(150):
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=0.2):
                return
        except OSError:
            time.sleep(0.1)
    raise TimeoutError(f"API não abriu na porta {port}")


def requisitar(url, method="GET", headers=None, timeout=30):
    req = Request(url, data=b"" if method == "POST" else None, headers=headers or {}, method=method)
    t0 = time.perf_counter()
    try:
        with urlopen(req, timeout=timeout) as resp:
            bruto = resp.read()
            ms = (time.perf_counter() - t0) * 1000
            hdrs = {k.lower(): v for k, v in resp.headers.items()}
            corpo = gzip.decompress(bruto) if hdrs.get("content-encoding") == "gzip" else bruto
            return resp.status, hdrs, bruto, corpo, ms
    except HTTPError as exc:
        bruto = exc.read()
        ms = (time.perf_counter() - t0) * 1000
        hdrs = {k.lower(): v for k, v in exc.headers.items()}
        return exc.code, hdrs, bruto, bruto, ms


def metricas_processo(pid):
    if os.name == "nt":
        cmd = (
            f"$p=Get-Process -Id {pid}; "
            "[PSCustomObject]@{ws=$p.WorkingSet64;priv=$p.PrivateMemorySize64;cpu=$p.TotalProcessorTime.TotalMilliseconds} | ConvertTo-Json -Compress"
        )
        raw = subprocess.check_output(["powershell", "-NoProfile", "-Command", cmd], text=True).strip()
        d = json.loads(raw)
        return {
            "working_set_mb": round(d["ws"] / (1024 * 1024), 1),
            "private_mb": round(d["priv"] / (1024 * 1024), 1),
            "cpu_ms": round(d["cpu"], 1),
        }
    return {}


def gerar_parquet_24h(destino: Path, n_rows: int):
    agora = datetime.now().replace(microsecond=0)
    base_ts = agora - timedelta(hours=12)
    eqs = ["Forno 01", "Forno 02", "Linha de Envase"] * (n_rows // 3)
    sns = ["Termopar Superior (TT-01)", "Termopar Porta (TT-02)", "Analisador Energia (ET-01)"] * (n_rows // 3)
    grs = ["Temperatura", "Temperatura", "Potência"] * (n_rows // 3)
    uns = ["°C", "°C", "kW"] * (n_rows // 3)
    rng = np.random.default_rng(42)
    vals = np.round(rng.normal(1000.0, 10.0, n_rows), 2)
    refs = np.array([1465.0, 1425.0, 365.0] * (n_rows // 3), dtype=np.float64)
    devs = np.round(vals - refs, 2)
    dts = [base_ts + timedelta(seconds=(i // 3) * 2) for i in range(n_rows)]
    df = pl.DataFrame({
        "Id": pl.Series(range(1, n_rows + 1), dtype=pl.Int64),
        "DataHora": pl.Series(dts, dtype=pl.Datetime("ms")),
        "Equipamento": eqs,
        "Sensor": sns,
        "Grandeza": grs,
        "Unidade": uns,
        "Valor": vals,
        "ValorReferencia": refs,
        "DesvioReferencia": devs,
    })
    df.write_parquet(destino)


def iniciar_api(tmp: Path, dados: Path):
    dll = localizar_dll()
    port = porta_livre()
    env = {k: v for k, v in os.environ.items()
           if not k.upper().endswith(("HTTPS_PORT", "HTTPS_PORTS", "HOSTINGSTARTUPASSEMBLIES"))}
    env.update(
        Dados__PastaBase=str(dados),
        ASPNETCORE_ENVIRONMENT="Development",
        DOTNET_ENVIRONMENT="Development",
    )
    env.update(env_usuarios_teste())
    proc = subprocess.Popen(
        ["dotnet", str(dll), "--urls", f"http://127.0.0.1:{port}", "--Logging:LogLevel:Default", "Warning"],
        cwd=tmp,
        env=env,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    aguardar_porta(port)
    cliente = ClienteAutenticado(f"http://127.0.0.1:{port}")
    cliente.login_operador()
    auth_hdrs = cliente.cabecalhos_autenticados(incluir_csrf=True)
    return proc, port, auth_hdrs


def testar_funcional(tmp: Path):
    validar_limites_comparacao_float()
    dados = tmp / "dados_func"
    dados.mkdir()
    pq = dados / "dados_campo.parquet"
    agora = datetime.now().replace(microsecond=0)

    # 1. Parquet legado (7 colunas) + 40 pontos em 2 sensores
    rows = []
    idx = 1
    for i in range(35):
        rows.append((idx, agora - timedelta(seconds=(40 - i) * 2), "Forno 01", "Termopar Superior (TT-01)", "Temperatura", "°C", 1450.0 + i))
        idx += 1
    for i in range(5):
        rows.append((idx, agora - timedelta(seconds=(10 - i) * 2), "Bancada Zero", "Sensor Zero (Z-01)", "Diferencial", "Pa", -0.5 + i * 0.25))
        idx += 1

    pl.DataFrame(rows, orient="row", schema={
        "Id": pl.Int64, "DataHora": pl.Datetime("ms"), "Equipamento": pl.String,
        "Sensor": pl.String, "Grandeza": pl.String, "Unidade": pl.String, "Valor": pl.Float64,
    }).write_parquet(pq)

    proc, port, auth = iniciar_api(tmp, dados)
    try:
        base = f"http://127.0.0.1:{port}/api"
        st_leg, _, _, body_leg, _ = requisitar(f"{base}/RegistrosParquet", headers=auth)
        assert st_leg == 200
        todos = json.loads(body_leg)

        q1 = urlencode({"equipamento": "Forno 01", "sensor": "Termopar Superior (TT-01)"})
        st_p, hdr_p, bruto_p, body_p, _ = requisitar(
            f"{base}/RegistrosParquet/painel?{q1}", headers={**auth, "Accept-Encoding": "gzip"}
        )
        assert st_p == 200
        assert hdr_p.get("content-encoding") == "gzip", hdr_p
        assert len(bruto_p) < len(body_p)
        painel = json.loads(body_p)
        assert painel["totalRegistros"] == 40
        assert len(painel["resumoSensores"]) == 2
        assert len(painel["ultimosRegistros"]) == 15
        assert len(painel["serieGrafico"]) == 30
        assert painel["equipamentoSelecionado"] == "Forno 01"
        assert painel["sensorSelecionado"] == "Termopar Superior (TT-01)"
        # Paridade exata campo a campo (incluindo dataHora, valorReferencia=null e desvioReferencia=null)
        assert painel["ultimosRegistros"][0] == todos[-1]
        assert painel["serieGrafico"][-1] == [r for r in todos if r["equipamento"] == "Forno 01"][-1]
        assert painel["serieGrafico"][0]["valorReferencia"] is None

        # ETag 304 para mesmo sensor
        etag1 = hdr_p["etag"]
        st304, _, bruto304, _, _ = requisitar(
            f"{base}/RegistrosParquet/painel?{q1}", headers={**auth, "If-None-Match": etag1}
        )
        assert st304 == 304 and len(bruto304) == 0

        # Troca de sensor muda ETag e retorna série correta do cache
        q2 = urlencode({"equipamento": "Bancada Zero", "sensor": "Sensor Zero (Z-01)"})
        st_p2, hdr_p2, _, body_p2, _ = requisitar(
            f"{base}/RegistrosParquet/painel?{q2}", headers={**auth, "If-None-Match": etag1}
        )
        assert st_p2 == 200 and hdr_p2["etag"] != etag1
        painel2 = json.loads(body_p2)
        assert len(painel2["serieGrafico"]) == 5
        assert painel2["equipamentoSelecionado"] == "Bancada Zero"

        # Fallback quando sensor solicitado não existe
        q_inex = urlencode({"equipamento": "Inexistente", "sensor": "X"})
        st_fb, _, _, body_fb, _ = requisitar(f"{base}/RegistrosParquet/painel?{q_inex}", headers=auth)
        assert st_fb == 200
        painel_fb = json.loads(body_fb)
        assert painel_fb["equipamentoSelecionado"] == "Bancada Zero"  # 1º em ordem alfabética

        # Nova publicação (com referência zero e referência positiva) invalida o cache automaticamente
        time.sleep(0.05)
        pl.DataFrame([
            (1, agora, "Bancada Zero", "Sensor Zero (Z-01)", "Diferencial", "Pa", -0.75, 0.0, -0.75),
            (2, agora, "Forno 01", "Termopar Superior (TT-01)", "Temperatura", "°C", 1467.5, 1465.0, 2.5),
        ], orient="row", schema={
            "Id": pl.Int64, "DataHora": pl.Datetime("ms"), "Equipamento": pl.String,
            "Sensor": pl.String, "Grandeza": pl.String, "Unidade": pl.String,
            "Valor": pl.Float64, "ValorReferencia": pl.Float64, "DesvioReferencia": pl.Float64,
        }).write_parquet(pq)

        st_upd, hdr_upd, _, body_upd, _ = requisitar(
            f"{base}/RegistrosParquet/painel?{q2}", headers={**auth, "If-None-Match": hdr_p2["etag"]}
        )
        assert st_upd == 200 and hdr_upd["etag"] != hdr_p2["etag"]
        painel_upd = json.loads(body_upd)
        assert painel_upd["totalRegistros"] == 2
        assert_medicao_proxima(painel_upd["serieGrafico"][0]["valorReferencia"], 0.0, "referencia zero painel")
        assert_medicao_proxima(painel_upd["serieGrafico"][0]["desvioReferencia"], -0.75, "desvio negativo painel")

        # Limpeza via API invalida cache e faz /painel retornar 404
        st_limp, _, _, _, _ = requisitar(f"{base}/Simulacao/limpar", method="POST", headers=auth)
        assert st_limp == 200
        st_404, _, _, _, _ = requisitar(f"{base}/RegistrosParquet/painel?{q2}", headers=auth)
        assert st_404 == 404
        print("OK paridade legado/painel, gzip, ETag 304, troca de sensor, fallback e invalidação pós-publicação/limpeza")
    finally:
        if proc.poll() is None:
            proc.terminate()
            proc.wait(timeout=10)


def executar_benchmark(tmp: Path):
    n_rows = 129_600
    dados = tmp / "dados_bench"
    dados.mkdir()
    pq = dados / "dados_campo.parquet"
    gerar_parquet_24h(pq, n_rows)
    pq_kb = round(pq.stat().st_size / 1024, 1)

    q_forno1 = urlencode({"equipamento": "Forno 01", "sensor": "Termopar Superior (TT-01)"})
    q_forno2 = urlencode({"equipamento": "Forno 02", "sensor": "Termopar Porta (TT-02)"})

    # Processo isolado 1: medir apenas /painel (frio, cache quente troca de sensor, 304, gzip)
    proc_painel, port_p, auth_p = iniciar_api(tmp, dados)
    try:
        base_p = f"http://127.0.0.1:{port_p}/api"
        # Warmup JIT em rota leve
        requisitar(f"{base_p}/Simulacao/status", headers=auth_p)
        m_antes = metricas_processo(proc_painel.pid)

        st_frio, hdr_frio, bruto_frio, body_frio, ms_frio = requisitar(
            f"{base_p}/RegistrosParquet/painel?{q_forno1}", headers=auth_p
        )
        assert st_frio == 200
        m_frio = metricas_processo(proc_painel.pid)

        # Gzip em /painel (cache quente)
        st_gz, hdr_gz, bruto_gz, body_gz, ms_gz = requisitar(
            f"{base_p}/RegistrosParquet/painel?{q_forno1}", headers={**auth_p, "Accept-Encoding": "gzip"}
        )
        assert st_gz == 200 and hdr_gz.get("content-encoding") == "gzip"

        # 20 trocas de sensor sobre o cache quente
        tempos_troca = []
        for i in range(20):
            q = q_forno2 if i % 2 == 0 else q_forno1
            st_t, _, _, _, ms_t = requisitar(f"{base_p}/RegistrosParquet/painel?{q}", headers={**auth_p, "Accept-Encoding": "gzip"})
            assert st_t == 200
            tempos_troca.append(ms_t)

        # 20 consultas 304 (ETag)
        tempos_304 = []
        for _ in range(20):
            st_3, _, _, _, ms_3 = requisitar(
                f"{base_p}/RegistrosParquet/painel?{q_forno1}", headers={**auth_p, "If-None-Match": hdr_frio["etag"]}
            )
            assert st_3 == 304
            tempos_304.append(ms_3)

        m_depois_painel = metricas_processo(proc_painel.pid)
        painel_stats = {
            "parquet_kb": pq_kb,
            "cold_200_ms": round(ms_frio, 1),
            "raw_json_kb": round(len(body_frio) / 1024, 2),
            "gzip_kb": round(len(bruto_gz) / 1024, 2),
            "warm_gzip_200_ms": round(ms_gz, 2),
            "warm_switch_avg_ms": round(sum(tempos_troca) / len(tempos_troca), 2),
            "etag_304_avg_ms": round(sum(tempos_304) / len(tempos_304), 2),
            "mem_antes_mb": m_antes.get("working_set_mb"),
            "mem_apos_cold_mb": m_frio.get("working_set_mb"),
            "mem_apos_40_reqs_mb": m_depois_painel.get("working_set_mb"),
            "cpu_total_delta_ms": round(m_depois_painel.get("cpu_ms", 0) - m_antes.get("cpu_ms", 0), 1),
        }
    finally:
        if proc_painel.poll() is None:
            proc_painel.terminate()
            proc_painel.wait(timeout=10)

    # Processo isolado 2: medir endpoint legado /api/RegistrosParquet (sem gzip e com gzip)
    proc_legado, port_l, auth_l = iniciar_api(tmp, dados)
    try:
        base_l = f"http://127.0.0.1:{port_l}/api"
        requisitar(f"{base_l}/Simulacao/status", headers=auth_l)
        m_l_antes = metricas_processo(proc_legado.pid)

        st_l, _, bruto_l, body_l, ms_l = requisitar(f"{base_l}/RegistrosParquet", headers=auth_l, timeout=60)
        assert st_l == 200
        m_l_apos_raw = metricas_processo(proc_legado.pid)

        st_lgz, hdr_lgz, bruto_lgz, _, ms_lgz = requisitar(
            f"{base_l}/RegistrosParquet", headers={**auth_l, "Accept-Encoding": "gzip"}, timeout=60
        )
        assert st_lgz == 200 and hdr_lgz.get("content-encoding") == "gzip"
        m_l_depois = metricas_processo(proc_legado.pid)

        legado_stats = {
            "raw_200_ms": round(ms_l, 1),
            "raw_json_mb": round(len(body_l) / (1024 * 1024), 2),
            "gzip_200_ms": round(ms_lgz, 1),
            "gzip_mb": round(len(bruto_lgz) / (1024 * 1024), 2),
            "mem_antes_mb": m_l_antes.get("working_set_mb"),
            "mem_apos_raw_mb": m_l_apos_raw.get("working_set_mb"),
            "mem_apos_gzip_mb": m_l_depois.get("working_set_mb"),
            "cpu_total_delta_ms": round(m_l_depois.get("cpu_ms", 0) - m_l_antes.get("cpu_ms", 0), 1),
        }
    finally:
        if proc_legado.poll() is None:
            proc_legado.terminate()
            proc_legado.wait(timeout=10)

    print(json.dumps({"rows": n_rows, "painel": painel_stats, "legado": legado_stats}, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="dadoseng_painel_") as pasta:
        p = Path(pasta)
        testar_funcional(p)
        if "--benchmark" in sys.argv[1:]:
            executar_benchmark(p)
