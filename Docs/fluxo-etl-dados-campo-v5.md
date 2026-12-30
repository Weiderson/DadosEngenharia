[← Central de manuais](Manual/README.md)

# Arquitetura Completa de Ingestão: ETL (`.txt` → `.parquet`)

Guia consolidado (v5) do **DadosEngenharia**: estrutura de diretórios, simulação de medidores, retenção deslizante de 24 h com Polars e gravação atômica para o backend C#.

> **Documento histórico (v5 inicial):** os trechos de código abaixo registram o desenho anterior à introdução de `sensores.json`, enriquecimento Polars + NumPy, travas independentes, quarentena e retomada automática. Para a documentação vigente, consulte [01 · Arquitetura](Manual/01-Arquitetura.md) e [05 · Simulação dos sensores](Manual/05-Simulacao-Sensores.md).

## 1. Conceito Arquitetural: ETL vs. ELT

O pipeline construído em Python caracteriza um **ETL (Extract, Transform, Load)** tradicional. O fator determinante não é qual aplicação consome os dados no final, mas **quando a limpeza, filtragem temporal, deduplicação e tipagem acontecem** antes da gravação no destino.

> **Papel do backend (`DadosEngenharia.Server`):** quando a API C# lê `dados_campo.parquet`, todo o ciclo de ETL já foi concluído. A aplicação web atua na camada de consumo, lendo uma base leve (últimas 24 h), ordenada e tipada.

```mermaid
flowchart TD
    A["1. Extract<br/>Lê .txt novos em Dados/entrada/ e histórico do .parquet"] --> B["2. Transform<br/>Polars + NumPy: referência, desvio, retenção 24h, deduplicação e Id"]
    B --> C["3. Load<br/>Grava atomicamente o .parquet e move .txt para processados/"]
    C --> D["4. Consumo Web<br/>DadosEngenharia.Server serve o Parquet para a API e o painel"]
```

Consulte detalhes da [transformação atual em 05 · Simulação dos sensores](Manual/05-Simulacao-Sensores.md).

## 2. Estrutura de Pastas da Solução

Organizando `scripts_etl` e `DadosEngenharia.Server` como pastas irmãs na raiz da solução, os caminhos relativos funcionam automaticamente. **Não é necessário criar manualmente** as pastas `Dados`, `entrada` ou `processados` — ambos os scripts Python criam toda a hierarquia automaticamente na primeira execução via `os.makedirs(..., exist_ok=True)`.

**Arquivo `Árvore de Diretórios da Solução`**

```text
DadosEngenharia/                        <-- Pasta raiz do repositório / solução
│
├── DadosEngenharia.sln                 <-- Arquivo da solução do Visual Studio
├── .gitignore                          <-- Ignorar dados dinâmicos e .venv
│
├── docs/                               <-- Documentação técnica (este arquivo HTML)
│   └── fluxo-etl-dados-campo-v5.html
│
├── scripts_etl/                        <-- Scripts Python (um nível abaixo da raiz)
│   ├── .venv/                          <-- Ambiente virtual Python (polars, numpy)
│   ├── simular_medidores_txt.py        <-- Simula os medidores gravando .txt
│   └── processar_dados_campo.py        <-- Pipeline ETL (.txt -> .parquet com retenção 24h)
│
├── DadosEngenharia.Server/             <-- Projeto Backend ASP.NET Core (.NET)
│   ├── Dados/                          <-- Criada automaticamente pelos scripts
│   │   ├── entrada/                    <-- Chegam os .txt novos dos medidores
│   │   ├── processados/                <-- Vão os .txt já lidos (backup histórico)
│   │   └── dados_campo.parquet         <-- Janela rápida das últimas 24h para o C#
│   │
│   ├── Controllers/
│   ├── Models/
│   └── Program.cs
│
└── DadosEngenharia.Client/             <-- Projeto Frontend (se houver)
```

### Configuração Recomendada do `.gitignore`

