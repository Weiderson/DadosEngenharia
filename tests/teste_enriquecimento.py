"""Regressão do Transform em cópia temporária, sem acessar a pasta de dados local."""
from datetime import datetime, timedelta
import json
import math
import os
from pathlib import Path
import shutil
import sys
import tempfile

import polars as pl


def testar(tmp):
    origem = Path(__file__).resolve().parents[1] / "Scripts_ETL"
    for nome in ("processar_dados_campo.py", "heartbeat.py", "sensores.json"):
        shutil.copyfile(origem / nome, tmp / nome)
    os.environ["DADOS_PASTA_BASE"] = str(tmp / "dados")
    sys.path.insert(0, str(tmp))
    import processar_dados_campo as etl

    assert etl.pasta_dados == (tmp / "dados").resolve()
    catalogo = json.loads(etl.CATALOGO.read_text(encoding="utf-8-sig"))
    sensor = catalogo[0]
    nome = sensor["sensor"]
    unidade = sensor["unidade"]
    agora = datetime.now().replace(microsecond=0)
    base = float(sensor["base"])
    chaves = ["Id", "DataHora", "Equipamento", "Sensor", "Grandeza", "Unidade", "Valor"]
    historico = pl.DataFrame([
        (1, agora - timedelta(minutes=2), sensor["equipamento"], nome, "Temperatura", unidade, 123.45),
        (2, agora - timedelta(hours=25), "Expirado", nome, "Temperatura", unidade, 456.78)
    ], orient="row", schema=chaves).with_columns(pl.col("DataHora").cast(pl.Datetime("ms")))
    historico.write_parquet(etl.arquivo)

    def lote(i, linhas):
        txt = Path(etl.pasta_entrada) / f"lote{i}.txt"
        txt.write_text(";".join(chaves[1:]) + "\n" + "".join(
            f"{agora};{eq};{sn};Temperatura;{un};{val}\n" for eq, sn, un, val in linhas
        ), encoding="utf8")
        with etl.hb.trava(".processamento.lock"):
            etl.processar_ciclo()
        assert not txt.exists() and (Path(etl.pasta_processados) / txt.name).is_file()
        assert not Path(etl.arquivo_tmp).exists()
        return pl.read_parquet(etl.arquivo)

    def salvar(itens):
        etl.CATALOGO.write_text(json.dumps(itens), encoding="utf8")

    salvar(catalogo + [
        dict(sensor, equipamento="002", base=0),
        dict(sensor, equipamento="003", base=None),
        dict(sensor, equipamento="004", base=10),
        dict(sensor, equipamento="004", base=11),
        dict(sensor, equipamento="005", base="erro"),
        dict(sensor, equipamento="006", base=1410.75),
    ])
    primeira = (sensor["equipamento"], nome, unidade, base + 2.5)
    tabela = lote(1, [primeira, primeira, ("002", nome, unidade, -0.75),
                       ("003", nome, unidade, 7), ("004", nome, unidade, 8),
                       ("005", nome, unidade, 9), ("006", nome, "bar", 10),
                       ("007", nome, unidade, 11), ("002", "outro", unidade, 12),
                       ("008", "outro", unidade, 0)])
    assert tabela.columns == chaves + ["ValorReferencia", "DesvioReferencia"]
    assert tabela.height == 10
    assert tabela["ValorReferencia"].dtype == tabela["DesvioReferencia"].dtype == pl.Float64
    assert tabela.row(0)[-3:] == (123.45, None, None)
    assert "Expirado" not in tabela["Equipamento"].to_list()
    def valores(df, eq, sn=nome):
        return df.filter((pl.col("Equipamento") == eq) & (pl.col("Sensor") == sn)).row(-1)[-3:]
    assert valores(tabela, sensor["equipamento"]) == (base + 2.5, base, 2.5)
    assert valores(tabela, "002") == (-0.75, 0, -0.75)
    assert tabela["DesvioReferencia"].null_count() == 8
    assert tabela["ValorReferencia"].null_count() == 8
    print("OK chave composta, unidades, base zero, nulos, ambiguidade, legado, deduplicação e retenção")
    agora += timedelta(seconds=1)
    salvar([dict(sensor, base=1.45)])
    tabela2 = lote(2, [(sensor["equipamento"], nome, unidade, 1.32)])
    assert tabela2.head(10).equals(tabela)
    assert math.isclose(tabela2["DesvioReferencia"][-1], -0.13)
    agora += timedelta(seconds=1)
    etl.CATALOGO.unlink()
    tabela3 = lote(3, [primeira])
    assert tabela3.height == 12 and tabela3.row(-1)[-3:] == (base + 2.5, None, None)
    print("OK troca de referência, histórico intacto e catálogo ausente")

    # M-01: arquivos malformados ou vazios vão para quarentena sem impedir TXT válidos no mesmo lote
    agora += timedelta(seconds=1)
    entrada = Path(etl.pasta_entrada)
    quarentena = Path(etl.pasta_quarentena)
    (entrada / "01_vazio.txt").write_text("", encoding="utf8")
    (entrada / "02_so_cabecalho.txt").write_text(";".join(chaves[1:]) + "\n", encoding="utf8")
    (entrada / "03_data_ruim.txt").write_text(
        ";".join(chaves[1:]) + "\nDATA_INVALIDA;Forno 01;TT-01;Temperatura;°C;100\n", encoding="utf8"
    )
    (entrada / "04_coluna_faltando.txt").write_text("DataHora;Equipamento\n2026-12-23 10:00:00;Forno 01\n", encoding="utf8")
    valido = entrada / "05_valido.txt"
    valido.write_text(
        ";".join(chaves[1:]) + f"\n{agora};{sensor['equipamento']};{nome};Temperatura;{unidade};{base + 1.0}\n",
        encoding="utf8",
    )
    with etl.hb.trava(".processamento.lock"):
        etl.processar_ciclo()
    assert not list(entrada.glob("*.txt"))
    assert (Path(etl.pasta_processados) / "05_valido.txt").is_file()
    for invalido in ("01_vazio.txt", "02_so_cabecalho.txt", "03_data_ruim.txt", "04_coluna_faltando.txt"):
        assert (quarentena / invalido).is_file()
    tabela4 = pl.read_parquet(etl.arquivo)
    assert tabela4.height == 13 and tabela4.row(-1)[-3:] == (base + 1.0, None, None)

    # A-01: retry curto na substituição atômica em caso de PermissionError transitório no Windows
    if os.name == "nt":
        real_replace = etl.os.replace
        chamadas = {"n": 0}
        def replace_intermitente(src, dst):
            chamadas["n"] += 1
            if chamadas["n"] < 3:
                raise PermissionError("WinError 5 simulado")
            return real_replace(src, dst)
        src_tmp = tmp / "retry.tmp"
        dst_arq = tmp / "retry.parquet"
        src_tmp.write_bytes(b"ok")
        etl.os.replace = replace_intermitente
        try:
            etl.publicar_parquet_atomico(str(src_tmp), str(dst_arq))
        finally:
            etl.os.replace = real_replace
        assert chamadas["n"] == 3 and dst_arq.read_bytes() == b"ok"

    # B-06: timeout explícito na aquisição de trava ocupada por outro processo (Windows e Linux)
    import subprocess
    holder = subprocess.Popen(
        [sys.executable, "-c",
         "import sys, time\nsys.path.insert(0, sys.argv[1])\nimport heartbeat as hb\n"
         "with hb.trava('.teste_timeout.lock', timeout=2.0):\n"
         "    print('LOCKED', flush=True)\n"
         "    time.sleep(0.6)\n",
         str(tmp)],
        stdout=subprocess.PIPE,
        text=True,
        env=dict(os.environ, DADOS_PASTA_BASE=str(tmp / "dados")),
    )
    try:
        assert holder.stdout.readline().strip() == "LOCKED"
        try:
            with etl.hb.trava(".teste_timeout.lock", timeout=0.15):
                raise AssertionError("Esperado TimeoutError quando a trava já está ocupada por outro processo")
        except TimeoutError:
            pass
    finally:
        holder.wait(timeout=5)
    print("OK quarentena de TXT inválido/vazio, retry de publicação atômica e timeout de trava")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as pasta:
        testar(Path(pasta))
