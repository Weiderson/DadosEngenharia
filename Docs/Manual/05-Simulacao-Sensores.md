[← Central de manuais](README.md) · [Guia 01 · Arquitetura](01-Arquitetura.md) · [Guia 04 · Docker e Deploy](04-Deploy.md)

> *Guia 05 / 07 · Simulação de sensores e enriquecimento*

# Simulação dos sensores

Ajuste o ritmo e o ponto de partida de cada curva no arquivo `Scripts_ETL/sensores.json`.

## Como a leitura chega ao gráfico

O coletor Python usa NumPy para simular as medições. A cada dois segundos, sorteia três dos cinco sensores e grava um TXT. O ETL usa Polars para relacionar os dados e remover duplicatas. O NumPy calcula o desvio antes da gravação no Parquet. A API entrega os registros ao Angular, que usa Chart.js para desenhar até 30 leituras da combinação de equipamento e sensor escolhida.

O contador de ciclos avança para todos os sensores, mesmo para os que ficaram fora do sorteio. Por isso, 30 leituras podem cobrir mais de um minuto. O gráfico do painel espaça as amostras igualmente. Confira os horários para identificar pausas.

## Parâmetros da demonstração

Os números abaixo são fictícios. Para reproduzir um equipamento real, compare medições de campo, unidades, cadência de amostragem e relações entre grandezas. O período estimado considera ciclos de dois segundos.

| Equipamento | Sensor | Unidade | Base | Amplitude | Ruído | rad/ciclo | Fase | Período |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Forno 01 | Termopar Superior (TT-01) | °C | 1465,0 | 35,0 | 1,8 | 0,15 | 0° | 83,8 s |
| Forno 01 | Manômetro Câmara (PT-01) | bar | 1,45 | 0,25 | 0,03 | 0,45 | 45° | 27,9 s |
| Forno 02 | Termopar Porta (TT-02) | °C | 1425,0 | 30,0 | 1,5 | 0,22 | 90° | 57,1 s |
| Compressor Principal | Medidor Vazão (FT-01) | m³/h | 128,0 | 12,0 | 0,9 | 0,3 | 120° | 41,9 s |
| Linha de Envase | Analisador Energia (ET-01) | kW | 365,0 | 35,0 | 2,5 | 0,25 | 180° | 50,3 s |

O coletor lê [sensores.json](../../Scripts_ETL/sensores.json) na inicialização. Esta tabela registra a configuração de referência de 18/12/2026.

## O que muda a forma da curva

```text
ângulo = ciclo × frequência + fase × π / 180
valor = base + amplitude × seno(ângulo) + ruído aleatório
```

**Base** é o centro da oscilação. **Amplitude** é a distância entre esse centro e um extremo da onda sem ruído. O campo `ruido` define o desvio padrão da variação aleatória de média zero. Uma leitura pode ultrapassar a faixa da onda.

**Frequência angular** indica quantos radianos a onda avança por ciclo. Aumentar `frequencia_rad_por_ciclo` encurta o período da onda. **Fase** desloca o início da curva. O NumPy converte `fase_graus` com `np.deg2rad`.

Antes, todos avançavam 0,35 radiano por ciclo com a mesma fase. Agora o TT-01 completa uma oscilação em aproximadamente 84 segundos e o TT-02 em 57 segundos. O primeiro TXT usa o ciclo 1. Parar pelo painel pausa o contador e reiniciar o Python o reinicia.

## Comparativo das curvas dos dois termopares

O gráfico abaixo compara 120 segundos de simulação (sem ruído nem sorteio) com os parâmetros padrão de `Scripts_ETL/sensores.json`: **TT-01** (`Forno 01`, azul) e **TT-02** (`Forno 02`, verde). Na cópia HTML offline local (`Docs/HTML/Manual/05-Simulacao-Sensores.html`), os controles interativos permitem ajustar frequência e fase do TT-02 e ver a curva redesenhada na hora.

![Temperatura dos dois fornos ao longo de 120 segundos](assets/diagramas/05-simulacao-curvas-fornos.svg)

## Como alterar e conferir

