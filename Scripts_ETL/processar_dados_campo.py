import json
import math
from pathlib import Path
import os
import time
import glob
import shutil
from datetime import timedelta
import numpy as np
import polars as pl

# Caminhos integrados com o projeto DadosEngenharia.Server
# (Cria automaticamente Dados/, Dados/entrada/ e Dados/processados/ se não existirem)
import heartbeat as hb

pasta_dados = hb.dados
pasta_entrada = os.path.join(pasta_dados, "entrada")
pasta_processados = os.path.join(pasta_dados, "processados")
pasta_quarentena = os.path.join(pasta_dados, "quarentena")
os.makedirs(pasta_entrada, exist_ok=True)
os.makedirs(pasta_processados, exist_ok=True)

arquivo = os.path.join(pasta_dados, "dados_campo.parquet")
arquivo_tmp = os.path.join(pasta_dados, "dados_campo.tmp.parquet")

# Janela de retenção deslizante (mantém apenas as últimas 24 horas no Parquet)
HORAS_RETENCAO = 24

CATALOGO = Path(__file__).with_name("sensores.json")
CHAVE = ["Equipamento", "Sensor"]
COLUNAS_ENTRADA = ("DataHora", "Equipamento", "Sensor", "Grandeza", "Unidade", "Valor")
TENTATIVAS_PUBLICACAO = 20
ATRASO_INICIAL_PUBLICACAO = 0.025
ATRASO_MAXIMO_PUBLICACAO = 0.2


def ler_referencias():
    """Uma referência inequívoca por par. Nunca multiplicar medições no join."""
    try:
        itens = json.loads(CATALOGO.read_text(encoding="utf-8-sig"))
        if not isinstance(itens, list):
            raise ValueError("esperada uma lista de sensores")
    except (OSError, ValueError) as exc:
        print(f"Catálogo indisponível ({exc}). Lote sem referências.", flush=True)
        itens = []

    linhas = []
    for item in itens:
        if not isinstance(item, dict):
            continue
        equipamento, sensor = item.get("equipamento"), item.get("sensor")
        if not all(isinstance(s, str) and s.strip() for s in (equipamento, sensor)):
            continue
        base = item.get("base")
        unidade = item.get("unidade")
        if type(base) not in (int, float) or not math.isfinite(base):
            base = None
        linhas.append((equipamento, sensor, unidade if isinstance(unidade, str) else None, base))

    tabela = pl.DataFrame(linhas, orient="row", schema={
        "Equipamento": pl.String, "Sensor": pl.String,
        "UnidadeCatalogo": pl.String, "ValorReferencia": pl.Float64,
    })
    return tabela.filter(pl.len().over(CHAVE) == 1)


def enriquecer(medicoes):
    dados = medicoes.join(ler_referencias(), on=CHAVE, how="left", validate="m:1")
    dados = dados.with_columns(
        pl.when(pl.col("UnidadeCatalogo") == pl.col("Unidade"))
        .then(pl.col("ValorReferencia")).otherwise(None).alias("ValorReferencia")
    ).drop("UnidadeCatalogo")

    # NumPy representa os nulos Float64 por NaN. Restaurar nulos reais no Parquet.
    with np.errstate(invalid="ignore", over="ignore"):
        desvios = np.subtract(dados["Valor"].to_numpy(), dados["ValorReferencia"].to_numpy())
    desvios[~np.isfinite(desvios)] = np.nan
    return dados.with_columns(pl.Series("DesvioReferencia", desvios, nan_to_null=True))


def quarentenar_arquivo(caminho_txt, motivo):
    """Isola TXT malformado ou vazio sem descartar evidência e sem interromper o ETL."""
    os.makedirs(pasta_quarentena, exist_ok=True)
    nome = os.path.basename(caminho_txt)
    destino = os.path.join(pasta_quarentena, nome)
    if os.path.exists(destino):
        stem, ext = os.path.splitext(nome)
        sufixo = hb.agora_local().strftime("%Y%m%d_%H%M%S_%f")
        destino = os.path.join(pasta_quarentena, f"{stem}_{sufixo}{ext}")
    shutil.move(caminho_txt, destino)
    print(f"[QUARENTENA] {nome}: {motivo}", flush=True)


def ler_e_tipar_txt(caminho_txt):
    """Lê e valida um TXT de entrada preservando identificadores textuais e tipos esperados."""
    df_bruto = pl.read_csv(
        caminho_txt,
        separator=";",
        has_header=True,
        infer_schema=False,  # Preserva identificadores como 001 e evita tipos diferentes entre TXT.
    )
    ausentes = [col for col in COLUNAS_ENTRADA if col not in df_bruto.columns]
    if ausentes:
        raise ValueError(f"colunas obrigatórias ausentes: {', '.join(ausentes)}")
    if df_bruto.is_empty():
        raise ValueError("arquivo sem registros de medição")

    df_tipado = df_bruto.select(list(COLUNAS_ENTRADA)).with_columns([
        pl.col("DataHora").str.to_datetime("%Y-%m-%d %H:%M:%S", strict=False).cast(pl.Datetime("ms")),
        pl.col("Equipamento").cast(pl.String),
        pl.col("Sensor").cast(pl.String),
        pl.col("Grandeza").cast(pl.String),
        pl.col("Unidade").cast(pl.String),
        pl.col("Valor").cast(pl.Float64, strict=False),
    ])
    datas_invalidas = df_tipado["DataHora"].null_count()
    if datas_invalidas > 0:
        raise ValueError(f"{datas_invalidas} valor(es) inválido(s) em DataHora")
    return df_tipado