Evita que arquivos dinâmicos gerados a cada 5 segundos sujem o histórico do repositório Git:

**Arquivo `.gitignore`**

```text
# Python
scripts_etl/.venv/
__pycache__/

# Ignora todos os dados gerados dinamicamente pelo ETL
DadosEngenharia.Server/Dados/**/*

# Mantém a estrutura das pastas vazias no Git (opcional, crie arquivos .gitkeep vazios)
!DadosEngenharia.Server/Dados/entrada/.gitkeep
!DadosEngenharia.Server/Dados/processados/.gitkeep
```

## 3. Arquitetura de Gravação Atômica e Retenção Deslizante (24h)

Para garantir máxima performance e zero bloqueios de arquivo entre Python e C#, o pipeline combina duas técnicas:

- **Janela deslizante de 24 horas (`timedelta(hours=24)`):** O Polars descarta registros mais antigos que 24h a cada ciclo. Com leituras a cada 5 segundos, o arquivo estabiliza em torno de **~51.840 linhas (< 1 MB)**, impedindo que o arquivo cresça infinitamente. Os dados históricos continuam salvos nos arquivos originais dentro de `Dados/processados/`.
- **Gravação atômica (`.tmp.parquet` → `os.replace`):** O Python escreve os bytes no arquivo temporário e só troca a referência do arquivo oficial em menos de 1 milissegundo, evitando que o `DadosEngenharia.Server` leia arquivos pela metade ou receba `IOException`.