1. Pare a simulação no painel e encerre o terminal Python com Ctrl+C. Se você iniciou o projeto pelo gerenciador, ele encerra o coletor e o ETL juntos.
2. Abra `Scripts_ETL/sensores.json`. Para experimentar, mude a frequência do TT-02 de `0.22` para `0.30`. Use ponto decimal no JSON. Mantenha a fase em 90 graus e salve em UTF-8.
3. Na raiz do projeto, execute o comando abaixo. Se o painel estiver fechado, execute o segundo comando em outro terminal.

```text
.\Scripts_ETL\iniciar.ps1 -UsarPythonLocal
```

```powershell
.\iniciar-app.ps1
```

O primeiro comando usa o Python local com NumPy e Polars já instalados. Para preparar o ambiente virtual, execute o primeiro comando sem `-UsarPythonLocal`.

Abra o [painel local](http://127.0.0.1:63905), aguarde os dois serviços online e inicie a simulação. Selecione Forno 02 e confira os horários novos. O período esperado cai para cerca de 42 segundos. As leituras antigas permanecem até saírem da janela. Para desfazer, restaure `0.22` e reinicie os scripts Python.

**Se o coletor não iniciar**, consulte o terminal. Mantenha pelo menos três sensores, pares únicos de equipamento e sensor, frequência positiva, amplitude e ruído não negativos. Evite aspas, ponto e vírgula e quebras de linha nos nomes. Para publicar o coletor, inclua o JSON e `heartbeat.py` ao lado do script.

## Do simulador à API de campo

O JSON é um formato de dados. Hoje o coletor lê o cadastro e os parâmetros do arquivo local `sensores.json` e usa o NumPy para gerar os valores. A integração com uma API de campo é uma possibilidade futura.

**Cadastro dos sensores.** Uma API ou um banco de dados poderia fornecer equipamento, identificação do sensor, unidade, tag e intervalo de aquisição. O coletor ainda poderia simular as leituras se recebesse também os parâmetros da onda.

**Medições reais.** Uma API industrial poderia entregar o valor observado e o horário da medição. Nesse caso, o coletor usaria o valor recebido diretamente, sem aplicar seno ou ruído. Exemplo de resposta fictícia para uma leitura do forno:

```json
{
  "equipamento": "Forno 01",
  "sensor": "TT-01",
  "grandeza": "Temperatura",
  "unidade": "°C",
  "valor": 1468.52,
  "dataHora": "2026-12-18T16:30:00-03:00"
}
```

**Como aproveitar o ETL atual.** O coletor validaria os campos e a unidade, converteria o horário para o fuso usado pelo ETL e associaria a tag TT-01 ao nome já cadastrado. Assim, a leitura continuaria na mesma série do painel. Para um ETL configurado em UTC−03:00, o TXT ficaria assim:

```text
DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor
2026-12-18 16:30:00;Forno 01;Termopar Superior (TT-01);Temperatura;°C;1468.52
```

O coletor publicaria o TXT completo na pasta `entrada`. Mantido esse formato, o ETL, o Parquet, a API .NET e o painel Angular poderiam continuar funcionando. Se o mesmo sensor enviar várias leituras por segundo, será preciso ajustar a precisão do horário e a deduplicação para evitar perda de medições.

## Simulação de sensores — do JSON ao gráfico

O arquivo `sensores.json` contém os parâmetros de referência utilizados pelo simulador para reproduzir o comportamento de equipamentos industriais.

### 1. Configuração dos sensores

Exemplo didático no formato real (array JSON na raiz, conforme `Scripts_ETL/sensores.json`).

```text
[
  {
    "equipamento": "EQ-01",
    "sensor": "TT-01",
    "grandeza": "Temperatura",
    "unidade": "°C",
    "base": 80,
    "amplitude": 5,
    "frequencia_rad_por_ciclo": 0.35,
    "fase_graus": 30,
    "ruido": 0.5
  }
]
```

| Parâmetro | Finalidade |
| --- | --- |
| base | Valor central da medição. |
| amplitude | Intensidade da oscilação. |
| frequencia_rad_por_ciclo | Velocidade angular por ciclo. |
| fase_graus | Ângulo inicial da curva. |
| ruido | Desvio padrão da variação aleatória. |

### 2. Leitura do arquivo JSON

O módulo `json` do Python transforma o conteúdo do arquivo em estruturas nativas manipuladas pelo script.

```python
import json
import numpy as np
from pathlib import Path

arquivo = Path(__file__).with_name("sensores.json")

with open(arquivo, "r", encoding="utf-8-sig") as f:
    sensores = json.load(f)
```

### 3. Extração dos campos

```python
for sensor in sensores:
    equipamento = sensor["equipamento"]
    identificador = sensor["sensor"]
    base = sensor["base"]
    amplitude = sensor["amplitude"]
    frequencia = sensor["frequencia_rad_por_ciclo"]
    fase = sensor["fase_graus"]
    ruido = sensor["ruido"]
```

Cada equipamento pode possuir parâmetros próprios, permitindo gerar curvas independentes.

### 4. NumPy e geração das medições

NumPy (*Numerical Python*) é a biblioteca usada para cálculos trigonométricos e operações numéricas vetorizadas.

```python
def gerar_medicao(sensor, ciclo):

    base = sensor["base"]
    amplitude = sensor["amplitude"]
    frequencia = sensor["frequencia_rad_por_ciclo"]

    fase = np.deg2rad(sensor["fase_graus"])
    angulo = frequencia * ciclo + fase

    oscilacao = amplitude * np.sin(angulo)
    ruido = np.random.normal(0, sensor["ruido"])

    valor = base + oscilacao + ruido

    return round(float(valor), 2)
```

**Fórmula matemática**

```text
Valor = Base + Amplitude × seno(Ângulo) + Ruído
```

Para uma base de 80 °C e amplitude de 5 °C, a curva oscila entre 75 °C e 85 °C antes da aplicação do ruído. A variação aleatória pode ultrapassar esses limites.

O número do ciclo deve avançar a cada rodada para produzir a evolução temporal da curva.

### 5. Transformação com Polars e NumPy

O campo `base` de `sensores.json` é o centro da oscilação simulada. Ele serve como referência fixa, sem adicionar a senoide nem o ruído do coletor. O desvio mede a diferença com sinal na unidade da leitura. Não é uma porcentagem nem o desvio padrão do ruído.

1. Para cada lote de TXT, o ETL lê o catálogo ao lado de `processar_dados_campo.py`. Mantenha o mesmo catálogo disponível para o coletor e o ETL.
2. O Polars faz uma junção à esquerda por `Equipamento` e `Sensor`. A medição permanece mesmo sem correspondência. Uma chave repetida no catálogo é ambígua e não multiplica as linhas.
3. Para uma chave única, com unidade coincidente e base numérica finita, o ETL grava a base em `ValorReferencia`. Zero é uma referência válida.
4. O NumPy subtrai os vetores de medições e referências. O Parquet recebe duas colunas Float64 anuláveis. O ETL preserva `Valor` e não arredonda novamente o resultado.

```python
ValorReferencia = base
DesvioReferencia = Valor − ValorReferencia

desvios = np.subtract(dados["Valor"].to_numpy(), dados["ValorReferencia"].to_numpy())
```

Exemplos de cálculo com bases do catálogo. As leituras são ilustrativas e os resultados estão formatados para exibição.

| Equipamento e sensor | Unidade | Valor | ValorReferencia | DesvioReferencia |
| --- | --- | --- | --- | --- |
| Forno 01 · Termopar Superior (TT-01) | °C | 1.467,50 | 1.465,00 | +2,50 |
| Forno 01 · Manômetro Câmara (PT-01) | bar | 1,32 | 1,45 | −0,13 |
| Forno 02 · Termopar Porta (TT-02) | °C | 1.425,00 | 1.425,00 | 0,00 |
| Sensor não cadastrado | °C | 80,20 | null | null |

**Referência ausente.** Se o catálogo não puder ser lido, o ETL registra um aviso e processa o lote. Uma referência ausente, duplicada, inválida ou com outra unidade deixa as duas colunas nulas. Se apenas o valor medido estiver ausente, o desvio fica nulo.

**Histórico.** No próximo lote, o Polars combina as colunas por nome. As linhas antigas sem referência recebem nulos nas colunas ausentes. Alterar o catálogo afeta apenas novos lotes. O ETL mantém a primeira leitura por horário, equipamento e sensor dentro da janela de 24 horas e publica o Parquet por substituição atômica.

**Quarentena de entradas inválidas.** TXT vazios, sem linhas de dados, com colunas obrigatórias ausentes ou com `DataHora` inválida são isolados em `Dados/quarentena/` com registro em log, sem interromper o processamento dos TXT válidos do mesmo lote nem derrubar o ETL.

**Conferência.** Execute `python tests/teste_enriquecimento.py`, `python tests/teste_concorrencia_parquet.py` e `python tests/teste_painel_otimizado.py` na raiz com NumPy e Polars instalados. A API expõe os nove campos (`valorReferencia` e `desvioReferencia` anuláveis, compatíveis com Parquet antigo) tanto em `GET /api/registrosparquet` quanto na consulta otimizada `GET /api/registrosparquet/painel`. O gráfico exibe a medição original e a linha tracejada de referência nominal em formato `pt-BR`.

### 6. Geração do gráfico com Chart.js

O Angular recebe os registros da API .NET e utiliza a biblioteca Chart.js para apresentar as medições.

- **Eixo X** — horário da medição.
- **Eixo Y** — valor medido.
- **Equipamento e sensor** — identificação da curva.
- **Janela de visualização** — últimas 30 leituras.

A própria coluna de valor fornece os dados necessários para construir o gráfico. A configuração do JSON influencia indiretamente o formato da curva.

### 7. Fluxo atual de processamento

1. Leitura dos parâmetros em `Scripts_ETL/sensores.json`.
2. Geração das medições simuladas pelo Python e NumPy.
3. Gravação dos arquivos TXT pelo coletor.
4. Extração do TXT, associação com o catálogo por Polars e cálculo do desvio por NumPy.
5. Armazenamento em Parquet.
6. Consulta dos registros pela API .NET.
7. Atualização do dashboard Angular e dos gráficos.

### 8. Arquitetura proposta com AWS Lambda

A função Lambda representará uma API externa de equipamentos industriais. O coletor poderá solicitar medições simuladas por HTTPS e receber respostas em JSON.

Essa integração permitirá demonstrar o consumo de serviços externos e uma arquitetura serverless.

| Componente | Ambiente previsto |
| --- | --- |
| Simulador de sensores | AWS Lambda |
| Configuração sensores.json | Lambda e simulador local |
| Coletor Python | EC2 |
| Processador ETL | EC2 |
| Arquivos TXT e Parquet | EC2 |
| API .NET | EC2 |
| Angular e Chart.js | EC2 |
| Heartbeats | EC2 |

### 9. Exemplo de resposta da Lambda

```json
{
  "equipamento": "EQ-01",
  "sensor": "TT-01",
  "valor": 83.45,
  "unidade": "°C",
  "dataHora": "2026-12-21T11:00:00Z"
}
```

### 10. Configuração planejada da função

| Propriedade | Configuração |
| --- | --- |
| Nome | dadosengenharia-sensores |
| Região | Configurável conforme a conta AWS |
| Runtime | Python 3.13 |
| Arquitetura | x86_64 |
| Autenticação | AWS_IAM |
| Invocação | BUFFERED |
| CORS | Desabilitado |
| VPC | Desabilitada |
| Execução durável | Desabilitada |

### 11. Segurança e autenticação IAM

O perfil de execução IAM fornece credenciais temporárias para que a função acesse serviços autorizados da AWS.

O perfil do Lambda e a identidade utilizada pelo coletor possuem responsabilidades diferentes.

- O perfil da Lambda permite executar operações autorizadas, como registrar logs no CloudWatch.
- A identidade do coletor deve possuir permissões específicas para invocar a URL da função.
- As requisições protegidas por AWS_IAM precisam ser assinadas.
- As credenciais não devem ser incluídas no Angular nem armazenadas no código-fonte.

### 12. Funcionamento local e em nuvem

| Modo | Origem das medições |
| --- | --- |
| Local | Simulador Python existente. |
| AWS | Função Lambda consumida pelo coletor. |
| Industrial futuro | API dos equipamentos reais. |

Preservar o funcionamento local permitirá que qualquer desenvolvedor execute o projeto sem depender de uma conta AWS.

### 13. Cuidados na implementação serverless

- Definir como calcular o ciclo da simulação a partir do tempo ou de um identificador fornecido pelo coletor.
- Evitar depender de variáveis globais persistentes entre invocações da Lambda.
- Empacotar o NumPy para o ambiente Linux compatível com o runtime ou avaliar o módulo math do Python.
- Tratar indisponibilidade, timeout e respostas inválidas.
- Distinguir falhas da API externa de falhas dos processos locais monitorados pelos heartbeats.
- Controlar a frequência das requisições e acompanhar o consumo de recursos da AWS.

### 14. Plano de atualização do Python

Manter inicialmente o Python 3.13 no projeto e no Lambda. Planejar a migração para o Python 3.15 em uma etapa própria.

1. Criar ambiente virtual separado com Python 3.15.
2. Validar as versões de NumPy e Polars.
3. Executar testes de coleta, ETL e geração de Parquet.
4. Comparar resultados e comportamento dos gráficos.
5. Validar a imagem Docker e as dependências da Lambda.
6. Preparar procedimento de reversão para Python 3.13.

### 15. Evolução futura

Uma segunda função Lambda poderá processar relatórios a partir de arquivos Parquet enviados ao Amazon S3, com possibilidade de integração ao SNS, Glue e Athena.

> **Estado da implementação:** a simulação em execução local roda integralmente em `Scripts_ETL/coletor_dados.py`, sem depender da AWS. A integração com simulador remoto em AWS Lambda permanece planejada para etapa futura; os trechos de código deste capítulo servem como referência arquitetural e devem ser validados com o código-fonte vigente antes de qualquer implementação.

## Valor de referência e desvio no gráfico

O valor de referência nominal de cada sensor é definido pelo parâmetro `base` do arquivo `sensores.json`.

Durante a transformação do ETL, o Polars associa a medição ao equipamento e ao sensor correspondentes. O NumPy calcula o desvio por meio da função `np.subtract()`.

```text
DesvioReferencia = Valor - ValorReferencia
```

### Exemplos de medições

| Sensor | Medição | Referência | Desvio |
| --- | --- | --- | --- |
| TT-01 | 1.451,72 °C | 1.465,00 °C | -13,28 °C |
| TT-02 | 1.428,02 °C | 1.425,00 °C | +3,02 °C |
| ET-01 | 376,73 kW | 365,00 kW | +11,73 kW |

### Comportamento do gráfico

- Linha azul: medição do sensor ao longo do tempo (interrompida sem cair para zero se a medição for nula).
- Linha laranja tracejada: referência nominal (`spanGaps: false`).
- Desvio: diferença entre a medição e a referência (com sinal `+`/`-`, e `0,00` sem sinal).
- A referência permanece fixa enquanto o valor nominal do sensor não mudar.
- Ao selecionar outro sensor, sua referência e sua unidade são apresentadas.
- Referências ausentes e medições nulas são exibidas como `—` e não são substituídas por zero; referência zero (`0,00`) é preservada.
- Os indicadores, cards, tabela, eixo Y e tooltip são formatados em `pt-BR` com duas casas decimais, preservando a precisão armazenada.

### Integração entre as camadas

`sensores.json` → `Polars` e `NumPy` → `dados_campo.parquet` → modelo `RegistrosParquet` → API `.NET` → `Angular` e `Chart.js`.

O Angular apresenta os valores calculados pelo ETL, sem repetir o cálculo do desvio.

### Evolução futura

Poderão ser adicionados limites inferior e superior de tolerância, quando definidos pela engenharia do processo. O valor nominal não representa, por si só, um limite de qualidade.