def publicar_parquet_atomico(origem_tmp, destino):
    """Substitui o Parquet atomicamente com retry curto para contenção de leitura no Windows."""
    atraso = ATRASO_INICIAL_PUBLICACAO
    for tentativa in range(1, TENTATIVAS_PUBLICACAO + 1):
        try:
            os.replace(origem_tmp, destino)
            return
        except PermissionError:
            if os.name != "nt" or tentativa == TENTATIVAS_PUBLICACAO:
                raise
            time.sleep(atraso)
            atraso = min(atraso * 1.5, ATRASO_MAXIMO_PUBLICACAO)


def processar_ciclo():
    # =========================================================================
    # 1. EXTRACT (Extração de .txt reais + Histórico)
    # =========================================================================
    # O coletor publica o TXT completo via os.replace. Arquivos .tmp ficam de fora.
    arquivos_prontos = sorted(glob.glob(os.path.join(pasta_entrada, "*.txt")))
    if not arquivos_prontos:
        return  # Nenhum arquivo novo pronto neste ciclo

    lista_dfs = []
    arquivos_validos = []
    for caminho_txt in arquivos_prontos:
        try:
            df_temp = ler_e_tipar_txt(caminho_txt)
        except (pl.exceptions.PolarsError, ValueError, UnicodeDecodeError) as exc:
            quarentenar_arquivo(caminho_txt, str(exc))
            continue
        lista_dfs.append(df_temp)
        arquivos_validos.append(caminho_txt)

    if not lista_dfs:
        return

    if os.path.exists(arquivo):
        df_atual = pl.read_parquet(arquivo).drop("Id")
    else:
        df_atual = pl.DataFrame()

    # =========================================================================
    # 2. TRANSFORM (Enriquecimento, Retenção 24h e Deduplicação com Polars/NumPy)
    # =========================================================================
    df_novos = enriquecer(pl.concat(lista_dfs))
    # O catálogo de hoje não comprova a referência de uma leitura histórica.
    # O concat diagonal preenche só as colunas ausentes do Parquet legado com null.
    df_combinado = (pl.concat([df_atual, df_novos], how="diagonal_relaxed")
                    if not df_atual.is_empty() else df_novos)
    antes = df_combinado.height

    # Corte temporal deslizante de 24 horas (fuso alinhado ao coletor via heartbeat.agora_local)
    limite_retencao = hb.agora_local() - timedelta(hours=HORAS_RETENCAO)

    df_combinado = (
        df_combinado
        .filter(pl.col("DataHora") >= limite_retencao)
        .unique(subset=["DataHora", "Equipamento", "Sensor"], keep="first")
        .sort(["DataHora", "Equipamento", "Sensor"])
        .with_row_index(name="Id", offset=1)
        .with_columns(pl.col("Id").cast(pl.Int64))
    )

    depois = df_combinado.height

    # =========================================================================
    # 3. LOAD (Gravação Atômica + Arquivamento Seguro)
    # =========================================================================
    try:
        df_combinado.write_parquet(arquivo_tmp)
        publicar_parquet_atomico(arquivo_tmp, arquivo)
    except Exception:
        if os.path.exists(arquivo_tmp):
            try:
                os.remove(arquivo_tmp)
            except OSError:
                pass
        raise

    # Só move os .txt válidos para 'processados' APÓS garantir a gravação do .parquet
    for caminho_txt in arquivos_validos:
        nome_arquivo = os.path.basename(caminho_txt)
        destino = os.path.join(pasta_processados, nome_arquivo)
        shutil.move(caminho_txt, destino)

    agora_str = hb.agora_local().strftime("%Y-%m-%d %H:%M:%S")
    print(f"[{agora_str}] Arquivos: {len(arquivos_validos)} | Novos: {df_novos.height} | Filtrados/Dup: {antes - depois} | Total (24h): {depois}", flush=True)


def executar_servico():
    while not hb.parada_solicitada():
        try:
            # Nunca manter a trava de estado durante o processamento.
            with hb.trava(".processamento.lock"):
                processar_ciclo()
            with hb.trava():
                # Só sinaliza após concluir o ciclo, inclusive quando não há TXT.
                hb.atualizar(hb.processador)
        except OSError as exc:
            print(f"[ERRO] Falha de I/O no ciclo ETL ({exc}). Nova tentativa no próximo ciclo.", flush=True)
        hb.aguardar(1)


if __name__ == "__main__":
    hb.registrar_sinais_encerramento()
    print(f"[INIT] Pasta de Dados: {pasta_dados} | Fuso: {hb.descricao_fuso()}", flush=True) # Confirma pasta e fuso nos logs
    print(f"Monitorando arquivos .txt em: {pasta_entrada}", flush=True)
    print(f"Retenção configurada: últimas {HORAS_RETENCAO} horas", flush=True)
    print("Pressione Ctrl + C para encerrar...", flush=True)
    try:
        executar_servico()
    except KeyboardInterrupt:
        pass
    finally:
        hb.encerrar(hb.processador)