![Diagrama da gravação atômica entre Python e C#](Manual/assets/diagramas/fluxo-etl-gravacao-atomica-v5.svg)

## 4. Scripts Prontos para Execução

Para testar o ambiente completo localmente, execute os dois scripts abaixo em terminais separados dentro da pasta `scripts_etl/`.

### A. Exemplo de Conteúdo Gerado em `Dados/entrada/*.txt`

**Arquivo `medidores_20261211_090800.txt`**

```text
DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor
2026-12-11 09:08:00;Forno 01;Termopar Superior (TT-01);Temperatura;°C;1468.45
2026-12-11 09:08:00;Forno 01;Manômetro Câmara (PT-01);Pressão;bar;1.48
2026-12-11 09:08:00;Forno 02;Termopar Porta (TT-02);Temperatura;°C;1427.10
2026-12-11 09:08:05;Compressor Principal;Medidor Vazão (FT-01);Vazão;m³/h;129.30
2026-12-11 09:08:05;Linha de Envase;Analisador Energia (ET-01);Potência;kW;368.90
2026-12-11 09:08:05;Forno 01;Termopar Superior (TT-01);Temperatura;°C;1468.45
```

### B. Script 1 — Simulador de Medidores (`simular_medidores_txt.py`)

Gera arquivos `.txt` a cada 5 segundos na pasta `Dados/entrada/` usando ondas senoidais (NumPy) e simulando 30% de chance de linhas duplicadas:

**Arquivo `scripts_etl/simular_medidores_txt.py`**

```python
import os
import time
import random
from datetime import datetime
import numpy as np

# Aponta para a pasta Dados/entrada dentro de DadosEngenharia.Server
# (Cria automaticamente Dados/ e Dados/entrada/ se não existirem)
pasta_script = os.path.dirname(os.path.abspath(__file__))
pasta_entrada = os.path.abspath(
    os.path.join(pasta_script, "..", "DadosEngenharia.Server", "Dados", "entrada")
)
os.makedirs(pasta_entrada, exist_ok=True)

# Catálogo de sensores industriais
catalogo_sensores = [
    ("Forno 01", "Termopar Superior (TT-01)", "Temperatura", "°C", 1465.0, 35.0, 1.8),
    ("Forno 01", "Manômetro Câmara (PT-01)", "Pressão", "bar", 1.45, 0.25, 0.03),
    ("Forno 02", "Termopar Porta (TT-02)", "Temperatura", "°C", 1425.0, 30.0, 1.5),
    ("Compressor Principal", "Medidor Vazão (FT-01)", "Vazão", "m³/h", 128.0, 12.0, 0.9),
    ("Linha de Envase", "Analisador Energia (ET-01)", "Potência", "kW", 365.0, 35.0, 2.5),
]

passo = 0

def gerar_arquivo_txt():
    global passo
    passo += 1

    agora = datetime.now().replace(microsecond=0)
    timestamp_arquivo = agora.strftime("%Y%m%d_%H%M%S")
    data_hora_str = agora.strftime("%Y-%m-%d %H:%M:%S")

    amostras = random.sample(catalogo_sensores, k=3)
    angulo = passo * 0.35

    linhas_csv = ["DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor"]

    for equipamento, sensor, grandeza, unidade, base, amplitude, ruido in amostras:
        valor_curva = base + amplitude * np.sin(angulo) + np.random.normal(0, ruido)
        valor_formatado = round(float(valor_curva), 2)
        linhas_csv.append(
            f"{data_hora_str};{equipamento};{sensor};{grandeza};{unidade};{valor_formatado}"
        )

    # Simula 30% de chance de falha de rede/buffer enviando linhas duplicadas
    if random.random() < 0.3 and len(linhas_csv) > 2:
        linhas_csv.append(linhas_csv[1])
        linhas_csv.append(linhas_csv[2])

    nome_final = f"medidores_{timestamp_arquivo}.txt"
    caminho_final = os.path.join(pasta_entrada, nome_final)
    caminho_tmp = os.path.join(pasta_entrada, f"{nome_final}.tmp")

    # Grava no .tmp e renomeia para .txt para simular fechamento atômico do equipamento
    with open(caminho_tmp, "w", encoding="utf-8") as f:
        f.write("\n".join(linhas_csv) + "\n")

    os.replace(caminho_tmp, caminho_final)
    print(f"[{data_hora_str}] Gerado: {nome_final} ({len(linhas_csv) - 1} registros)")

if __name__ == "__main__":
    print(f"Simulador de medidores (.txt) gravando em: {pasta_entrada}")
    print("Pressione Ctrl + C para parar...")
    while True:
        try:
            gerar_arquivo_txt()
            time.sleep(5)
        except KeyboardInterrupt:
            print("\nSimulador de medidores encerrado.")
            break
```

### C. Script 2 — Processador ETL com Retenção de 24h (`processar_dados_campo.py`)

Monitora a pasta `Dados/entrada/`, ignora arquivos modificados nos últimos 2 segundos, filtra apenas as últimas `HORAS_RETENCAO = 24`, remove duplicatas, atualiza `dados_campo.parquet` atomicamente e arquiva os `.txt` lidos em `Dados/processados/`:

**Arquivo `scripts_etl/processar_dados_campo.py`**

```python
import os
import time
import glob
import shutil
from datetime import datetime, timedelta
import polars as pl

# Caminhos integrados com o projeto DadosEngenharia.Server
# (Cria automaticamente Dados/, Dados/entrada/ e Dados/processados/ se não existirem)
pasta_script = os.path.dirname(os.path.abspath(__file__))
pasta_dados = os.path.abspath(os.path.join(pasta_script, "..", "DadosEngenharia.Server", "Dados"))

pasta_entrada = os.path.join(pasta_dados, "entrada")
pasta_processados = os.path.join(pasta_dados, "processados")
os.makedirs(pasta_entrada, exist_ok=True)
os.makedirs(pasta_processados, exist_ok=True)

arquivo = os.path.join(pasta_dados, "dados_campo.parquet")
arquivo_tmp = os.path.join(pasta_dados, "dados_campo.tmp.parquet")

# Janela de retenção no Parquet (mantém o arquivo leve e rápido para o C#)
HORAS_RETENCAO = 24

def processar_ciclo():
    # =========================================================================
    # 1. EXTRACT (Extração de .txt reais + Histórico)
    # =========================================================================
    if os.path.exists(arquivo):
        df_atual = pl.read_parquet(arquivo).drop("Id")
    else:
        df_atual = pl.DataFrame()

    # Busca apenas arquivos .txt que não foram modificados nos últimos 2s
    # (evita ler arquivo enquanto o medidor ainda está gravando no disco)
    agora_ts = time.time()
    arquivos_prontos = [
        f for f in glob.glob(os.path.join(pasta_entrada, "*.txt"))
        if (agora_ts - os.path.getmtime(f)) > 2.0
    ]

    if not arquivos_prontos:
        return  # Nenhum arquivo novo pronto neste ciclo

    lista_dfs = []
    for caminho_txt in arquivos_prontos:
        df_temp = pl.read_csv(
            caminho_txt,
            separator=";",
            has_header=True,
            ignore_errors=True
        )
        lista_dfs.append(df_temp)

    df_novos_brutos = pl.concat(lista_dfs) if lista_dfs else pl.DataFrame()

    if df_novos_brutos.is_empty():
        return

    # =========================================================================
    # 2. TRANSFORM (Limpeza, Tipagem, Retenção 24h e Deduplicação com Polars)
    # =========================================================================
    # Padroniza tipos e converte string de DataHora para Datetime("ms") esperado pelo C#
    df_novos = df_novos_brutos.with_columns([
        pl.col("DataHora").str.to_datetime("%Y-%m-%d %H:%M:%S").cast(pl.Datetime("ms")),
        pl.col("Equipamento").cast(pl.String),
        pl.col("Sensor").cast(pl.String),
        pl.col("Grandeza").cast(pl.String),
        pl.col("Unidade").cast(pl.String),
        pl.col("Valor").cast(pl.Float64),
    ])

    df_combinado = pl.concat([df_atual, df_novos]) if not df_atual.is_empty() else df_novos
    antes = df_combinado.height

    # Define o corte temporal (mantém apenas as últimas 24 horas)
    limite_retencao = datetime.now() - timedelta(hours=HORAS_RETENCAO)

    # Filtra janela de 24h, remove duplicatas, ordena e recria Id sequencial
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
    df_combinado.write_parquet(arquivo_tmp)
    os.replace(arquivo_tmp, arquivo)

    # Só move os .txt para 'processados' APÓS garantir a gravação do .parquet
    for caminho_txt in arquivos_prontos:
        nome_arquivo = os.path.basename(caminho_txt)
        destino = os.path.join(pasta_processados, nome_arquivo)
        shutil.move(caminho_txt, destino)

    agora_str = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    print(f"[{agora_str}] Lidos: {len(arquivos_prontos)} arq | Novos: {df_novos.height} | Descartados (dup/expirados): {antes - depois} | Ativos (24h): {depois}")

if __name__ == "__main__":
    print(f"Monitorando arquivos .txt em: {pasta_entrada}")
    print(f"Janela de retenção ativa: últimas {HORAS_RETENCAO} horas")
    print("Pressione Ctrl + C para encerrar...")
    while True:
        try:
            processar_ciclo()
            time.sleep(5)
        except KeyboardInterrupt:
            print("\nMonitoramento encerrado.")
            break
```

## 5. Passo a Passo para Testar Localmente

1. **Terminal 1 (Produtor de Campo):** Acesse `scripts_etl/` e execute `python simular_medidores_txt.py`. As pastas `Dados/entrada/` serão criadas automaticamente e receberão um arquivo `.txt` a cada 5 segundos.
2. **Terminal 2 (Consumidor ETL):** Em outro terminal na pasta `scripts_etl/`, execute `python processar_dados_campo.py`. Ele criará `Dados/processados/`, manterá a janela deslizante de 24h em `Dados/dados_campo.parquet` e arquivará os `.txt` já lidos.
3. **Visual Studio (`DadosEngenharia.Server`):** Execute o projeto web para ler `Dados/dados_campo.parquet` em tempo real sem risco de bloqueio de arquivo ou crescimento descontrolado em disco.
