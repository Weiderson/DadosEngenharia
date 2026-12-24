import json
import math
from pathlib import Path
import os
import time
import random
import numpy as np

import heartbeat as hb

pasta_dados = hb.dados
pasta_entrada = os.path.join(pasta_dados, "entrada")
os.makedirs(pasta_entrada, exist_ok=True)


TEMPO_MAXIMO_SEGUNDOS = 300

def carregar_sensores(caminho=Path(__file__).with_name("sensores.json")):
    catalogo = json.loads(caminho.read_text(encoding="utf-8-sig"))
    if not isinstance(catalogo, list) or len(catalogo) < 3:
        raise ValueError("sensores.json precisa de pelo menos três sensores.")
    chaves = set()
    for i, item in enumerate(catalogo, 1):
        if not isinstance(item, dict):
            raise ValueError(f"Sensor {i}: esperado um objeto JSON.")
        for campo in ("equipamento", "sensor", "grandeza", "unidade"):
            texto = item.get(campo)
            if not isinstance(texto, str) or not texto.strip() or any(c in texto for c in ';\r\n"'):
                raise ValueError(f"Sensor {i}: texto inválido em {campo}.")
        chave = (item["equipamento"], item["sensor"])
        if chave in chaves:
            raise ValueError(f"Equipamento e sensor repetidos: {chave}")
        chaves.add(chave)
        for campo in ("base", "amplitude", "ruido", "frequencia_rad_por_ciclo", "fase_graus"):
            valor = item.get(campo)
            if type(valor) not in (int, float) or not math.isfinite(valor):
                raise ValueError(f"Sensor {i}: número inválido em {campo}.")
        if item["amplitude"] < 0 or item["ruido"] < 0 or item["frequencia_rad_por_ciclo"] <= 0:
            raise ValueError(f"Sensor {i}: frequência deve ser positiva e amplitude e ruído não negativos.")
    return catalogo


def calcular_valor(item, ciclo):
    angulo = ciclo * item["frequencia_rad_por_ciclo"] + np.deg2rad(item["fase_graus"])
    valor = item["base"] + item["amplitude"] * np.sin(angulo) + np.random.normal(0, item["ruido"])
    return round(float(valor), 2)


catalogo_sensores = carregar_sensores()
passo = 0

def simulacao_esta_ativa():
    try:
        idade = time.time() - hb.flag.stat().st_mtime
    except FileNotFoundError:
        return False
    # O monitor da API registra a pausa ou conclusão sob a mesma trava.
    return idade < TEMPO_MAXIMO_SEGUNDOS and hb.online(hb.processador)


def gerar_arquivo_txt():
    global passo
    passo += 1

    agora = hb.agora_local().replace(microsecond=0)
    timestamp_arquivo = agora.strftime("%Y%m%d_%H%M%S")
    data_hora_str = agora.strftime("%Y-%m-%d %H:%M:%S")

    amostras = random.sample(catalogo_sensores, k=3)

    linhas_csv = ["DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor"]

    for item in amostras:
        valor = calcular_valor(item, passo)
        linhas_csv.append(
            f"{data_hora_str};{item['equipamento']};{item['sensor']};"
            f"{item['grandeza']};{item['unidade']};{valor}"
        )

    if random.random() < 0.3 and len(linhas_csv) > 2:
        linhas_csv.append(linhas_csv[1])
        linhas_csv.append(linhas_csv[2])

    nome_final = f"medidores_{timestamp_arquivo}.txt"
    caminho_final = os.path.join(pasta_entrada, nome_final)
    caminho_tmp = os.path.join(pasta_entrada, f"{nome_final}.tmp")

    with open(caminho_tmp, "w", encoding="utf-8") as f:
        f.write("\n".join(linhas_csv) + "\n")

    os.replace(caminho_tmp, caminho_final)
    print(f"[{data_hora_str}] Gerado: {nome_final} ({len(linhas_csv) - 1} registros)")

if __name__ == "__main__":
    hb.registrar_sinais_encerramento()
    print(f"Coletor em espera. Fuso: {hb.descricao_fuso()}", flush=True)
    try:
        while not hb.parada_solicitada():
            with hb.trava():
                hb.atualizar(hb.coletor)
                if simulacao_esta_ativa():
                    gerar_arquivo_txt()
            hb.aguardar(hb.intervalo)
    except KeyboardInterrupt:
        pass
    finally:
        hb.encerrar(hb.coletor)
