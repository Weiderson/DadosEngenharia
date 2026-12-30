[← Central de manuais](README.md) · [Planejamento](../Etapas-Desenvolvimento.md)

> *Auditoria Técnica Completa · Iniciada em 23 dez 2026 · Consolidada até 29 dez 2026 (Etapas 1 a 18.5)*

# Relatório de Auditoria Técnica

Avaliação ponta a ponta de arquitetura, SOLID, Clean Code, API .NET 10, Angular 22 + Chart.js, serviços Python (Polars/NumPy/Parquet), concorrência, segurança, desempenho, documentação e testes em ambiente isolado.

> **Resumo consolidado (Etapas 1 a 18.5 · 29/12/2026):** todos os 18 achados técnicos e de segurança da auditoria original (**A-01 a A-03**, **M-01 a M-07**, **B-01 a B-06**, **I-02** e **I-03**) foram corrigidos e validados, além da containerização Docker Linux e do pipeline GitHub Actions + SonarQube Cloud (**I-01**, com apenas GHCR e deploy na EC2 planejados para etapa futura). Após os PRs #20–#25 (`main` `56eb392`), o projeto registra **58/58 testes xUnit**, **38/38 testes Vitest**, **7/7 suítes Python**, sessão real Docker Linux de 300 s e **0 apontamentos abertos** no SonarQube Cloud (**100%** de cobertura no código novo e **81,5%** geral).

| Categoria | Abertos / Total | Situação consolidada |
| --- | :---: | --- |
| Crítico | **0 / 0** | Nenhum achado crítico identificado |
| Alto (`A-01`..`A-03`) | **0 / 3** | Todos corrigidos (Etapas 1 e 5) |
| Médio (`M-01`..`M-07`) | **0 / 7** | Todos corrigidos (Etapas 1 a 4) |
| Baixo (`B-01`..`B-06`) | **0 / 6** | Todos corrigidos e validados em Windows + Linux (Etapas 3, 4.1 e 6) |
| Informativo (`I-01`..`I-03`) | **0 / 3** | `I-02` e `I-03` concluídos; `I-01` concluído em Docker + CI/Sonar (GHCR/EC2 planejados) |

## 1. Escopo, branch e ambiente medido

| Item | Valor verificado |
| --- | --- |
| Repositório / Branch | `DadosEngenharia` · branch `atualizacoes-v2` |
| Commit HEAD | `686016e` (*feat: implementar sincronizacao independente do ETL, controle de processos, testes de resiliencia e documentacao tecnica*) |
| Estado da árvore no início | 26 arquivos modificados (`M`) e 14 não rastreados (`??`), incluindo `MonitorSimulacao.cs`, `sobre.*`, `shell.ts`, `teste_enriquecimento.py`, `teste_https.py` e o artefato residual `DadosEngenharia.Server/Dados/simulacao.saldo`. |
| Sistema Operacional | Windows (`win32`) · PowerShell 5.1 |
| Runtime .NET | SDK `11.0.101` · Target `net10.0` · `Parquet.Net 6.1.0` · `Scalar.AspNetCore 2.18.7` |
| Runtime Python | `Python 3.13.17` · `NumPy 2.5.5` · `Polars 2.2.0` |
| Runtime Frontend | `Node.js v26.15.0` · `npm 12.2.3` · `Angular 22.3.x` · `Chart.js 4.6.3` · `Vitest 5.1.2` |
| Docker local | Docker Desktop `29.9.3` disponível, porém sem `Dockerfile`/`compose.yaml` versionados na branch. |

**Nota sobre a execução dos testes:** Todos os testes e benchmarks foram executados em diretórios temporários isolados (`DADOS_PASTA_BASE` / `Dados__PastaBase` exclusivos e portas loopback efêmeras), sem ler ou alterar `DadosEngenharia.Server/Dados` nem containers de terceiros.

## 2. Arquitetura, SOLID e Clean Code

A arquitetura demonstra com clareza o fluxo desacoplado de telemetria industrial (coletor → TXT → ETL Polars/NumPy → Parquet → API .NET → Angular) e o fluxo de controle autônomo via `MonitorSimulacao` (`BackgroundService` com cadência de 250 ms sob trava de arquivo). A separação de processos e travas independentes é coerente com o propósito da demonstração.

**Fluxo efetivamente implementado na branch atualizacoes-v2**

![Fluxo implementado na branch atualizacoes-v2](assets/diagramas/auditoria-v2-fluxo.svg)

| Princípio / Critério | Avaliação | Evidências principais |
| --- | --- | --- |
| **SRP** (Responsabilidade Única) | Parcial | **Bom:** `SimulacaoController` delega transições para `MonitorSimulacao`; Python separa `heartbeat.py`, `coletor_dados.py`, `processar_dados_campo.py` e `rodar_teste_local.py`; `Sobre` e `Shell` separados. **A melhorar:** `app.ts` (363 linhas) mistura HTTP/ETag, polling, cronômetro, formatação e ciclo de vida do Chart.js (M-07); `MonitorSimulacao.cs` mistura `BackgroundService`, I/O de disco e máquina de estados. |
| **OCP** (Aberto/Fechado) | Adequado | Catálogo `sensores.json` permite adicionar/alterar sensores sem editar código; evolução para 9 colunas no Parquet preservou compatibilidade com arquivos antigos via `diagonal_relaxed` e propriedades anuláveis em C#. |
| **LSP** (Substituição de Liskov) | Adequado | Não há hierarquias de herança frágeis. Apenas `RegistrosParquetController` herda `Controller` (com suporte a Views) desnecessariamente em vez de `ControllerBase` (B-04). |
| **ISP** (Segregação de Interfaces) | Pragmático | Sem interfaces artificiais desnecessárias; DTOs (`StatusSimulacao`, `RegistrosParquet`) são objetivos e enxutos. |
| **DIP** (Inversão de Dependência) | Parcial | `MonitorSimulacao` acopla-se diretamente a `File.*`, `DateTime.UtcNow` e `TravaDados.Adquirir` estático; `app.ts` acopla-se diretamente a `HttpClient` e `new Chart(...)`. Isso impediu testes unitários .NET da máquina de estados e forçou mock global de `chart.js` em `app.spec.ts`. |
| **DRY / Clean Code** | Parcial | Nomes em português claros e domínio consistente. Pontos de atenção: resolução de `Dados:PastaBase` repetida em 3 arquivos C# (`Program.cs:47`, `MonitorSimulacao.cs:9`, `RegistrosParquetController.cs:27`); `using` ocioso e tabs mistos em `RegistrosParquet.cs`; `timerRelogio: any` em `app.ts:40`; ausência de `try/except` no loop principal do ETL. |

## 3. Revisão da API .NET, Angular e Serviços Python

### API .NET 10 (`DadosEngenharia.Server`)

- `Program.cs`: redirecionamento HTTPS condicional em `Development` (linhas 24–36) bem resolvido, eliminando o aviso `Failed to determine the https port for redirect` (confirmado por `teste_https.py`). Scalar e OpenAPI restritos a `Development`. Falta compressão HTTP e autenticação/autorização real antes de expor em rede pública (A-03).
- `MonitorSimulacao.cs`: máquina de estados limpa (4 estados: `emExecucao`, `pausadaPorFalha`, `parada`, `concluida`), gravação atômica de `simulacao.ativa` e `simulacao.restante` via `.tmp` + `File.Move(..., true)`, preservação de frações de segundo em ticks (.NET 100 ns) e proteção contra relógio adiantado (`if (restante > Duracao) restante = Duracao`).
- `SimulacaoController.cs`: preserva contrato HTTP (`200`, `400` ao iniciar offline ou limpar ativo, `409` ao limpar com ETL ocupado). Limpa somente `dados_campo.parquet` e `*.txt` de `entrada`/`processados`, sem tocar travas nem heartbeats.
- `RegistrosParquetController.cs`: implementa ETag fraco (`W/"ticks-length"`) baseado no `SafeFileHandle` do arquivo efetivamente aberto, `Cache-Control: private, no-cache`, `304 Not Modified`, `404` e cancelamento `499` via `CancellationToken`. Contudo, desserializa o arquivo inteiro por requisição (M-02) e mantém `FileStream` aberto durante a leitura, colidindo com `os.replace()` no Windows (A-01).

### Frontend Angular 22 (`DadosEngenharia.client`)

- Uso consistente de Signals (`signal`, `computed`, `effect`, `viewChild`), lazy loading de `App` e `Sobre` com `useHash: true`, proteção contra sobreposição de requisições (`this.leitura`, `this.consultando`, controle por `this.versao`) e limpeza de timers/subscriptions em `ngOnDestroy()`.
- Pontos levantados: orçamento de `app.css` ultrapassado em 446 bytes (M-07), inconsistência de locale en-US vs pt-BR entre cards/tabela e indicadores/tooltip (M-04), `HttpClientModule` depreciado (B-02), `Chart.register(...registerables)` aumentando o chunk `app` para 237,47 kB (B-03), falta de timeout em `limparDados()` (B-06) e `jest-editor-support: "*"` gerando 6 vulnerabilidades moderadas (M-06).

### Serviços Python (`Scripts_ETL`)

- `coletor_dados.py`: validação rigorosa do `sensores.json` (mínimo 3 sensores, tipos finitos, rejeição de `bool` via `type(valor) not in (int, float)`, unicidade de `(equipamento, sensor)`, bloqueio de `;`, `"`, `\r`, `\n`). Geração via `base + amplitude * np.sin(ciclo * freq + np.deg2rad(fase)) + np.random.normal(0, ruido)` arredondada a 2 casas decimais. Publicação atômica `.tmp` → `os.replace` sob `.simulacao.lock`.
- `processar_dados_campo.py`: leitura com `infer_schema=False` (evita perda de zeros à esquerda como `"002"`), enriquecimento m:1 seguro com Polars e aritmética vetorizada com NumPy, janela deslizante de 24 h e deduplicação por `(DataHora, Equipamento, Sensor)`. Fragilidade crítica no tratamento de erros no loop principal: exceções de TXT inválido/vazio (M-01) ou `PermissionError` no Windows (A-01) derrubam o processo.
- `rodar_teste_local.py` / `controlar.ps1` / `iniciar.ps1`: isolamento de processos filhos com controle por arquivos em `.controle/` e proteção contra loop infinito de reinício quando `returncode != 0`.

## 4. Enriquecimento ETL (Polars + NumPy), Referência Zero/Nula e Parquet Legado

Validado via `tests/teste_enriquecimento.py` (aprovado em 1,39 s) e por script isolado `audit_verify.py` executando o pipeline completo **TXT → Polars/NumPy → Parquet → API .NET Real**.

| Cenário testado | Entrada / Catálogo | Saída JSON na API .NET | Status |
| --- | --- | --- | --- |
| Parquet legado puro (7 colunas) | Sem `ValorReferencia` nem `DesvioReferencia` no arquivo | HTTP `200` · `valor: 1450.25`, `valorReferencia: null`, `desvioReferencia: null` | Aprovado |
| Legado + lote novo (`diagonal_relaxed`) | Histórico antigo combinado com novo TXT | Linhas antigas preservam `null`; não recebem retroativamente o catálogo atual | Aprovado |
| Referência nominal positiva | TT-01 · `base: 1465.0` · `Valor: 1467.50` | `valor: 1467.5`, `valorReferencia: 1465`, `desvioReferencia: 2.5` | Aprovado |
| Referência zero (`base = 0`) | Z-01 · `base: 0.0` · leituras `0`, `-0.75`, `+1.25` | `valorReferencia: 0` em todos; desvios `0`, `-0.75`, `1.25` (zero nunca vira `null`) | Aprovado |
| Unidade incompatível | TT-01 cadastrado em `°C`, leitura em `bar` | `valor: 1470` preservado; `valorReferencia: null`, `desvioReferencia: null` | Aprovado |
| Chave ambígua / ausente / base inválida | Duplicata no catálogo, sensor não cadastrado, `base: null` ou `"erro"`, catálogo ausente | `validate="m:1"` impede multiplicação; leitura preservada com `null` em referência e desvio | Aprovado |
| `Valor` não numérico no TXT | `Valor: "invalido"` para sensor cadastrado (`base: 1465`) | `valor: null`, `valorReferencia: 1465`, `desvioReferencia: null` (sem `NaN` no Parquet) | Aprovado |
| TXT com `DataHora` corrompida ou 0 bytes | `"DATA_RUIM"` ou arquivo vazio em `entrada/` | Lança `InvalidOperationError` / `NoDataError` sem captura e encerra o ETL | Falhou (M-01) |

## 5. Validação do Chart.js e Página Sobre em Navegador Real

O bundle de produção compilado em pasta temporária foi servido com proxy para uma instância isolada de `DadosEngenharia.Server.dll` (porta efêmera, Parquet de teste contendo séries mista, zero, legada e nominal) e inspecionado em navegador real (desktop e mobile `390×844`):

| Verificação no navegador real | Evidência observada | Status |
| --- | --- | --- |
| Console e rede | 0 erros de console; todas as rotas e assets (`/`, JS/CSS, `/api/registrosparquet`, `/api/simulacao/status`, `/weiderson-perfil.webp`) retornaram HTTP `200`. | Aprovado |
| Série mista (legado + enriquecida) · `Forno 01 / TT-01` | Canvas `910×300`. Curva azul nos 10 pontos; linha laranja tracejada em `1.465` apenas nos 7 pontos enriquecidos (`spanGaps: false` confirmado). Hover recente: `Medição: 1.474,20 °C`, `Referência: 1.465,00 °C`, `Desvio: +9,20 °C`. Hover legado: `Referência: —`, `Desvio: —`. | Aprovado |
| Referência zero · `Bancada Zero / Z-01` | Troca por clique no card sincronizou `<select>` e classe `.selecionado`. Indicadores e tooltip exibiram `Referência nominal: 0,00 Pa` e `Desvio: -0,40 Pa`. | Aprovado |
| Referência nula · `Forno Legado / LEG-01` | Troca via `<select>` sincronizou card. Indicadores e tooltip exibiram `Medição: 805,00 °C`, `Referência: —`, `Desvio: —` (sem inventar linha zero). | Aprovado |
| Desvio zero exato · `Forno 02 / TT-02` | Indicadores e tooltip exibiram `Medição: 1.425,00 °C`, `Referência: 1.425,00 °C`, `Desvio: 0,00 °C` (sem sinal `+` nem `-`, via `signDisplay: 'exceptZero'`). | Aprovado |
| Consistência de locale na tela | Cards e tabela renderizaram `1,474.20 °C` (en-US), enquanto indicadores e tooltip renderizaram `1.474,20 °C` (pt-BR). | Ressalva (M-04) |
| Rota `/#/sobre` e mobile `390×844` | 2 fluxogramas íntegros, foto `weiderson-perfil.webp` carregada (`84×84`, HTTP 200), links com `rel="noopener noreferrer"`, `/scalar/v1` oculto em produção, sem overflow horizontal. No painel mobile (`285px` canvas), o final da legenda `... (TT-01) (°C)` encosta na borda direita (B-05). | Aprovado c/ ressalva |

## 6. Concorrência, Travas, Heartbeats, ETag e Retomada Automática

- **Independência das travas e deadlocks:** A ordem de aquisição é consistente — o ETL nunca segura `.processamento.lock` e `.simulacao.lock` ao mesmo tempo (libera processamento antes de atualizar `processador.online` sob `.simulacao.lock`); `LimparDados()` adquire `.simulacao.lock` e tenta `.processamento.lock` de modo não-bloqueante (`TentarBloquearProcessamento()`), retornando HTTP `409` imediatamente quando o ETL está ocupado. Sem condição de deadlock circular.
- **Heartbeats e retomada sem navegador:** `teste_sincronizacao.py` passou integralmente (15,40 s). Na verificação da máquina de estados com o contrato de 9 campos (38,78 s), confirmou-se pausa após 20 s de travamento do ETL com coletor online (< 1,6 s), HTTP `409` na limpeza, retomada automática sem navegador, congelamento de `290 s` em falha dupla, permanência em pausa com retorno parcial, cancelamento de retomada por parada manual ou limpeza aceita, e conclusão em `0` sem auto-reinício.
- **Bug de concorrência Windows (A-01):** Sob leitura concorrente da API durante substituição do Parquet, **22 de 40** chamadas a `os.replace()` falharam no Windows com `PermissionError: [WinError 5] Acesso negado`, pois `RegistrosParquetController` mantém o `FileStream` aberto durante a desserialização assíncrona.
- **ETag:** Validado em API real: `200 OK` gera `ETag: W/"ticks-length"` + `Cache-Control: private, no-cache`; `If-None-Match` igual retorna `304 Not Modified` em 1,6–4,0 ms com 0 bytes; após atualização do Parquet, ETag muda e retorna `200 OK`; após remoção do Parquet, retorna `404` e o Angular limpa `this.etag = null`.

## 7. Segurança, Desempenho, Consumo de Recursos e Windows/Linux

### Segurança e dependências

- **NuGet (.NET):** `dotnet list package --vulnerable --include-transitive` retornou **0 pacotes vulneráveis**.
- **npm (Angular):** `npm audit` reportou **6 vulnerabilidades moderadas** (0 altas, 0 críticas): `@jest/transform`, `babel-plugin-istanbul`, `glob`, `jest-snapshot`, `minimatch` e `test-exclude` — todas oriundas da dependência não utilizada `"jest-editor-support": "*"` em `package.json` (M-06).
- **Superfície HTTP:** Ausência de autenticação nas rotas `POST /api/simulacao/*` (A-03), `AllowedHosts: "*"` e ausência de política explícita de CORS. `Scalar` protegido por `IsDevelopment()`. Nenhum segredo ou credencial encontrado no repositório.

### Desempenho e consumo de recursos (benchmark isolado no Windows)

Medições reais com `processar_dados_campo.py` (Polars 2.2.0 / NumPy 2.5.5) e `DadosEngenharia.Server.dll` (Release, .NET 10) em três escalas de histórico Parquet:

| Volume no Parquet | Parquet (KB) | Ciclo ETL (ms) | API 200 (ms) | Payload JSON (MB) | API 304 (ms) |
| --- | --- | --- | --- | --- | --- |
| 450 linhas (~1 simulação de 300 s) | 12,1 | 12,7 | 47,8 | 0,10 | 1,7 |
| 50.001 linhas (~9,2 h contínuas) | 899,5 | 30,2 | 243,4 | 11,56 | 1,6 |
| 129.600 linhas (24 h contínuas) | 2.137,6 | 48,0 | 678,2 | 30,00 | 21,9 |

Após a carga de 129.600 registros, o processo `dotnet` atingiu **141,0 MB de Working Set** para um único cliente. O gargalo não está no ETL Polars/NumPy (48 ms), mas na serialização/transferência de até **30 MB de JSON sem compressão** pela API a cada mudança do Parquet (M-02), fator crítico para uma instância EC2 enxuta (~2 GiB RAM) compartilhada com outras aplicações.

### Compatibilidade Windows / Linux

- **Diferença crítica de substituição de arquivo (A-01):** `os.replace()` sobre arquivo aberto funciona em POSIX/Linux, mas falha com `WinError 5` no Windows.
- **Semântica de trava de arquivo (B-06):** `msvcrt.locking(..., LK_LOCK, 1)` expira em ~10 s lançando `OSError` no Windows, enquanto `fcntl.lockf(..., LOCK_EX, 1)` no Linux aguarda indefinidamente.
- **Fuso horário de retenção:** `coletor_dados.py` e `processar_dados_campo.py` usam `datetime.now()` sem timezone; em containers Linux distintos, é obrigatório manter `TZ` idêntico (ou migrar para UTC).
- **Finais de linha:** 18 arquivos com aviso LF→CRLF no Git Windows; falta `.gitattributes` (I-02).

## 8. Consistência dos Manuais e da Página Sobre

| Documento / Componente | Situação | Observações verificadas |
| --- | --- | --- |
| `DadosEngenharia.client/src/app/sobre.html` & `sobre.ts` | Consistente | Reflete fielmente Polars + NumPy, `ValorReferencia`/`DesvioReferencia`, 24 h, 30 leituras, 2 heartbeats, 10 s, 300 s, `simulacao.restante` em ticks, travas, HTTP 409, AWS como planejada e ocultação do Scalar em produção. |
| `Docs/Manual/05-Simulacao-Sensores.html` | Inconsistente | (1) Seção `#referencia-grafico` (linhas 302–371) foi inserida **fora** de `<div class="chapter">` e após `<footer>`; (2) linha 150 ainda diz *"A API preserva os sete campos originais. O gráfico continua usando Valor"*; (3) exemplo JSON nas linhas 41–53 usa objeto `{"sensores":[...]}` em vez de array raiz. |
| `Docs/Manual/01-Arquitetura.html` & `Fluxos-ETL-Heartbeat.html` | Parcial | Textos de retomada e enriquecimento atualizados, mas diagramas SVG (`#fluxo6`) ainda referenciam métodos removidos `VerificarColetorOnline()` e `VerificarProcessadorOnline()` em vez de `MonitorSimulacao`. |
| `Docs/Manual/06-Decisoes-Arquiteturais.html` | Parcial | Linha 18 ainda declara retomada automática e preservação de tempo como planejadas (*"Hoje, a falha interrompe a simulação..."*), embora já implementadas em `MonitorSimulacao.cs`. |
| `Docs/Manual/index.html` | Parcial | Bloco oculto de busca do Guia 01 contém textos obsoletos (*"Remover simulacao.ativa"*, *"inicie outra simulação manualmente"*); cabeçalhos dos guias exibem *"Guia 01 / 06"* apesar de existirem 7 guias + 1 relatório. |
| `Docs/Etapas-Desenvolvimento.html` | Parcial | Etapa 06 cita 12 testes Angular (atual: 13); Etapa 09 lista página Sobre como pendência mesmo após sua criação. |
| `Docs/Manual/02`, `03`, `04`, `07` | Consistente | Deixam explícito o que está planejado (Docker/Compose, GHCR, EC2 compartilhada, Lambda/S3/DynamoDB) sem afirmar integração ativa inexistente. |
| `Docs/fluxo-etl-dados-campo-v5.html` | Histórico | Contém código de geração anterior (`simular_medidores_txt.py`, `time.sleep(5)`, sem travas/heartbeats/enriquecimento). Recomenda-se aviso de documento histórico no topo. |

## 9. Catálogo Completo de Achados Classificados

### A-01 · Falha de substituição atômica (`os.replace`) sob leitura concorrente no Windows encerra o ETL *(Alto · Corrigido na Etapa 1)*

- **Local:** `Scripts_ETL/processar_dados_campo.py:141-142, 159-169` · `DadosEngenharia.Server/Controllers/RegistrosParquetController.cs:33-40`
- **Evidência:** Reproduzido em ambiente isolado (`test_replace_race.py`): com 4 leitores concorrentes em `GET /api/RegistrosParquet` (25.002 registros), **22 de 40** chamadas `os.replace()` falharam com `PermissionError: [WinError 5] Acesso negado`.
- **Impacto:** Sem `try/except` no loop do ETL, a exceção encerra `processar_dados_campo.py` com erro e `rodar_teste_local.py:41-43` cria `etl.parar`, interrompendo o processamento até reinício manual no Windows.
- **Recomendação:** Adicionar retry curto com backoff exponencial em `os.replace` para `PermissionError` no Windows (ou coordenar troca sem manter `.simulacao.lock` por toda a desserialização) e capturar falhas recuperáveis no loop sem mover TXT nem renovar heartbeat com erro.
- **Verificação:** Executar teste de carga concorrente `GET /api/RegistrosParquet` × ciclos ETL no Windows com 0 falhas de `os.replace` e 0 encerramentos do ETL.

### A-02 · Teste oficial `tests/teste_travamento.py` falha por contrato desatualizado (7 vs 9 campos) *(Alto · Corrigido na Etapa 1)*

- **Local:** `tests/teste_travamento.py:143-144` · `DadosEngenharia.Server/Models/RegistrosParquet.cs:14-15`
- **Evidência:** `python tests\teste_travamento.py` falhou com `AssertionError` (exit 1, 24,54 s) na linha 144 ao exigir `set(r) == {"id","dataHora","equipamento","sensor","grandeza","unidade","valor"}`, enquanto a API agora inclui `valorReferencia` e `desvioReferencia`.
- **Impacto:** Quebra a suíte de regressão de resiliência e impede a execução automática das linhas 147–189 (falha dupla, retorno parcial, cancelamento por parada/limpeza e conclusão sem retomada).
- **Recomendação:** Atualizar `campos` na linha 143 para os 9 campos esperados e validar também igualdade de `valorReferencia` e `desvioReferencia` entre Parquet e JSON.
- **Verificação:** Executar `python tests/teste_travamento.py` até imprimir `PASS conclusao sem retomada e novo inicio explicito` com exit 0.

### A-03 · Rotas de controle e limpeza sem autenticação/autorização e configuração de proxy pendente para produção *(Alto · Corrigido na Etapa 5)*

- **Local:** `DadosEngenharia.Server/Controllers/SimulacaoController.cs:6-65` · `Program.cs:13-16, 41` · `appsettings.json:8`
- **Evidência:** `POST /api/simulacao/iniciar`, `/parar` e `/limpar` não possuem `[Authorize]`; `UseAuthorization()` roda sem esquema de autenticação; `AllowedHosts` é `"*"`; `ForwardedHeadersOptions` só confia em loopback por padrão.
- **Impacto:** Aceitável apenas em loopback local; em exposição pública (EC2), permite que qualquer visitante apague todos os dados Parquet/TXT ou controle a simulação, além de ignorar `X-Forwarded-Proto` de um container Caddy em rede bridge se `KnownProxies`/`KnownNetworks` não for configurado.
- **Recomendação:** Manter a porta da API privada (sem exposição pública), implementar autenticação no Caddy ou ASP.NET Core antes de publicar na EC2, restringir `AllowedHosts` e configurar a rede confiável do Caddy.
- **Verificação:** Testar requisição não autenticada em `POST /api/simulacao/limpar` retornando HTTP `401/403` no ambiente de publicação.

### M-01 · TXT corrompido ou vazio (0 bytes) derruba o ETL sem recuperação *(Médio · Corrigido na Etapa 1)*

- **Local:** `Scripts_ETL/processar_dados_campo.py:92-115, 159-169`
- **Evidência:** Reproduzido em `audit_verify.py`: `DataHora` inválida lança `InvalidOperationError`; arquivo vazio lança `NoDataError`. Ambos encerram o processo e ativam `etl.parar` no gerenciador.
- **Impacto:** Um único arquivo malformado em `entrada/` paralisa todo o pipeline de dados.
- **Recomendação:** Tratar parse por arquivo, mover entradas comprovadamente corrompidas para pasta de quarentena com log detalhado (sem apagar para esconder erro) e continuar processando arquivos válidos.
- **Verificação:** Inserir TXT inválido junto a um TXT válido e validar que o válido entra no Parquet e o inválido vai para quarentena com ETL permanecendo online.

### M-02 · Leitura integral do Parquet sem compressão nem paginação gera até 30 MB JSON / 141 MB RAM em 24 h *(Médio · Corrigido na Etapa 4)*

- **Local:** `DadosEngenharia.Server/Controllers/RegistrosParquetController.cs:51-52` · `Program.cs`
- **Evidência:** Benchmark isolado: 129.600 linhas (2,14 MB em Parquet) geram **30,00 MB de JSON** em **678,2 ms** e elevam o processo .NET para **141,0 MB RAM** por requisição. Em simulação ativa o Parquet muda a cada 2 s, invalidando o ETag.
- **Impacto:** Risco de pressão de memória (OOM/swap) em instância EC2 enxuta (~2 GiB RAM) e alto consumo de banda/CPU no navegador.
- **Recomendação:** Ativar compressão HTTP (Brotli/Gzip) e expor filtros/resumo na API (última leitura por sensor, últimas 30 da série selecionada e últimos 15 registros) em vez de enviar 24 h brutas a cada 2 s.
- **Verificação:** Reexecutar benchmark de 129.600 linhas medindo payload (< 200 KB para o painel) e RAM estável sob múltiplas abas.

### M-03 · Ausência de testes unitários Angular para referência, desvio, indicadores e Chart.js *(Médio · Corrigido na Etapa 2)*

- **Local:** `DadosEngenharia.client/src/app/app.spec.ts:7-196`
- **Evidência:** Os 12 testes atuais não cobrem `formatarMedicao()`, `valorReferencia` (nominal/zero/nulo), `desvioReferencia`, `.grafico-indicadores`, `datasets[1]` ou callbacks de tooltip; o mock de Chart.js descarta `options` e não valida `update()`.
- **Impacto:** Regressões visuais ou de formatação (ex.: tratar referência `0` como falsy) passam despercebidas no `ng test`.
- **Recomendação:** Adicionar suíte em `app.spec.ts` cobrindo formatação, datasets 0 e 1 na criação e troca de sensor, referência 0 e nula, e execução direta dos callbacks `tooltip.callbacks.label` e `afterBody`.
- **Verificação:** Executar `npx ng test --watch=false` com os novos testes passando e validando falha quando a lógica de zero/nulo for quebrada.

### M-04 · Inconsistência de locale (en-US × pt-BR) e tipagem de `valor` anulável no painel Angular *(Médio · Corrigido na Etapa 2)*

- **Local:** `DadosEngenharia.client/src/app/app.html:76, 149` · `app.ts:16, 116-128` · `app-module.ts`
- **Evidência:** No navegador real, cards e tabela exibem `1,474.20 °C` (en-US via `DecimalPipe` padrão), enquanto indicadores do gráfico e tooltip exibem `1.474,20 °C` (pt-BR). Além disso, `RegistroParquet.valor` é `number`, divergindo de `double?` em C#.
- **Impacto:** Confusão visual com separadores decimal/milhar opostos na mesma página e possível célula em branco se o Parquet contiver `Valor = null`.
- **Recomendação:** Registrar `LOCALE_ID: 'pt-BR'` (`@angular/common/locales/pt`) ou usar `formatarMedicao()` em cards/tabela; ajustar interface para `valor: number | null`.
- **Verificação:** Conferir no navegador e em teste unitário que todos os números exibem formato `pt-BR` e `valor: null` renderiza `—`.

### M-05 · Inconsistências estruturais e de conteúdo nos manuais HTML *(Médio · Corrigido na Etapa 3)*

- **Local:** `Docs/Manual/05-Simulacao-Sensores.html:41-53, 150, 302-371` · `01-Arquitetura.html:18-21` · `Fluxos-ETL-Heartbeat.html:2-5` · `06-Decisoes-Arquiteturais.html:18` · `index.html:1-26` · `Etapas-Desenvolvimento.html:10`
- **Evidência:** `<section id="referencia-grafico">` fora de `.chapter` e depois do `<footer>`; afirmação obsoleta de *"sete campos originais"*; exemplo JSON incompatível com o array raiz real; diagramas citando métodos C# inexistentes (`VerificarColetorOnline`); seção 06 negando retomada já implementada; busca de `index.html` desatualizada.
- **Impacto:** Layout quebrado no final do Guia 05 e contradição direta entre documentação técnica e código executável.
- **Recomendação:** Mover `#referencia-grafico` para dentro de `.chapter` antes do `footer` e sincronizar os trechos obsoletos nos Guias 01, 05, 06, `Fluxos-ETL-Heartbeat.html`, `index.html` e `Etapas-Desenvolvimento.html`.
- **Verificação:** Abrir cada HTML no navegador e validar links âncora, layout e fidelidade aos símbolos reais do código.

### M-06 · Dependência não utilizada com wildcard (`jest-editor-support: "*"`) gera 6 vulnerabilidades moderadas no npm *(Médio · Corrigido na Etapa 3)*

- **Local:** `DadosEngenharia.client/package.json:25-26`
- **Evidência:** `npm audit` reportou 6 vulnerabilidades moderadas (`@jest/transform`, `babel-plugin-istanbul`, `glob`, `jest-snapshot`, `minimatch`, `test-exclude`), todas trazidas por `"jest-editor-support": "*"` em `dependencies` (projeto usa Vitest). `"run-script-os": "*"` também está em `dependencies` sem versão fixa.
- **Impacto:** Superfície de ataque desnecessária em dependências e risco de quebra em instalações limpas por uso de `"*"`.
- **Recomendação:** Remover `jest-editor-support` e mover `run-script-os` com versão semver explícita para `devDependencies`, regenerando `package-lock.json`.
- **Verificação:** Executar `npm audit` esperando 0 vulnerabilidades e `npx ng test --watch=false` + `npx ng build` passando.

### M-07 · Orçamento de CSS excedido (`app.css` 4,45 kB > 4,00 kB) e acoplamento de responsabilidades *(Médio · Corrigido na Etapa 3)*

- **Local:** `DadosEngenharia.client/src/app/app.css` · `app.ts` (363 linhas) · `MonitorSimulacao.cs` · `TravaDados.cs`
- **Evidência:** `ng build` emitiu warning: `src/app/app.css exceeded maximum budget. Budget 4.00 kB was not met by 446 bytes with a total of 4.45 kB.` Além disso, `app.ts` concentra HTTP, polling, estado e Chart.js; `TravaDados` usa `SemaphoreSlim` global estático (não por pasta) e `Local.Wait`/`Thread.Sleep` síncronos; `Dados:PastaBase` é resolvido em 3 lugares.
- **Impacto:** Dificulta manutenção, impede testes unitários puros de domínio em C# e amplia o risco de regressões no painel.
- **Recomendação:** Separar componente do gráfico (reduzindo naturalmente `app.css` abaixo de 4 kB) e serviço de telemetria no Angular; no .NET, usar `IOptions` para `PastaBase`, isolar a máquina de estados com `TimeProvider` e mover `TravaDados` para infraestrutura.
- **Verificação:** `npx ng build` com 0 warnings mantendo o budget de 4 kB intacto.

### B-01 · Arquivo residual de runtime `simulacao.saldo` não rastreado no Git *(Baixo · Corrigido na Etapa 3)*

- **Local:** `DadosEngenharia.Server/Dados/simulacao.saldo` · `.gitignore:29-30`
- **Evidência:** `git status` lista `?? DadosEngenharia.Server/Dados/simulacao.saldo` (1 byte, conteúdo `0`, datado de 22/12/2026) porque `.gitignore` ignora apenas `simulacao.restante`.
- **Recomendação:** Excluir o arquivo residual quando os serviços estiverem parados ou cobrir `DadosEngenharia.Server/Dados/simulacao.*` no `.gitignore`.

### B-02 · Uso de `HttpClientModule` depreciado no Angular 22 *(Baixo · Corrigido na Etapa 4.1)*

- **Local:** `DadosEngenharia.client/src/app/app-module.ts:1, 13`
- **Evidência:** `HttpClientModule` é depreciado em favor de `provideHttpClient()` (já usado em `app.spec.ts`).
- **Recomendação:** Substituir por `provideHttpClient()` em `providers` de `AppModule` (ou migrar `Shell` para bootstrap standalone).

### B-03 · Registro total de `Chart.register(...registerables)` infla o chunk lazy `app` *(Baixo · Corrigido na Etapa 4.1)*

- **Local:** `DadosEngenharia.client/src/app/app.ts:5-7`
- **Evidência:** O chunk `app` tem `237,47 kB` raw (`70,06 kB` transferido) por incluir todos os gráficos do Chart.js, embora apenas o gráfico de linha seja utilizado.
- **Recomendação:** Registrar apenas `LineController`, `LineElement`, `PointElement`, `LinearScale`, `CategoryScale`, `Filler`, `Tooltip` e `Legend`.

### B-04 · Higiene de código menor em C# e TypeScript *(Baixo · Corrigido na Etapa 4.1)*

- **Local:** `RegistrosParquetController.cs:10` · `Models/RegistrosParquet.cs:1, 14-15` · `app.ts:40`
- **Evidência:** `RegistrosParquetController` herda `Controller` em vez de `ControllerBase`; `using Microsoft.AspNetCore.Mvc;` sem uso e indentação com tab (`\t`) nas linhas 14–15 de `RegistrosParquet.cs`; `timerRelogio: any` em `app.ts:40`.
- **Recomendação:** Padronizar para `ControllerBase`, remover o `using` ocioso, usar 4 espaços e tipar `timerRelogio?: ReturnType<typeof setInterval>`.

### B-05 · Legenda do Chart.js encosta na borda em telas 390 px e unidade usa `pontos[0]` *(Baixo · Corrigido na Etapa 4.1)*

- **Local:** `DadosEngenharia.client/src/app/app.ts:149-150, 187`
- **Evidência:** Em viewport mobile `390×844` (canvas `285 px`), o rótulo `Forno 01 - Termopar Superior (TT-01) (°C)` encosta/corta o `)` final. A unidade do rótulo é obtida de `pontos[0]` e não do ponto mais recente.
- **Recomendação:** Usar rótulo conciso como `Medição (${unidade})` e obter a unidade a partir de `pontos[pontos.length - 1]`.

### B-06 · Falta de timeout em `limparDados()` e divergência de espera de lock / timezone entre Windows e Linux *(Baixo · Corrigido e validado em Windows + Linux · Etapas 4.1 e 6)*

- **Local:** `DadosEngenharia.client/src/app/app.ts:343` · `Scripts_ETL/heartbeat.py:19-26` · `processar_dados_campo.py:125`
- **Evidência:** `limparDados()` não configura `timeout` na requisição HTTP; `msvcrt.locking` expira em ~10 s no Windows enquanto `fcntl.lockf` bloqueia sem limite no Linux; retenção de 24 h usa `datetime.now()` local sem timezone.
- **Recomendação:** Definir `timeout: 5000` em `limparDados()`, fixar `TZ` idêntico nos containers (ou usar UTC) e documentar/padronizar comportamento de espera nas travas.

### I-01 · Artefatos Docker e CI/CD ainda não presentes na branch *(Informativo · Docker na Etapa 6 · CI/Sonar nas Etapas 11–18.5 · GHCR/EC2 planejados)*

- **Evidência:** Não existem `Dockerfile`, `compose.yaml`, `Caddyfile` ou `.github/workflows` na árvore atual (coerente com os pré-requisitos pendentes descritos em `04-Deploy.html`).

### I-02 · Avisos de conversão LF/CRLF no Git no Windows *(Informativo · Corrigido na Etapa 4.1)*

- **Evidência:** 18 arquivos geraram aviso `LF will be replaced by CRLF` em `git diff --check` (0 erros de whitespace). Recomenda-se adicionar `.gitattributes`.

### I-03 · Ausência de projeto de testes unitários .NET (xUnit/NUnit) *(Informativo · Corrigido na Etapa 7)*

- **Evidência:** `DadosEngenharia.slnx` contém apenas `DadosEngenharia.Server` e `DadosEngenharia.client`; toda a cobertura de backend hoje depende de testes de integração Python.

## 10. Matriz de Testes Executados e Não Executados

| Cenário / Suíte | Ambiente | Comando / Evidência | Resultado | Duração |
| --- | --- | --- | --- | --- |
| Sintaxe Python (8 scripts) | Windows · Python 3.13.17 | `python -m py_compile Scripts_ETL\*.py tests\*.py` | Aprovado | < 1 s |
| Build .NET API (Debug e Release) | Windows · .NET SDK 11.0.101 | `dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Debug/Release` (0 erros, 0 avisos) | Aprovado | 6,1 s / 9,3 s |
| Build Angular produção (pasta isolada) | Windows · Angular 22.3.1 | `npx ng build --output-path <scratch>\ng_dist` (warning: `app.css` 4,45 kB > 4 kB) | Aprovado c/ aviso | 7,6 s |
| Testes unitários Angular (Vitest) | Windows · Vitest 5.1.2 | `npx ng test --watch=false` (`app.spec.ts` 12 + `sobre.spec.ts` 1 = 13/13) | Aprovado | 21,8 s |
| Enriquecimento ETL Polars/NumPy | Windows · Pasta temp isolada | `python tests\teste_enriquecimento.py` (chave composta, zero, nulos, legado, retenção) | Aprovado | 1,4 s |
| HTTP local, 307 HTTPS e proxy | Windows · Portas efêmeras | `python tests\teste_https.py` (HTTP, Scalar, 307 Kestrel/porta, Production) | Aprovado | 4,3 s |
| Sincronização, travas e heartbeats | Windows · Pasta temp isolada | `python tests\teste_sincronizacao.py` (início idempotente, 400, limpeza, retenção, controlar.ps1) | Aprovado | 15,4 s |
| ETL travado 20 s e retomada (oficial) | Windows · Pasta temp isolada | `python tests\teste_travamento.py` — falhou na linha 144 (`AssertionError`: 7 vs 9 campos) | Falhou (A-02) | 24,5 s |
| ETL travado 20 s e retomada (cópia isolada 9 campos) | Windows · Scratch isolado | Cópia em scratch com 9 campos: 409, retomada sem navegador, falha dupla (290 s), cancelamento, conclusão | Aprovado | 38,8 s |
| Parquet legado/misto, ETag, TXT inválido e benchmark | Windows · Scratch isolado | `audit_verify.py` (200 legado, 304 ETag, zero/nulo, crash TXT inválido/vazio, 450→129.600 linhas) | Misto (M-01/M-02) | ~6 s |
| Concorrência `FileStream` × `os.replace` (Windows) | Windows · Scratch isolado | `test_replace_race.py` — 22/40 substituições falharam com `PermissionError: WinError 5` | Falhou (A-01) | ~5 s |
| Auditoria visual real (Chart.js + Sobre + mobile) | Navegador real · `127.0.0.1:63999` | Tooltips, linha tracejada, `spanGaps: false`, zero/nulo, troca de sensores, `/#/sobre`, `390×844` | Aprovado c/ ressalva | — |
| Auditoria de vulnerabilidades (NuGet + npm) | Windows | `dotnet list package --vulnerable` (0) · `npm audit` (6 moderadas) | 6 moderadas (M-06) | — |
| Regressão em Docker Linux (volume nativo) | Docker Linux | Não há `Dockerfile`/`compose.yaml` na branch; nenhuma imagem/container criado durante auditoria | Não executado | — |
| Sessão real contínua de 300 s corridos | Windows | Conclusão validada por ajuste de relógio em `teste_travamento.py`; duração real de 5 min não aguardada | Não executado | — |

## 11. Plano de Ação Recomendado e Limitações

### Prioridade imediata (antes de fechar a branch `atualizacoes-v2`)

1. **Corrigir A-01 e M-01 no ETL:** adicionar retry com backoff em `os.replace()` para `PermissionError` no Windows e isolamento de exceções/quarentena para TXT malformado ou vazio no loop de `processar_dados_campo.py`.
2. **Corrigir A-02:** atualizar `tests/teste_travamento.py:143` para o contrato de 9 campos (incluindo verificação de `valorReferencia` e `desvioReferencia`).
3. **Corrigir M-03, M-04, M-06 e M-07 no Angular:** remover `jest-editor-support` (zerando `npm audit`), unificar locale `pt-BR` entre cards/tabela e gráfico, adicionar testes unitários para referência/desvio/Chart.js e extrair componente de gráfico para recolocar `app.css` abaixo de 4 kB.
4. **Corrigir M-05 e B-01:** mover `#referencia-grafico` para dentro de `.chapter` em `05-Simulacao-Sensores.html`, sincronizar os textos defasados nos manuais e limpar/ignorar `simulacao.saldo`.

### Antes da publicação em EC2 / nuvem

1. **Corrigir A-03:** adicionar autenticação (Caddy e/ou API), restringir `AllowedHosts`, manter Kestrel em rede privada e configurar `KnownProxies`/`KnownNetworks`.
2. **Corrigir M-02:** ativar compressão HTTP e reduzir payload da consulta periódica do dashboard antes de publicar em instância EC2 enxuta (~2 GiB RAM).
3. **Executar matriz Linux e teste real de 300 s:** criar `Dockerfile`/`compose.yaml` próprios e revalidar `teste_travamento.py --docker` + medição de RAM/swap.

### Limitações desta auditoria

- Execução em Docker Linux e teste corrido de 300 s em tempo real não foram executados (marcados como `NÃO EXECUTADO` na matriz).
- As medições de desempenho refletem o host Windows local e servem de linha de base relativa, não substituindo medição direta na instância EC2 sob carga real.
- Na Etapa 1 foram alterados apenas os arquivos estritamente vinculados a A-01, A-02 e M-01, além deste relatório e de `Docs/Etapas-Desenvolvimento.html`.

## 12. Evidências da Etapa 1 — Correções A-01, A-02 e M-01

Aplicada refatoração pragmática com SOLID e Clean Code mantendo contratos existentes e compatibilidade Windows/Linux.

### Alterações realizadas na Etapa 1

- `DadosEngenharia.Server/Controllers/RegistrosParquetController.cs` (**A-01**): extraídos `AbrirVersao`, `ETagCorresponde` e `LerSnapshotAsync`. Quando o ETag diverge, os bytes do Parquet são copiados para `MemoryStream` e o `FileStream` é fechado imediatamente antes de `ParquetSerializer.DeserializeAsync`, mantendo `304 Not Modified` sem cópia quando inalterado e `499` em cancelamento.
- `Scripts_ETL/processar_dados_campo.py` (**A-01 e M-01**): separadas responsabilidades em `quarentenar_arquivo`, `ler_e_tipar_txt`, `publicar_parquet_atomico` (retry curto com backoff exponencial limitado para `PermissionError` no Windows, com limpeza de `.tmp` em falha) e `executar_servico` (captura de `OSError` no loop sem renovar `processador.online` em caso de erro de I/O, preservando o ponto de instrumentação de `teste_travamento.py`). TXT vazios, sem linhas, com colunas ausentes ou `DataHora` inválida são movidos para `Dados/quarentena/` sem interromper TXT válidos no mesmo ciclo.
- `tests/teste_travamento.py` (**A-02**): atualizado `campos` para o contrato de 9 campos e adicionada verificação de igualdade entre Parquet e JSON da API para `valor`, `valorReferencia` e `desvioReferencia` (com tolerância `math.isclose` para ponto flutuante).
- `tests/teste_enriquecimento.py` (**M-01 e A-01**): incluídos testes automatizados de quarentena (TXT vazio, só cabeçalho, `DataHora` inválida e coluna ausente junto a TXT válido) e teste unitário de retry em `publicar_parquet_atomico` para `PermissionError` transitório no Windows.

### Comparativo Antes × Depois e Revalidação Isolada

| Cenário revalidado (pós-Etapa 1) | Antes | Depois (evidência medida) | Resultado | Duração |
| --- | --- | --- | --- | --- |
| Build .NET API (Debug / Release) | 0 erros, 0 avisos | `dotnet build DadosEngenharia.Server -p:ApiOnly=true` — 0 erros, 0 avisos | Aprovado | 6,0 s / 1,8 s |
| Sintaxe Python (8 arquivos) | Exit 0 | `python -m py_compile Scripts_ETL\*.py tests\*.py` — Exit 0 | Aprovado | < 1 s |
| `tests/teste_enriquecimento.py` (+ M-01 / A-01) | Exit 0 (sem quarentena/retry) | Exit 0 — 4 TXT inválidos em `quarentena/`, TXT válido no Parquet (13 linhas), retry 3 tentativas OK | Aprovado | 1,3 s |
| `tests/teste_https.py` | Exit 0 | Exit 0 — HTTP local, Scalar, 307 Kestrel/porta e Production | Aprovado | 4,4 s |
| `tests/teste_sincronizacao.py` | Exit 0 | Exit 0 — travas, início idempotente, limpeza, retenção, heartbeats e `controlar.ps1` | Aprovado | 15,0 s |
| `tests/teste_travamento.py` (oficial · A-02) | **Falhou** (linha 144, 7 vs 9 campos) | **Exit 0** — pausa 20,00 s, HTTP 409, retomada sem navegador, 9 campos, falha dupla (290 s), retorno parcial, cancelamento por parada/limpeza e conclusão sem retomada | Aprovado | 38,4 s |
| Carga concorrente Windows (`verify_etapa1.py` · A-01 + M-01) | **22 / 40 falhas** `WinError 5` · crash em TXT inválido | **60 / 60 substituições OK** (0 erros de leitura, 0 erros de replace) com 4 leitores concorrentes em 25.002 linhas; ETag `304` OK; Parquet legado 7 cols OK; ETL vivo quarentenou `corrompido.txt` e `vazio.txt`, processou `valido.txt` (desvio `2,5`) mantendo heartbeat online e encerramento limpo (exit 0) | Aprovado | ~6 s |

## 13. Evidências da Etapa 2 — Correções M-03, M-04 e Teste Permanente de Concorrência

Escopo executado exclusivamente para padronização numérica `pt-BR`, tratamento de medições nulas sem conversão para zero, ampliação da suíte unitária Angular e incorporação do teste permanente de concorrência da Etapa 1.

### Alterações realizadas na Etapa 2

- `DadosEngenharia.client/src/app/app-module.ts` (**M-04**): registrados `registerLocaleData(localePt)` e `{ provide: LOCALE_ID, useValue: 'pt-BR' }`.
- `DadosEngenharia.client/src/app/app.ts` (**M-04**): ajustada tipagem `RegistroParquet.valor: number | null`; extraído helper puro `formatarNumero()` reutilizado por `formatarMedicao()` (normalizando `-0` para `0` e retornando `—` para `null`/não finito); preservado `null` nos arrays de dados do Chart.js com `spanGaps: false` também no dataset de medições; configurado `locale: 'pt-BR'` nas opções do Chart.js; ajustado `tooltip.filter` para `(_item, index) => index === 0`, garantindo exibição de tooltip mesmo quando `valor` é nulo e `valorReferencia` está preenchido.
- `DadosEngenharia.client/src/app/app.html` (**M-04**): cards e tabela passaram a usar `formatarNumero()` / `formatarMedicao()` preservando a identidade visual (`<span class="unidade">`) e exibindo `—` quando `valor == null` (sem inventar `0,00` nem exibir unidade órfã).
- `DadosEngenharia.client/src/app/app.spec.ts` (**M-03**): mock do Chart.js evoluído para capturar `data`, `options` e espionar `update`/`destroy`; adicionados 4 novos testes (total **17 testes**: 16 em `app.spec.ts` + 1 em `sobre.spec.ts`) cobrindo localização `pt-BR` no painel, referência zero (`0,00 Pa`) e desvio zero sem sinal, referência nula (Parquet legado) e medição nula (`valor: null` → `—` e `null` no dataset), callbacks de tooltip e troca de sensores atualizando datasets sem recriar o gráfico.
- `tests/teste_concorrencia_parquet.py` (**incorporação da Etapa 1**): o script temporário `verify_etapa1.py` foi incorporado permanentemente em `tests/` com caminhos relativos ao repositório, localização automática da DLL (Release/Debug), porta loopback efêmera e pasta temporária isolada.

### Revalidação da Etapa 2 (testes isolados + navegador real)

| Verificação (pós-Etapa 2) | Ambiente | Evidência medida | Resultado | Duração |
| --- | --- | --- | --- | --- |
| `tests/teste_concorrencia_parquet.py` (permanente) | Windows · Pasta temp isolada | Exit 0 — **60/60** publicações e **17** leituras concorrentes sem erro; ETag `304` OK; Parquet legado 7 cols OK; ETL vivo com quarentena (`corrompido.txt`, `vazio.txt`) e enriquecimento OK | Aprovado | 5,7 s |
| `tests/teste_enriquecimento.py` | Windows · Pasta temp isolada | Exit 0 — enriquecimento, legado, quarentena e retry OK | Aprovado | 1,2 s |
| `npx ng test --watch=false` (Vitest 5.1.2) | Windows · Angular 22.3.1 | Exit 0 — **17 / 17 testes aprovados** (`app.spec.ts`: 16, `sobre.spec.ts`: 1) | Aprovado | 24,4 s |
| `npx ng build --output-path <scratch>` | Windows · Angular 22.3.1 | Exit 0 (warning pré-existente de M-07 mantido fora de escopo: `app.css` 4,45 kB > 4 kB) | Aprovado c/ aviso | 9,6 s |
| Navegador real (`http://127.0.0.1:63998/#/`) | Build Etapa 2 + API Release isolada | 0 erros de console; 29/29 HTTP 200; cards e tabela em `pt-BR` (`1.474,20 °C`, `-0,40 Pa`, `805,00 °C`, `—`); eixo Y em `pt-BR` (`1.475` / `1,5`); Forno 02 com `valor: null` exibindo `—` nos cards, tabela, indicadores e tooltip (`Referência: 1.425,00 °C`) sem cair para zero; Bancada Zero exibindo `Referência nominal: 0,00 Pa` | Aprovado | — |

## 14. Evidências da Etapa 3 — Correções M-05, M-06, M-07 e B-01

Refatoração incremental com SOLID e Clean Code no Angular e no .NET, limpeza verificada de dependências npm (sem `npm audit fix --force`), sincronização dos manuais/fluxogramas e proteção do artefato residual no `.gitignore`.

### Alterações realizadas na Etapa 3

- `.gitignore` (**B-01**): incluído `DadosEngenharia.Server/Dados/simulacao.saldo` (confirmado sem referências no código-fonte), removendo o arquivo residual do estado não rastreado do Git sem apagar dados locais.
- `DadosEngenharia.client/package.json` e `package-lock.json` (**M-06**): verificado uso efetivo em todo o repositório — `jest-editor-support` (`32.0.0-beta.1`, 0 usos) foi removida, eliminando 221 pacotes transitivos; `run-script-os` (usada pelo script `"start": "run-script-os"`) foi movida para `devDependencies` com versão fixa `^1.1.6`. `npm audit` caiu de 6 moderadas para **0 vulnerabilidades**.
- **Angular (M-07):** extraídos `telemetria.model.ts` (tipos e formatadores puros `pt-BR`), `telemetria.service.ts` (comunicação HTTP com as 4 rotas) e o componente standalone `grafico-telemetria.{ts,html,css}` (encapsulando seletor, indicadores e ciclo de vida do Chart.js). A separação reduziu `app.css` abaixo do orçamento de 4,00 kB (**0 warnings no `ng build`**, sem alterar `angular.json`) e preservou integralmente a interface pública de `App` e os 17 testes existentes.
- **.NET (M-07):** criado `ArmazenamentoDados.cs` (fonte única de verdade para `Dados:PastaBase` e caminhos de entrada/processados/Parquet/flags, eliminando duplicação em `Program.cs`, `MonitorSimulacao.cs`, `SimulacaoController.cs` e `RegistrosParquetController.cs`); injetado `TimeProvider` em `MonitorSimulacao`; movido `TravaDados.cs` do namespace `Controllers` para `DadosEngenharia.Server` com `SemaphoreSlim` indexado por diretório normalizado (`ConcurrentDictionary`).
- **Manuais e fluxogramas (M-05):** corrigida estrutura HTML de `05-Simulacao-Sensores.html` (`#referencia-grafico` movido para dentro de `.chapter` antes do `footer`, formato real de array JSON na raiz e contrato de 9 campos + quarentena); atualizados diagramas SVG em `01-Arquitetura.html` e `Fluxos-ETL-Heartbeat.html` (substituindo métodos removidos por `MonitorSimulacao.Atualizar()`); corrigido estado de retomada em `06-Decisoes-Arquiteturais.html`; sincronizados numeração `/ 07` nos Guias 01–06, índice de busca e card deste relatório em `Manual/index.html`; adicionado aviso de documento histórico em `Docs/fluxo-etl-dados-campo-v5.html`.

### Revalidação completa da Etapa 3 (ambientes isolados)

| Verificação (pós-Etapa 3) | Ambiente | Evidência medida | Resultado | Duração |
| --- | --- | --- | --- | --- |
| `npm audit` | Windows · npm 12.2.3 | **0 vulnerabilidades** (0 info, 0 low, 0 moderate, 0 high, 0 critical); 221 pacotes removidos | Aprovado | 2,0 s |
| `dotnet build DadosEngenharia.Server -p:ApiOnly=true` (Debug / Release) | Windows · .NET SDK 11.0.101 | Exit 0 — **0 erros, 0 avisos** | Aprovado | 9,5 s / 1,4 s |
| `npx ng test --watch=false` (Vitest 5.1.2) | Windows · Angular 22.3.1 | Exit 0 — **17 / 17 testes aprovados** (`app.spec.ts`: 16, `sobre.spec.ts`: 1) | Aprovado | 16,4 s |
| `npx ng build --output-path <scratch>` | Windows · Angular 22.3.1 | Exit 0 — **0 warnings** (budget de 4,00 kB respeitado sem alteração em `angular.json`) | Aprovado | 5,5 s |
| `tests/teste_enriquecimento.py` | Windows · Pasta temp isolada | Exit 0 — enriquecimento, legado, quarentena e retry OK | Aprovado | 1,0 s |
| `tests/teste_https.py` | Windows · Portas efêmeras | Exit 0 — HTTP local, Scalar, 307 Kestrel/porta e Production | Aprovado | 3,3 s |
| `tests/teste_sincronizacao.py` | Windows · Pasta temp isolada | Exit 0 — travas por diretório, início idempotente, limpeza, retenção e heartbeats OK | Aprovado | 14,8 s |
| `tests/teste_travamento.py` | Windows · Pasta temp isolada | Exit 0 — pausa 20,00 s, HTTP 409, retomada sem navegador, 9 campos, falha dupla (290 s) e conclusão | Aprovado | 36,9 s |
| `tests/teste_concorrencia_parquet.py` | Windows · Pasta temp isolada | Exit 0 — **60/60** publicações e **24** leituras concorrentes sem erro; ETag `304`, legado e quarentena OK | Aprovado | 4,7 s |

## 15. Evidências da Etapa 4 — Correção M-02 e Benchmark Comparativo (129.600 linhas)

Implementada consulta dedicada para o dashboard com leitura colunar, cache compacto por versão do arquivo, compressão HTTP e proteção contra respostas atrasadas na troca de sensores.

### Alterações realizadas na Etapa 4

- `DadosEngenharia.Server/Models/PainelTelemetria.cs` e `RepositorioParquet.cs`: leitura colunar via `ParquetReader.ReadAsync` (Parquet.Net 6.1.0) materializando apenas os registros necessários (~165 objetos em vez de 129.600) em um índice compacto em cache por versão do arquivo `(Ticks, Tamanho)`, com fechamento imediato do `FileStream` (A-01 preservado), compatibilidade com Parquet legado (7 colunas), invalidação automática em nova publicação/`FileNotFoundException` e invalidação explícita em `SimulacaoController.LimparDados()`.
- `DadosEngenharia.Server/Controllers/RegistrosParquetController.cs` e `Program.cs`: adicionado `GET /api/RegistrosParquet/painel?equipamento=...&sensor=...` retornando `totalRegistros`, `resumoSensores`, `ultimosRegistros` (15), `equipamentoSelecionado`, `sensorSelecionado` e `serieGrafico` (30) com ETag por versão+série (`304 Not Modified`). Preservado `GET /api/RegistrosParquet` integral para compatibilidade. Habilitada compressão HTTP (Brotli e Gzip, `CompressionLevel.Fastest`, `EnableForHttps = true`).
- `DadosEngenharia.client/src/app/telemetria.model.ts`, `telemetria.service.ts`, `app.ts`, `app.html` e `app.spec.ts`: painel migrado para `/api/registrosparquet/painel` com controle de concorrência em 3 camadas (cancelamento via `unsubscribe()`, sequência monotônica `versaoLeitura` e validação de chave solicitada vs atendida) impedindo que respostas atrasadas de outro sensor sobrescrevam o gráfico atual. Suíte Angular ampliada para **18 testes**.
- `tests/teste_painel_otimizado.py` (permanente): valida paridade campo a campo com o endpoint legado, compressão `gzip`, ETag `304`, troca de sensor, fallback, invalidação pós-publicação e pós-limpeza, além de modo `--benchmark` com 129.600 linhas.

### Benchmark comparativo — 129.600 linhas (24 h contínuas · processos isolados)

| Métrica (129.600 linhas · Parquet 958,5 KB) | Legado `/api/RegistrosParquet` | Otimizado `/api/RegistrosParquet/painel` | Ganho observado |
| --- | --- | --- | --- |
| Payload JSON sem compressão | 27,24 MB | 10,55 KB | **-99,96%** (~2.644× menor) |
| Payload HTTP com `gzip` | 3,07 MB | 1,38 KB | **-99,96%** vs legado gzip / **-99,995%** vs bruto |
| Latência 1ª consulta (fria · 200 OK) | 956,1 ms (raw) / 598,6 ms (gzip) | 429,5 ms | **2,2× mais rápida** na 1ª leitura |
| Latência troca de sensor (cache quente · média 20 reqs) | 598,6 ms | 6,11 ms | **~98× a 156× mais rápida** |
| Latência polling inalterado (ETag 304 · média 20 reqs) | ~4–22 ms (0 bytes) | 4,66 ms (0 bytes) | Sem re-leitura nem serialização |
| CPU acumulada no processo API | 3.218,7 ms (em 2 reqs) | 1.296,9 ms (em 42 reqs) | **2,5× menos CPU** atendendo 21× mais requisições |
| Memória Working Set (antes → depois) | 63,0 → 178,1 MB (+115,1 MB) | 63,3 → 124,9 → 128,4 MB (+65,1 MB) | **-49,7 MB** no pico e estável após 40 requisições (+3,5 MB) |

### Revalidação completa da Etapa 4 (ambientes isolados + navegador real)

| Suíte / Verificação (pós-Etapa 4) | Resultado | Duração |
| --- | --- | --- |
| `dotnet build DadosEngenharia.Server -p:ApiOnly=true` (Debug / Release) — 0 erros, 0 avisos | Aprovado | 5,3 s / 1,6 s |
| `python tests/teste_painel_otimizado.py --benchmark` (paridade, gzip, ETag, limpeza, 129.6k) | Aprovado | 10,8 s |
| `npx ng test --watch=false` (**18 / 18 testes**: 17 em `app.spec.ts` + 1 em `sobre.spec.ts`) | Aprovado | 17,1 s |
| `npx ng build --output-path <scratch>` — **0 warnings** | Aprovado | 5,9 s |
| `tests/teste_enriquecimento.py` · `teste_https.py` · `teste_sincronizacao.py` · `teste_travamento.py` · `teste_concorrencia_parquet.py` | 5 / 5 Aprovados | 62,4 s total |
| Navegador real (`http://127.0.0.1:63997/#/`) — 0 erros, 200→304 em `/painel`, troca rápida de 4 cards sincronizada | Aprovado | — |

## 16. Evidências da Etapa 4.1 — Correções B-02 a B-06 e I-02

Ajustes pontuais de modernização Angular, tree-shaking do Chart.js, higiene C#/TS, legibilidade da legenda em telas pequenas (320 px e 390 px), resiliência na limpeza/travas/fuso e padronização de fins de linha sem alterações em massa.

### Alterações realizadas na Etapa 4.1

- **B-02** (`DadosEngenharia.client/src/app/app-module.ts`): substituído `HttpClientModule` por `provideHttpClient()` em `providers`; bundle inicial caiu de `327,56 kB` para `323,29 kB` (`-4,27 kB`).
- **B-03** (`DadosEngenharia.client/src/app/grafico-telemetria.ts` e `app.spec.ts`): substituído `registerables` pelos 8 módulos efetivamente usados (`LineController`, `LineElement`, `PointElement`, `LinearScale`, `CategoryScale`, `Filler`, `Tooltip`, `Legend`). O chunk lazy `app` caiu de `239,78 kB` (`70,71 kB` transferido) para **`202,82 kB`** (**`61,21 kB`** transferido) — redução de **-36,96 kB raw (-15,4%)**.
- **B-04** (`RegistrosParquetController.cs`, `RegistrosParquet.cs`, `app.ts`): `RegistrosParquetController` passou a herdar `ControllerBase`; removido `using Microsoft.AspNetCore.Mvc;` ocioso e normalizada indentação com 4 espaços em `RegistrosParquet.cs`; `timerRelogio` em `app.ts` tipado como `ReturnType<typeof setInterval>`.
- **B-05** (`grafico-telemetria.ts` e `app.spec.ts`): unidade obtida do ponto mais recente (`pontos[pontos.length - 1]`), rótulo simplificado para `Medição (${unidade})` e legenda configurada com `position: 'top'`, `align: 'start'`, `boxWidth: 20`, `font.size: 12`. Validado em navegador real a **390×844** (linha única sem corte) e **320×640** (quebra limpa em 2 linhas, 0 overflow horizontal).
- **B-06** (`telemetria.service.ts`, `app.ts`, `app.spec.ts`, `heartbeat.py`, `coletor_dados.py`, `processar_dados_campo.py`, `teste_enriquecimento.py`): adicionado `timeout: 10000` em `limparDados()`; respostas incertas (`TimeoutError` ou `status === 0`) preservam os dados visíveis, exibem aviso claro e reconciliam estado via `sincronizarStatus()` + `buscarDados(true)`. Em `heartbeat.py`, `trava()` passou a usar bloqueio não-bloqueante (`LK_NBLCK` no Windows / `LOCK_EX | LOCK_NB` no Linux) com prazo explícito de 10 s (`TimeoutError`, alinhado ao C#), e horário centralizado via `agora_local()` (suportando `DADOS_FUSO_HORARIO` e logando `descricao_fuso()` na inicialização). **Nota de transparência:** o comportamento de travas e fuso foi validado no Windows (incluindo teste cross-process de `TimeoutError`); a compatibilidade em **Linux permanece NÃO VALIDADA** até execução real em Docker Linux.
- **I-02** (`.gitattributes`): criada política explícita de EOL (`lf` para código/docs/config, `crlf` para `.ps1`, `binary` para `.parquet`/imagens) sem reescrita em massa da árvore de trabalho.

### Revalidação completa da Etapa 4.1 (ambientes isolados + navegador real)

| Verificação (pós-Etapa 4.1) | Resultado | Duração / Evidência |
| --- | --- | --- |
| `dotnet build DadosEngenharia.Server -p:ApiOnly=true` (Debug / Release) | Aprovado | 6,7 s / 1,8 s (0 erros, 0 avisos) |
| `npx ng test --watch=false` (Vitest 5.1.2) | Aprovado | **20 / 20 testes** (19 + 1 · 16,9 s) |
| `npx ng build --output-path <scratch>` | Aprovado | **0 warnings** · `app` 202,82 kB (-36,96 kB) |
| `npm audit` | Aprovado | **0 vulnerabilidades** |
| `tests/teste_enriquecimento.py` (+ timeout de trava cross-process) | Aprovado | 1,74 s (Exit 0) |
| `teste_https.py` · `teste_sincronizacao.py` · `teste_travamento.py` · `teste_concorrencia_parquet.py` · `teste_painel_otimizado.py` | 5 / 5 Aprovados | 63,8 s total (Exit 0) |
| Navegador real (Desktop 1280×800 · Mobile 390×844 · Mobile 320×640) | Aprovado | 0 erros; 0 overflow; legenda sem cortes em 390 px e 320 px |
| `git diff --check` | Aprovado | Exit 0 (0 erros de whitespace) |
| Compatibilidade Linux em Docker (B-06 / I-01) | Não executado | Pendente de Dockerfile/Compose e teste real Linux |

## 17. Evidências da Etapa 5 — Segurança e Controle de Acesso (A-03)

Implementada autenticação por cookie seguro no ASP.NET Core com dois perfis de demonstração (`Visitante` e `Operador`), proteção contra CSRF/XSRF, limite de tentativas de login, expiração de sessão, restrição de `AllowedHosts` e configuração explícita de proxies confiáveis para o futuro Caddy — aplicada integralmente no backend inclusive em `Development`, sem banco de usuários nem cadastro público.

### Decisões arquiteturais e arquivos alterados

- **Backend .NET — Segurança e configuração** (`DadosEngenharia.Server/Seguranca/OpcoesAutenticacao.cs`, `HashSenha.cs`, `LimitadorTentativasLogin.cs`, `ServicoAutenticacao.cs`, `ValidarCsrfAttribute.cs`, `Controllers/AuthController.cs`, `Program.cs`, `appsettings*.json`, `DadosEngenharia.Server.csproj`):
    - Credenciais configuráveis fora do Git (`UserSecretsId` local / variáveis de ambiente em produção; `.env*` e `appsettings.Local.json` adicionados ao `.gitignore`), com utilitário CLI `dotnet run -- --gerar-hash` gerando hash `PBKDF2-HMAC-SHA512` com mínimo OWASP de **220.000 iterações** (salt 16 bytes, comparação em tempo constante + hash fictício para equalização em usuário ausente, duplicado ou com hash inválido; hashes < 220.000 iterações, senhas em texto puro e perfis inválidos são recusados com HTTP `401`).
    - Cookie de sessão `DadosEngenharia.Sessao` com `HttpOnly`, `SameSite=Strict`, expiração fixa configurável (`ExpiracaoSessaoMinutos`, `SlidingExpiration = false`) e `CookieSecurePolicy.Always` em `Production` (`SameAsRequest` em `Development`). Eventos JSON customizados devolvem `401`/`403` limpos nas rotas `/api` sem redirecionamento HTML.
    - Proteção CSRF nativa do ASP.NET Core (`IAntiforgery` com cookie `DadosEngenharia.Antiforgery` `HttpOnly` protegido por Data Protection + `RequestToken` transportado em `XSRF-TOKEN`/`X-XSRF-TOKEN`) reforçada por `ProvedorDadosSessaoCsrf` (`IAntiforgeryAdditionalDataProvider`) vinculado ao usuário, perfil e claim `sid` único por sessão. Não depende de comparação simples cookie == cabeçalho; tokens inválidos, forjados, pré-login, de outra sessão do mesmo usuário, pós-logout ou pré-alternância de perfil são rejeitados (`400`). `ValidarCsrfAttribute` executa como `IAsyncActionFilter` após `[Authorize]`, preservando `401`/`403`.
    - `LimitadorTentativasLogin` (baseado em `TimeProvider`) limita tentativas por IP+usuário e por IP (`429` + `Retry-After`), normaliza/trunca chaves longas, aplica expiração automática de janelas e controla o teto em memória (`MaxEntradasLimitadorLogin`, padrão 4.096) priorizando eviction de chaves de usuário para manter bloqueios ativos por IP sob flood.
    - Proteção global contra cache compartilhado em `/api/*` via middleware em `Program.cs`: garante `Vary: Cookie` (preservando `Accept-Encoding`) e `Cache-Control: private, no-store, no-cache, must-revalidate` + `Pragma: no-cache` em `AuthController`, `SimulacaoController` e respostas de erro (`401`/`403`/`404`/`429`); em `RegistrosParquetController` aplica `private, no-cache, must-revalidate` + `Vary: Cookie`, preservando `ETag`/`304` apenas no cache privado do navegador.
    - `SimulacaoController` e `RegistrosParquetController` protegidos com `[Authorize]`; `POST /iniciar`, `/parar` e `/limpar` exigem `[Authorize(Roles = "Operador")]` e `[ValidarCsrf]`.
    - `AllowedHosts` restrito a `localhost;127.0.0.1;[::1]` por padrão (com `PostConfigure<HostFilteringOptions>` *fail-closed* quando não configurado); `ProxyReverso` só habilita `ForwardedHeaders` quando configurado e aceita somente `KnownProxies`/`KnownIPNetworks` explícitos; Scalar e OpenAPI mantidos restritos a `Development`.
- **Frontend Angular** (`autenticacao.service.ts`, `autenticacao.guard.ts`, `login.{ts,html,css}`, `shell.ts`, `app.{ts,html}`, `app-module.ts`, `app-routing-module.ts`, `sobre.html`, `app.spec.ts`, `login.spec.ts`):
    - Tela `/#/entrar` no tema escuro com ícones Lucide; página `/#/sobre` mantida pública; rota `/#/` protegida por `autenticacaoGuard`.
    - Cabeçalho exibe usuário conectado, badge de perfil, **Alternar** (`/#/entrar?trocar=1`) e **Sair**. Para `Visitante`, os botões de controle/limpeza são ocultados e substituídos pelo indicador *Perfil Visitante · Somente leitura*.
    - `withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' })` integrado ao `provideHttpClient()`; tratamento claro de HTTP `401` (redireciona para `/entrar?motivo=expirada`), HTTP `403` (aviso preservando dados) e preservação integral de HTTP `409` na limpeza.
- **Testes Python isolados sem bypass** (`tests/_auth_helper.py`, `tests/teste_seguranca.py` e adaptação das 6 suítes existentes): todas as suítes passaram a autenticar com usuários de teste temporários em memória via variáveis de ambiente isoladas, com cookie de sessão e cabeçalho `X-XSRF-TOKEN`.

### Revalidação completa da Etapa 5 (ambientes isolados + navegador real)

| Verificação (pós-Etapa 5) | Resultado | Duração / Evidência |
| --- | --- | --- |
| `dotnet build DadosEngenharia.Server -p:ApiOnly=true` (Debug / Release) | Aprovado | 5,14 s / 1,66 s (0 erros, 0 avisos) |
| `dotnet run -- --gerar-hash` (CLI PBKDF2-HMAC-SHA512 OWASP) | Aprovado | Exit 0 · formato `pbkdf2-sha512$220000$...` |
| `tests/teste_seguranca.py` (CLI 220k, credenciais ausentes/inválidas/duplicadas/hash < 220k/cookie forjado → 401; 401 sem bypass em Development; CSRF nativo + `sid` rejeitando double-submit forjado, token pré-login, outra sessão do mesmo usuário, alternância Visitante→Operador e logout+relogin; limitador 429 + expiração real + flood acima de `MaxEntradasLimitadorLogin=32`; `Cache-Control` private/no-store + `Vary: Cookie` em todo `/api/*`; expiração de sessão 2 s → 401; `AllowedHosts` 400; cookies `Secure; HttpOnly; SameSite=Strict` em Production) | Aprovado | 20,69 s (Exit 0) |
| `tests/teste_enriquecimento.py` | Aprovado | 2,06 s (Exit 0) |
| `tests/teste_https.py` (adaptado com sessão autenticada + 401 anônimo) | Aprovado | 4,74 s (Exit 0) |
| `tests/teste_sincronizacao.py` (adaptado com Operador + CSRF) | Aprovado | 16,36 s (Exit 0) |
| `tests/teste_travamento.py` (adaptado com Operador + CSRF · pausa 20 s, 409, retomada, 9 campos) | Aprovado | 39,72 s (Exit 0) |
| `tests/teste_concorrencia_parquet.py` (60/60 substituições Windows + ETag 304 + legado + quarentena) | Aprovado | 6,08 s (Exit 0) |
| `tests/teste_painel_otimizado.py` (`/painel`, Gzip, ETag, troca de sensor, invalidação pós-limpeza) | Aprovado | 2,58 s (Exit 0) |
| `npx ng test --watch=false` (Vitest 5.1.2) | Aprovado | **26 / 26 testes** (21 `app` + 4 `login` + 1 `sobre` · 24,74 s) |
| `npx ng build --output-path <scratch>` | Aprovado | **0 warnings** · `app` 204,77 kB · `login` 45,69 kB (6,72 s) |
| `npm audit` | Aprovado | **0 vulnerabilidades** |
| Navegador real (`http://127.0.0.1:63995` · 1280×800, 390×844 e 320×640) | Aprovado | 0 erros de console; redirect `/#/entrar`; `/#/sobre` público; 401 login inválido; Visitante somente leitura; Alternar → Operador; Logout; 0 overflow em 390 px e 320 px |
| `git diff --check` | Aprovado | Exit 0 (0 erros de whitespace) |
| Compatibilidade Linux em Docker (I-01) e testes unitários .NET (I-03) | Não executado | Fora do escopo da Etapa 5; previstos nas próximas etapas |

## 18. Evidências da Etapa 6 — Docker Compose e Validação Linux (I-01 e B-06)

Criados os artefatos de containerização multi-stage Linux e executada validação real ponta a ponta no Docker Engine `29.9.3 / linux` (Compose `v5.7.1`) em projeto isolado (`dadosengenharia_teste`), sem interferir em outros containers, redes ou volumes do host.

### Artefatos criados e ajustes para Linux

- `DadosEngenharia.Server/Dockerfile` (multi-stage: `node:24-alpine` → `dotnet/sdk:10.0` → `dotnet/aspnet:10.0`, **334,3 MB**): inclui apenas runtime .NET + bundle Angular em `wwwroot/` (sem Node.js, sem SDK, sem `curl`/`wget`), usuário não-root `1654:1654`, `tzdata` + `TZ=America/Sao_Paulo`, volume compartilhado `/var/dados_engenharia` (`chmod 770`), volume privado `/var/dados_engenharia_chaves` (`chmod 700`) e healthcheck nativo via `dotnet DadosEngenharia.Server.dll --healthcheck http://127.0.0.1:8080/healthz`.
- `Scripts_ETL/Dockerfile` (multi-stage `python:3.13-slim`, **496,9 MB** compartilhados entre `coletor` e `etl`): virtualenv `/opt/venv` com Polars e NumPy, usuário não-root `1654:1654` alinhado à API, `tzdata` + `America/Sao_Paulo` e `STOPSIGNAL SIGTERM`.
- `compose.yaml`, `deploy/caddy/Caddyfile`, `.dockerignore` e `.env.docker.example`: 4 serviços independentes (`web`, `coletor`, `etl`, `caddy`); apenas `caddy` expõe portas em loopback; `coletor` e `etl` rodam com `network_mode: none`; `web` confia explicitamente apenas na sub-rede privada do Caddy (`ProxyReverso__RedesConfiaveis__0`) e carrega credenciais fora do Git com `env_file.format: raw` (preservando os `$` nos hashes PBKDF2).
- `DadosEngenharia.Server/Program.cs`: persistência das chaves de Data Protection em `Seguranca:PastaChavesDataProtection`, endpoint mínimo `GET /healthz` e modo CLI `--healthcheck`.
- `Scripts_ETL/heartbeat.py`, `coletor_dados.py` e `processar_dados_campo.py`: tratamento de `SIGTERM` com espera interrompível (`aguardar()`) removendo heartbeats limpos em `0,36 s` (coletor) e `0,51 s` (ETL), além de `fcntl.lockf(..., 1, 0, os.SEEK_SET)` explícito.
- `tests/teste_docker_linux.py` (permanente): orquestra e valida integralmente o stack isolado Linux, incluindo sessão real de 300 s, travas cross-container, coleta de `docker stats`/disco e limpeza exclusiva de `dadosengenharia_teste`.

### Consumo real de recursos medido no Docker Linux

| Container | Imagem | RAM Repouso | CPU Repouso | PIDs Repouso | RAM Carga (300 s) | CPU Carga | PIDs Carga |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `web` (.NET 10 + Angular) | 334,3 MB | 35,78 MiB | 1,58% | 36 | 67,80 MiB | 0,29% | 34 |
| `coletor` (Python) | 496,9 MB* | 19,87 MiB | 0,08% | 16 | 20,60 MiB | 0,12% | 16 |
| `etl` (Polars + NumPy) | compart.* | 39,99 MiB | 0,08% | 19 | 60,00 MiB | 22,31% | 71 |
| `caddy` (`caddy:2-alpine`) | 87,4 MB | 15,45 MiB | 6,65% | 16 | 17,45 MiB | 0,00% | 39 |
| **Total (4 containers)** | **918,6 MB** | **111,09 MiB** | — | **87** | **165,85 MiB** | — | **160** |

Disco ao final da sessão completa de 300 s (450 leituras / 150 TXT processados): `dados_telemetria = 640 KB`; `dados_chaves = 8,0 KB` (`key-*.xml`).

### Revalidação completa da Etapa 6 (Docker Linux + regressão local)

| Verificação (pós-Etapa 6) | Resultado | Duração / Evidência |
| --- | --- | --- |
| `python -u tests/teste_docker_linux.py` (4 containers `healthy`, UID 1654, `America/Sao_Paulo`, Caddy HTTPS + 308 + cookies `Secure/HttpOnly/Strict`, Visitante 403, Operador + CSRF, trava cross-container `.NET ↔ Python` → HTTP 409, timeout cross-container → `TimeoutError` em 1,01 s, Polars/NumPy/retenção 24h/quarentena, `stop` SIGTERM coletor 0,36 s / ETL 0,51 s / falha dupla + retomada automática, **sessão real 300 s** = 304,6 s · 450 registros · 49×200 + 1×304 · 0 erros, persistência de dados e sessão/Data Protection pós-restart) | Aprovado | 7 min 23 s (Exit 0) |
| `dotnet build DadosEngenharia.Server -p:ApiOnly=true` (Debug / Release) | Aprovado | 7,31 s / 1,99 s (0 erros, 0 avisos) |
| 7 suítes Python locais (`teste_seguranca.py` 23,64 s · `teste_enriquecimento.py` 2,44 s · `teste_https.py` 5,52 s · `teste_sincronizacao.py` 16,17 s · `teste_travamento.py` 38,22 s · `teste_concorrencia_parquet.py` 7,05 s · `teste_painel_otimizado.py` 3,70 s) | 7 / 7 Aprovadas | 96,74 s total (Exit 0) |
| `npx ng test --watch=false` (Vitest 5.1.2) | Aprovado | **26 / 26 testes** (28,20 s) |
| `npx ng build --output-path <scratch>` + `npm audit` | Aprovado | **0 warnings** (8,14 s) · **0 vulnerabilidades** |
| Isolamento de containers externos e limpeza exclusiva de `dadosengenharia_teste` | Verificado | 0 alterações em outros projetos · 0 volumes residuais de teste |
| `git diff --check` | Aprovado | Exit 0 (0 erros de whitespace) |

## 19. Evidências da Etapa 7 — Testes Unitários .NET com xUnit (I-03)

Criado o projeto `DadosEngenharia.Server.Tests` (xUnit 2.9.3 + `coverlet.collector` 6.0.4), integrado à solução `DadosEngenharia.slnx` e vinculado via `InternalsVisibleTo` sem refatorações invasivas ou alteração de contratos da API.

### Estrutura criada e cenários cobertos (39 testes)

- `DadosEngenharia.Server.Tests/Suporte/AmbienteTesteIsolado.cs`: `RelogioFalso : TimeProvider` (thread-safe, sem `Thread.Sleep`) e `PastaTesteIsolada : IDisposable` (pasta temporária única por teste).
- `MonitorSimulacaoTests.cs` (**13 casos**): início com ambos online (300 s), bloqueio de início com coletor/ETL/ambos offline, conclusão exata aos 300 s sem reinício automático + novo início explícito, início idempotente, limite exato de expiração de heartbeat (`10,000 s` online vs `10,001 s` offline), falhas individuais (coletor e ETL) com congelamento e retomada, falha simultânea + recuperação parcial mantendo pausa + preservação de frações de segundo (`ticks`), parada manual cancelando retomada, limpeza durante pausa (400 em execução, HTTP `409 Conflict` cross-process no Windows e Linux preservando `simulacao.restante`/Parquet/TXT, 200 cancelando retomada) e proteção contra relógio adiantado.
- `HashSenhaTests.cs` (**17 casos**): geração PBKDF2-HMAC-SHA512 ≥ 220.000 iterações com salts distintos, validação de entradas inválidas/malformadas/hash < 220k/salt curto/chave curta, `EqualizarTempoVerificacao`, `ServicoAutenticacao` (perfis válidos, case-insensitive, fallback de exibição, rejeição de inválidos e duplicados, `sid` único), `ProvedorDadosSessaoCsrf` (anônimo, autenticado, cross-session e pós-logout) e `OpcoesAutenticacao`.
- `LimitadorTentativasLoginTests.cs` (**4 casos**): contagem e bloqueio com `SegundosRestantes`, expiração determinística via `RelogioFalso`, `LimparUsuario`, flood de 100 usuários longos respeitando `MaxEntradasLimitadorLogin=32` e preservando bloqueio por IP, e tentativas concorrentes em 16 tarefas paralelas (`Task.WhenAll`).
- `RepositorioParquetTests.cs` (**5 casos**): limites (15 últimos decrescentes, 30 gráfico crescentes), ordenação `pt-BR`, fallback, `ETag` 304, cache por versão, invalidação por publicação/remoção/`InvalidarCache()`, compatibilidade com Parquet legado de 7 colunas, preservação simultânea de `Valor = null` e `ValorReferencia = 0.0`, e 12 leituras paralelas concorrentes.

### Cobertura de código medida (`coverlet.collector` · Cobertura)

| Classe / Componente | Cobertura de Linhas | Cobertura de Branches |
| --- | --- | --- |
| `MonitorSimulacao` (máquina de estados + `StatusSimulacao`) | **100,0%** | **100,0%** |
| `HashSenha` | **100,0%** | **100,0%** |
| `ServicoAutenticacao` | **100,0%** | **95,8%** |
| `ProvedorDadosSessaoCsrf` | **100,0%** | 58,3% |
| `OpcoesAutenticacao` · `PerfisAcesso` · `ArmazenamentoDados` | **100,0%** | **100,0%** / 50,0% |
| `LimitadorTentativasLogin` | **95,5%** | **80,6%** |
| `RepositorioParquet` (`ObterPainelAsync` / `ObterTodosRegistrosAsync` / `IndexarParquetAsync` / `ObterOuIndexarAsync`) | **100% / 100% / 100% / 90,0%** | **100% / 100% / 74,3% / 93,8%** |
| `SimulacaoController` · `TravaDados` | 61,3% · 72,7% | 83,3% · 50,0% |
| Total assembly `DadosEngenharia.Server` (inclui `Program.cs`, código gerado OpenAPI e controllers cobertos em integração Python) | 50,9% | 42,5% |

### Revalidação completa da Etapa 7 (Windows + Docker Linux + regressão)

| Verificação (pós-Etapa 7) | Resultado | Duração / Evidência |
| --- | --- | --- |
| `dotnet test DadosEngenharia.Server.Tests` — Windows (Debug e Release + cobertura) | Aprovado | **39 / 39** (3 s · 0 avisos, 0 erros) |
| `dotnet test DadosEngenharia.Server.Tests` — Docker Linux (`mcr.microsoft.com/dotnet/sdk:10.0`, incl. HTTP 409 POSIX cross-process) | Aprovado | **39 / 39** (5 s · 0 avisos, 0 erros) |
| 7 suítes Python locais (`teste_seguranca` 23,50 s · `teste_enriquecimento` 2,28 s · `teste_https` 4,82 s · `teste_sincronizacao` 14,67 s · `teste_travamento` 37,16 s · `teste_concorrencia_parquet` 5,43 s · `teste_painel_otimizado` 2,97 s) | 7 / 7 Aprovadas | 90,83 s total (Exit 0) |
| `npx ng test --watch=false` + `npx ng build` + `npm audit` | Aprovado | **26 / 26 testes** (34,56 s) · **0 warnings** · **0 vulnerabilidades** |
| `git diff --check` | Aprovado | Exit 0 (0 erros de whitespace) |

## 20. Evidências das Etapas 9 e 9.1 — Auditoria e Preparação para Publicação Pública

Conduzida auditoria completa (histórico Git, segredos, configurações, dependências, documentação e links) e aplicada higienização para publicação em repositório público no GitHub com duas branches permanentes (`main` e `develop`), sem reescrever histórico, sem criar `LICENSE` antecipadamente e sem criar workflows ainda.

- **Documentação pública e segurança:** criados `README.md` (com fluxogramas Mermaid, benchmark 129.600 linhas, resultados reais e 3 capturas reais em `Docs/Manual/assets/capturas/`), `SECURITY.md` e `.gitleaksignore` (restrito aos 2 falsos positivos individualmente confirmados).
- **Higienização e HTMLs corrigidos:** removidos detalhes operacionais de outro projeto, notas de créditos/faturamento e caminhos absolutos locais dos manuais públicos; corrigidos `03-GitHub-Actions.html`, `Etapas-Desenvolvimento.html` e `Docs/Guia.html` (1 único `<!doctype html>` válido, preservando todos os fluxogramas SVG coloridos com caixas, setas e losango Quality Gate).
- **Configuração e dependências:** `Scripts_ETL/requirements.txt` fixado em `polars==2.2.0` e `numpy==2.5.5` (`pip-audit` com 0 vulnerabilidades); `cli.analytics: false` em `angular.json`; `DadosEngenharia.client/README.md` atualizado; `.gitignore` e `.dockerignore` reforçados (incluindo arquivos locais de apoio, `TestResults/`, `coverage/` e `.pytest_cache/`).

## 21. Evidências da Etapa 10.1 — Hardening de Segurança dos Dockerfiles (SonarQube Cloud)

Corrigidas integralmente na branch `fix/sonar-docker-security` do repositório público as seis ocorrências de segurança apontadas pelo SonarQube Cloud nos Dockerfiles, sem silenciar regras, sem `chmod 777` e preservando compatibilidade entre Windows e Linux.

| # | Arquivo / Ocorrência | Antes | Depois |
| --- | --- | --- | --- |
| 1 | `DadosEngenharia.Server/Dockerfile` (L8 · lifecycle scripts npm) | `RUN npm ci --no-audit --no-fund` | `RUN npm ci --ignore-scripts --no-audit --no-fund` |
| 2–3 | `DadosEngenharia.Server/Dockerfile` (L11 · `npx` sob demanda e versão) | `RUN npx ng build --configuration production` | `RUN ./node_modules/.bin/ng build --configuration production` |
| 4–5 | `Scripts_ETL/Dockerfile` (L11 · wheels binários e lock com hash) | `RUN pip install --no-cache-dir -r requirements.txt` | `RUN pip install --no-cache-dir --require-hashes --only-binary :all: -r requirements.txt` + hashes SHA-256 oficiais de `numpy==2.5.5`, `polars==2.2.0` e `polars-runtime-32==2.2.0` |
| 6 | `Scripts_ETL/Dockerfile` (L27 · imutabilidade de recursos copiados) | `COPY --chown=1654:1654 heartbeat.py ... ./` | `COPY --chown=root:root --chmod=0444 heartbeat.py ... ./` (e `/app` em `DadosEngenharia.Server/Dockerfile` com `--chown=root:root` + `chmod -R u=rwX,go=rX /app`) |

- **Build Docker sem cache:** `docker compose build --no-cache web etl` aprovado (`dadosengenharia-web:local` 340,6 MB · `dadosengenharia-etl:local` 496,9 MB).
- **Permissões em runtime:** ambos os containers executam como `uid=1654(app)`, bloqueiam criação/edição/`chmod` em `/app` e `/opt/venv` (`Permission denied` / `Operation not permitted`) e preservam escrita em `/var/dados_engenharia` (`770`) e `/var/dados_engenharia_chaves` (`700`).
- **Regressão completa e auditorias:** suíte Docker Linux completa aprovada com sessão real de 300 s (`304,2 s`, 450 registros, 0 erros HTTP), **39/39** xUnit .NET, **26/26** Vitest Angular + build sem avisos, **7/7** suítes Python locais com venv instalado via `--require-hashes --only-binary :all:` no Windows, `npm audit`, `pip-audit --strict --require-hashes` e auditoria NuGet com **0 vulnerabilidades**.

## 22. Evidências da Etapa 10.2 — Acessibilidade WCAG 2-A (SonarQube Cloud)

Corrigida na branch `fix/sonar-docker-security` do repositório público a ocorrência de acessibilidade (Reliability · Medium · WCAG 2-A) em `DadosEngenharia.client/src/app/grafico-telemetria.html` e revisados todos os demais formulários da aplicação (`login.html`, `app.html` e `sobre.html`), sem silenciar regras do Sonar.

- **Seletor do gráfico (`grafico-telemetria.html` / `.ts` / `.css`):** adicionado identificador único por instância (`seletor-sensor-<n>`) e associação explícita `<label class="seletor-label" for="{{ seletorId }}">Sensor</label>` ↔ `<select id="{{ seletorId }}" ...>`, com foco visível (`:focus-visible`) e `max-width: 100%` no `<canvas>` para telas estreitas.
- **Revisão das demais telas:** em `login.html` / `login.ts`, os campos `usuario` e `senha` passaram a usar associação explícita `for`/`id` únicos por instância (`login-usuario-<n>` e `login-senha-<n>`) e atributos de ergonomia (`autocorrect="off"`, `autocapitalize="none"`, `spellcheck="false"` no usuário). `app.html` e `sobre.html` não possuem outros campos de formulário.
- **Testes e validação visual:** adicionados testes automatizados de acessibilidade (inclusive múltiplas instâncias simultâneas) em `app.spec.ts` e `login.spec.ts` — **28/28 testes Angular aprovados**, build de produção com **0 avisos** e validação real no navegador em **1280×800**, **390×844** e **320×640** com **0 erros** e **0 overflow horizontal**.

## 23. Evidências da Etapa 11 — Integração Contínua (GitHub Actions e SonarQube Cloud)

Implementada na branch `ci/github-actions-sonar` do repositório público a pipeline completa de CI, homologação Docker Linux e análise multi-linguagem no SonarQube Cloud (`Weiderson_DadosEngenharia`, organização confirmada `weiderson`), compatível com `fix/sonar-docker-security` e sem publicar no GHCR ou realizar deploy nesta etapa.

- **Workflows criados:** `.github/workflows/ci.yml` (jobs `escopo`, `backend-dotnet`, `frontend-angular`, `python-etl`, `docker-homologacao`, `sonarqube-cloud` e portão consolidado `CI · Portão de Qualidade`) e `.github/workflows/homologacao-completa.yml` (sessão manual de 300 s reais com upload de evidências e limpeza garantida).
- **Segurança e governança da pipeline:** todas as Actions fixadas por commit SHA de 40 caracteres, permissões mínimas (`contents: read`), `timeout-minutes` em todos os jobs, cancelamento de PRs obsoletos, sem `pull_request_target`, sem exposição de `SONAR_TOKEN` em PRs externos e detecção de alterações exclusivamente documentais sem travar checks obrigatórios.
- **Validações locais reais:** `actionlint 1.7.12` (**0 erros** nos 2 workflows), `PyYAML` (sintaxe válida), `docker compose config --quiet` (OK), .NET **39/39** xUnit + `coverage.opencover.xml` + 0 vulnerabilidades NuGet, Angular `npm ci --ignore-scripts` + `npm audit` (0 vulnerabilidades) + Vitest com `@vitest/coverage-v8` gerando `lcov.info` + build de produção sem avisos, e **7/7** suítes Python com cobertura combinada de subprocessos gerando `coverage.xml` (**88%** em `Scripts_ETL/`: `coletor_dados.py` 86%, `heartbeat.py` 90%, `processar_dados_campo.py` 87%).

## 24. Evidências das Etapas 11.1 e 11.2 — Incidente Real do PR #1 e Revisão de Escopo

Corrigidas na branch `ci/github-actions-sonar` (integradas na `develop` via PR #1 com GitHub Actions aprovado) as falhas reais observadas na execução do PR #1 (`run 52281360857` → `develop`), os 3 alertas Medium de segurança do SonarQube Cloud nos workflows e o apontamento do CodeAnt sobre `.gitleaksignore`, sem silenciar regras.

- **Problema 1 (`tests/teste_https.py` L75 · Kestrel TLS no Linux):** reproduzida em Linux (`mcr.microsoft.com/dotnet/sdk:10.0`) condição de corrida no startup entre o bind HTTP e o carregamento do certificado TLS: em 15 execuções, 5 retornaram `(200, None)` em vez de `(307, 'https://127.0.0.1:<porta>/api/auth/sessao')`. Corrigido via `ConfiguracaoHttps.cs` + `AddHttpsRedirection` em `Program.cs` (com 3 novos testes xUnit em `ConfiguracaoHttpsTests.cs`) e mensagens detalhadas + espera de socket HTTPS em `tests/teste_https.py`. Revalidação Linux sob estresse sem espera TLS: **0/15 falhas**.
- **Problema 2 (SonarQube Cloud · 3 ocorrências Medium em workflows):** incorporado `Scripts_ETL/requirements.txt` com hashes SHA-256, criado `.github/requirements-ci-tools.txt` (28 pacotes diretos e transitivos de `pip-audit==2.10.1` e `coverage==7.18.0` com hashes SHA-256) e removidos todos os fallbacks sem `--require-hashes --only-binary :all:` em `ci.yml` e `homologacao-completa.yml`.
- **Problema 3 (Portão `ci-status`) e Etapa 11.2 (CodeAnt):** confirmado que `ci-status` bloqueou exclusivamente pela falha de `python-etl` enquanto `sonarqube-cloud` ficou `skipped` em PR para `develop`; removido `.gitleaksignore` da lista de arquivos exclusivamente documentais em `ci.yml`.
- **Consolidação (Etapa 11.3):** integradas `origin/develop` (`3fbedc4`) e `fix/sonar-docker-security` (`1acb226`) com regressão completa consolidada: **42/42** xUnit .NET, **28/28** Vitest Angular + LCOV + build sem avisos, **7/7** suítes Python, homologação Docker Linux, `actionlint` e documentação do Quality Gate Sonar × Portão da CI com fluxograma Mermaid renderizado em SVG offline.

## 25. Evidências das Etapas 12 e 13 — Cobertura no SonarQube Cloud e Proteção de Origem da `main`

- **Etapa 12 (PRs #6 e #7 · Quality Gate e cobertura):** concluída a migração do SonarQube Cloud de *Automatic Analysis* para GitHub Actions (`SONAR_TOKEN`). Após a primeira análise do PR #6 apontar 76,4% de cobertura em código novo (mínimo 80%), foram adicionados testes de inicialização real com `WebApplicationFactory` (`InicializacaoAplicacaoTests.cs`) e configurada `sonar.coverage.exclusions="tests/**,DadosEngenharia.client/src/**/*.spec.ts"` para não penalizar scripts de teste na conta de cobertura. O Quality Gate foi aprovado oficialmente na `main`.
- **Etapa 13 (PR #10 · `validar-origem-main.yml`):** implementado e integrado na `main` (commit `1098cee`, execução #21 aprovada) o workflow independente `CI · Validar origem da branch` (`permissions: {}`, sem checkout ou segredos), aceitando exclusivamente Pull Requests originados de `develop` do próprio repositório. Pendente apenas incluí-lo como segundo check obrigatório na ruleset `Protecao-main`.

## 26. Evidências da Etapa 14 — Revisão dos 12 Avisos da Execução #21, Regressão Completa e Prontidão AWS

Na branch isolada `fix/ci-warnings-security` (criada em worktree separado a partir de `origin/develop` `b1f9ad4`), foram inspecionadas todas as 12 anotações de aviso da execução #21 (`52360294684`, commit `1098cee`) sem silenciar regras (`NOSONAR`) nem reduzir critérios de qualidade:

| Grupo (Qtd.) | Arquivo / Regra | Correção ou justificativa técnica | Situação local |
| --- | --- | --- | --- |
| Cache `pip` inexistente (2) | `.github/workflows/ci.yml` (e `homologacao-completa.yml`) | Removido `--no-cache-dir` nos comandos `pip install` do runner (mantendo `--require-hashes --only-binary :all:` no CI e mantendo `--no-cache-dir` no `Scripts_ETL/Dockerfile`). | Validado (Linux: 15 arquivos em `~/.cache/pip`) |
| Operações assíncronas (5) | `DadosEngenharia.Server/Program.cs` (`S6966`) | CLI `--gerar-hash` extraído para `UtilitarioHashCli.cs` com `ReadLineAsync`, `WriteAsync` e `WriteLineAsync`; `app.Run()` alterado para `await app.RunAsync()`. | Corrigido · 0 avisos (100% linhas em `UtilitarioHashCli`) |
| Liberação de travas (2) | `DadosEngenharia.Server/TravaDados.cs` (`S2222`) | Refatorado `TravaDados.Adquirir` para `TravaDados.Executar(...)` com `SemaphoreSlim.Wait`/`Release` em `try/finally` no mesmo método; compilação única no job `sonarqube-cloud`. | Corrigido · 0 avisos (3 novos testes em `TravaDadosTests`) |
| Cookies `HttpOnly` (2) e `Secure` (1) | `DadosEngenharia.Server/Seguranca/ValidarCsrfAttribute.cs:47` (`S3330`, `S2092`) | **Comportamento intencional documentado:** refere-se exclusivamente ao cookie `XSRF-TOKEN` legível pelo `withXsrfConfiguration` do Angular (`HttpOnly = false`; `Secure = true` em produção/HTTPS e condicional em HTTP local). Os cookies `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` permanecem estritamente `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção. | Mantido sem `NOSONAR` · validado em teste |

- **Regressão completa local (Etapa 14):** build .NET Debug e Release (**0 avisos, 0 erros**); **54/54 xUnit** no Windows (3 s) e no Docker Linux (5 s, OpenCover `75,16%` linhas / `56,6%` branches global; `UtilitarioHashCli.cs` e `SimulacaoController.cs` com **100%**); **0 vulnerabilidades** em NuGet, npm e `pip-audit`; **28/28 Vitest Angular** (LCOV `91,0%` linhas) + build de produção (`365,70 kB`, 0 warnings); **7/7 suítes Python** (cobertura `88%`); `actionlint` com **0 erros** nos 3 workflows.
- **Benchmark 129.600 linhas revalidado:** `/api/registrosparquet/painel` manteve **10,55 KB** bruto / **1,38 KB** gzip (vs 27,24 MB / 3,07 MB legado), `warm_switch_avg_ms = 3,69 ms`, `etag_304_avg_ms = 2,33 ms` e redução de 62,9% de CPU.
- **Homologação Docker Linux completa (300 s reais):** aprovada em **304,1 s** com **450 registros**, **150 TXT**, **49 HTTP 200**, **1 HTTP 304**, **0 erros HTTP**, **170,48 MiB** RAM em repouso / **205,97 MiB** em carga, travas cross-container (HTTP 409 e `TimeoutError` em 1,03 s), retomada automática e persistência pós-restart.
- **Navegador real (1280×800, 390×844 e 320×640):** 0 erros de console e 0 overflow horizontal de página; `/#/sobre` público, login inválido (401), Visitante (somente leitura), Operador (iniciar, gráfico com referência/desvio, troca de sensor, parar e limpar) validados. Observado achado menor em redimensionamento dinâmico para `320×640` (atributo HTML `width` do `<canvas>` permaneceu `1158` enquanto o CSS encolheu para `215 px`).
- **Prontidão AWS (preliminar):** mapeadas pendências P0 antes do primeiro deploy (separação `.env` de interpolação × `.env.docker` de segredos, parametrização do `Host: localhost` no healthcheck do Caddy, override de portas 80/443 ou rede compartilhada, medição real de 24 h na EC2 e configuração de AWS Budgets/Security Group/IMDSv2) e P1 (rotação de logs, limites de recursos, expurgo de `processados/` e `quarentena/`, headers HSTS/CSP e publicação GHCR por digest).

## 27. Evidências da Etapa 15 — Avisos Restantes e Duplicidade na Execução #25 (`4d9a713`)

A execução #25 da `main` (run `52376469352`, commit `4d9a713`) confirmou o encerramento oficial dos 9 avisos corrigidos na Etapa 14 (cache `pip`, `S6966` e `S2222`), deixando apenas 3 avisos distintos no job `sonarqube-cloud`, impressos em duplicidade (6 anotações). Na branch isolada `fix/sonar-remaining-warnings`:

- **`DadosEngenharia.Server.Tests/HashSenhaTests.cs:52` (`S2699`):** adicionadas asserções explícitas e idiomáticas (`Record.Exception(...)` + `Assert.Null(...)`) validando que `EqualizarTempoVerificacao` executa sem lançar exceção para senha vazia e preenchida.
- **`DadosEngenharia.Server/Seguranca/ValidarCsrfAttribute.cs:47` (`S3330` e `S2092`):** mantidos sem `NOSONAR` nem redução de segurança — `XSRF-TOKEN` transporta o `RequestToken` legível pelo `withXsrfConfiguration` do Angular (`HttpOnly = false`) e aplica `Secure = true` em produção e HTTPS (condicional apenas em HTTP loopback de desenvolvimento). Os cookies sensíveis `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` permanecem com `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção. Ampliadas as asserções de cookies em `InicializacaoAplicacaoTests.cs` para Development HTTP, Development HTTPS e Production HTTPS.
- **Duplicidade de avisos no GitHub Actions:** confirmado no log bruto da execução #25 que houve compilação única (`3 Warning(s)`), mas o `ConsoleLogger` do MSBuild repetiu os avisos após `Build succeeded.` e o *problem matcher* do `actions/setup-dotnet` criou duas anotações por diagnóstico. Validado em container Linux `.NET 10` que `dotnet build -clp:NoSummary` ainda repete o resumo (pois a CLI anexa `-clp:Summary`), enquanto `dotnet msbuild ... -clp:NoSummary -nologo` emite cada aviso exatamente uma vez. Aplicado em `backend-dotnet` e `sonarqube-cloud` de `.github/workflows/ci.yml`.
- **Regressão local completa:** build .NET Debug e Release (0 erros, 0 avisos); **54/54 xUnit** no Windows (4 s) e no Docker Linux via `dotnet msbuild -clp:NoSummary` + `dotnet test --no-build` (5 s); **28/28 Vitest Angular** + build de produção sem avisos + `npm audit` (0 vulnerabilidades); **7/7 suítes Python** + `pip-audit` (0 vulnerabilidades); homologação Docker Linux (`teste_docker_linux.py --pular-300s`: 4 containers `healthy`, Caddy HTTPS, cookies, CSRF, 409, timeout 1,38 s, retomada e persistência); `actionlint` (0 erros) e `git diff --check` (0 erros). Confirmação oficial pendente de execução no GitHub Actions e SonarQube Cloud.

## 28. Evidências da Etapa 16 — Revisão Final de Segurança e Alertas `S2092` / `S3330` (Execução #29 · `c510ab2`)

Após o PR #14, a execução #29 da `main` (run `52413554452`, commit `c510ab2`) confirmou oficialmente a evolução de **12 → 6 → 2 avisos**, com Quality Gate e todos os jobs aprovados. Na branch isolada `fix/sonar-cookie-security`, foi conduzida revisão técnica independente dos dois *Security Hotspots* restantes em `DadosEngenharia.Server/Seguranca/ValidarCsrfAttribute.cs:47`:

- **`S3330` (`HttpOnly`) e `S2092` (`Secure`):** confrontados com a documentação oficial de Angular (`withXsrfConfiguration`), ASP.NET Core (*Prevent XSRF/CSRF attacks in ASP.NET Core*), OWASP (*CSRF Prevention Cheat Sheet*) e SonarSource. Confirmado que `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` permanecem sempre `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção; apenas o cookie de transporte `XSRF-TOKEN` exige `HttpOnly = false` para leitura pelo Angular e `Secure` condicional apenas em HTTP loopback local de desenvolvimento (sempre `Secure = true` em produção e HTTPS). Implementação preservada sem `NOSONAR`, sem desabilitar regras e sem alterar o padrão nativo dos frameworks; fornecido procedimento e texto exato para revisão manual (*Safe*) no SonarQube Cloud.
- **Ampliação de testes (`InicializacaoAplicacaoTests.cs` e `TimeProvider` em `AuthController.cs`):** adicionados três testes independentes em `Production` HTTPS com descarte explícito (`using`) de todos os `HttpResponseMessage`: (1) atributos do cookie de sessão, rotação de `XSRF-TOKEN` e rejeição de CSRF ausente/inválido/pré-login (`400`) × aceitação de CSRF válido (`200`); (2) logout com descarte do cookie de sessão (`expires=Thu, 01 Jan 1970`), bloqueio de acesso (`401`) e bloqueio de reuso do token anterior (`400`); (3) prova determinística de `SlidingExpiration = false` via `TimeProvider`/`RelogioFalso` (sem `Task.Delay`): avanço de 20 min em sessão de 30 min mantendo `200 OK` sem reemissão de cookie, seguido de +11 min (total 31 min) retornando `401 Unauthorized`.
- **Validações completas executadas na Etapa 16:** build .NET Debug e Release (0 erros, 0 avisos); **57/57 xUnit** no Windows (4 s, OpenCover) e no Docker Linux (5 s); **0 vulnerabilidades** (NuGet, npm e `pip-audit`); **28/28 Vitest Angular** + LCOV + build de produção (`365,70 kB`, 0 warnings, 0 sinks XSS no código Angular); **7/7 suítes Python**; **homologação Docker Linux completa de 300 s reais** (`304,6 s`, 450 registros, 150 TXT, 49 HTTP 200, 1 HTTP 304, 0 erros HTTP, `132,12 MiB` repouso / `165,97 MiB` carga); `actionlint` (0 erros); auditoria HTML/links (21 arquivos, 0 erros) + validação visual dos manuais em `1280×800`, `390×844` e `320×640` (0 erros de console, 100% offline, 0 overflow de página); `git diff --check` (0 erros).

## 29. Evidências da Etapa 16.2 — Eliminação de `S2092` e `S3330` com Token CSRF em Memória (Execução #33 · `52889e5`)

Após a integração das Etapas 16 e 16.1 na `main` (PR #16, execução #33, run `52512909840`, commit `52889e5`), restavam apenas 2 avisos (`S2092` e `S3330`) em `ValidarCsrfAttribute.cs:47`, ambos originados pelo cookie legível por JavaScript `XSRF-TOKEN`. Na branch isolada `fix/sonar-zero-cookie-warnings`, foram comparadas quatro opções (manter `XSRF-TOKEN`, HTTPS obrigatório em dev, token em memória via JSON + `HttpInterceptor` e `Sec-Fetch-Site` isolado) e implementada a opção C por elevar a segurança, simplificar o backend e eliminar os dois alertas sem qualquer supressão:

- **Backend (.NET):** removido `NomeCookieLegivel` e a chamada `Response.Cookies.Append` de `ValidarCsrfAttribute.cs`; `CookiesCsrf.Emitir` retorna somente o `RequestToken` do `IAntiforgery`. Em `AuthController.cs`, removido `IWebHostEnvironment` não utilizado e incluído `csrfToken` em `RespostaSessao`, de modo que `/api/auth/csrf`, `/api/auth/sessao`, `/api/auth/login` e `/api/auth/logout` entregam o token rotacionado no corpo JSON. Apenas os cookies `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` são emitidos, ambos `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção.
- **Frontend (Angular):** criado `DadosEngenharia.client/src/app/csrf.interceptor.ts` (envia `X-XSRF-TOKEN` exclusivamente em métodos mutantes de mesma origem para `/api/*`, bloqueia URLs externas e `//...`, impede encaminhamento sem token válido retornando `HttpErrorResponse` controlado com `CSRF_INDISPONIVEL` e sem loop de retentativa); atualizado `AutenticacaoService` para manter o token somente em memória (nunca em `localStorage`, `sessionStorage` ou `document.cookie`), validar payloads em tempo de execução, limpar token anterior se a nova resposta não trouxer token válido, preservar token anônimo válido pós-logout, controlar geração de sessão (`geracaoSessao`) contra respostas atrasadas e deduplicar chamadas simultâneas via `shareReplay(1)`; atualizado `app-module.ts` para `provideHttpClient(withNoXsrfProtection(), withInterceptors([csrfInterceptor]))`; adicionados 9 testes em `csrf.interceptor.spec.ts`.
- **Verificação local do analisador Sonar:** executado `SonarAnalyzer.CSharp 10.*` em container Linux (mesma família do `csharpenterprise 10.38.0.16364` da execução #33) antes e depois da mudança — **antes:** 2 avisos (`S2092` e `S3330` em `ValidarCsrfAttribute.cs:47`); **depois:** **0 avisos** em `ValidarCsrfAttribute.cs`, sem `NOSONAR`, `SuppressMessage` ou exclusões.
- **Regressão local completa (Etapa 16.2):** build .NET Debug e Release (0 erros, 0 avisos); **57/57 xUnit** no Windows (5 s, OpenCover: `CookiesCsrf` 100%, `ValidarCsrfAttribute` 100%, `RespostaSessao` 100%, `AuthController.Logout` 100%) e no Docker Linux (6 s); **0 vulnerabilidades** (NuGet, npm e `pip-audit`); **37/37 Vitest Angular** (LCOV `92,6%` linhas · `autenticacao.service.ts` 100%, `csrf.interceptor.ts` 100%) + build de produção (`370,27 kB`, 0 warnings); **7/7 suítes Python** (1m48s, incluindo `teste_seguranca.py` validando ausência de `XSRF-TOKEN`); **homologação Docker Linux completa de 300 s reais** (`304,5 s`, 450 registros, 150 TXT, 49 HTTP 200, 1 HTTP 304, 0 erros HTTP, `133,86 MiB` repouso / `170,93 MiB` carga, trava 409 e timeout 1,11 s); `actionlint` (0 erros nos 3 workflows).
- **Validação em navegador real (`1280×800`, `390×844` e `320×640`):** validados `#/sobre` público, login inválido (401), Visitante (somente leitura) + logout, Operador (`Iniciar Simulação`, gráfico, troca de sensor, recarga completa da SPA com reidratação automática do token via `/api/auth/sessao`, `Parar Simulação`, `Limpar Dados` e logout final), 0 erros inesperados de console e 0 overflow horizontal nas três resoluções. Confirmação oficial do zeramento dos avisos pendente de execução na pipeline GitHub Actions + SonarQube Cloud após o merge.

## 30. Evidências da Etapa 16.3 — Correção das 13 Ocorrências do Código Completo (Execução #43 · `8969f6e`)

A execução #43 da `main` (PR #18, commit `8969f6e`) aprovou o Quality Gate (**96,2%** cobertura no código novo, **0,0%** duplicação no código novo, **81,6%** cobertura global e **0 Security Hotspots**). Na branch isolada `fix/sonar-quality`, foram corrigidas todas as **13 ocorrências abertas** no código completo sem `NOSONAR`, `SuppressMessage`, `#pragma` ou exclusões:

- **Segurança — TLS e sub-rede em `tests/teste_docker_linux.py` (4 ocorrências · `S4830` ×2, `S5527`, `S1313`):** substituído `ClienteHttpsInseguro` (`ssl.CERT_NONE` / `check_hostname = False`) por `ClienteHttpsConfiavel` (preservando o reaproveitamento de `ClienteAutenticado` do PR #19) com `ssl.create_default_context(cafile=...)` alimentado apenas pelo certificado público raiz da CA interna do Caddy (`/data/caddy/pki/authorities/local/root.crt`) gravado em `TemporaryDirectory`; adicionado teste isolado e determinístico no cliente Python comprovando aceitação de CA confiável + `localhost`, rejeição de CA não confiável (`SSLCertVerificationError` de emissor) e rejeição de hostname incompatível pelo próprio cliente (`SSLCertVerificationError`, `verify_code=62` · `X509_V_ERR_HOSTNAME_MISMATCH`), além da validação contra o Caddy real; removida a sub-rede fixa `172.30.241.0/24` em favor de seleção aleatória de `/24` livre via IPAM do Docker com sufixo único de sonda, retentativa em corrida `Pool overlaps`, limpeza garantida em `finally` e suporte a `DADOS_PROXY_SUBNET`.
- **Confiabilidade — comparações decimais em testes Python (8 ocorrências · `S1244`):** criado `tests/_comparacao.py` (`math.isclose` com `rel_tol=1e-9` e `abs_tol=1e-9`, rejeição de `NaN`/infinitos/não numéricos e testes de limite) aplicado em `teste_concorrencia_parquet.py` (4), `teste_docker_linux.py` (3) e `teste_painel_otimizado.py` (1 + comparação negativa `-0.75`).
- **Manutenibilidade — logging estruturado em `ServicoAutenticacao.cs` (1 ocorrência · `CA1873`):** classe convertida para `partial` com métodos estáticos `[LoggerMessage]` gerados em tempo de compilação, mantendo níveis, mensagens e proteção contra vazamento de credenciais; adicionado teste xUnit dedicado em `HashSenhaTests.cs`.
- **Regressão local completa (Etapa 16.3):** analisadores Roslyn `CA1873` + `SonarAnalyzer.CSharp 10.*` (**0 avisos**); build .NET Debug e Release (0 erros, 0 avisos); **58/58 xUnit** no Windows (9 s, OpenCover `ServicoAutenticacao` **100%** linhas) e no Docker Linux (9 s); NuGet audit (0 vulnerabilidades); **38/38 Vitest Angular** (LCOV **92,7%** linhas / 82,7% branches) + build de produção (`370,35 kB`, 0 warnings) + `npm audit` (0 vulnerabilidades); `pip-audit` (0 vulnerabilidades) + **7/7 suítes Python** (cobertura XML **88%**); **homologação Docker Linux completa de 300 s reais** (`304,6 s`, 450 registros, 150 TXT, 49 HTTP 200, 1 HTTP 304, 0 erros HTTP, sub-rede dinâmica `172.21.62.0/24`, zero redes órfãs, validação TLS estrita no cliente com `verify_code=62` e contra o Caddy, `167,57 MiB` repouso / `205,84 MiB` carga); `actionlint` (0 erros nos 3 workflows). Confirmação oficial do encerramento das 13 ocorrências pendente da execução no SonarQube Cloud após o merge.

## 31. Consolidação Oficial — PR #20, PR #21, CI #48 e SonarQube Cloud (29/12/2026)

As correções da Etapa 16.3 foram integradas em `develop` e promovidas para `main` com validação completa no GitHub Actions e confirmação oficial no [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia):

- **[PR #20](https://github.com/Weiderson/DadosEngenharia/pull/20) (`fix/sonar-quality → develop` · commit `0a78cee`):** CI #45 aprovada após incluir o commit complementar `87029e0`, que verifica se a imagem `dadosengenharia-etl:local` existe e executa `docker compose build etl` antes da validação TLS isolada em `tests/teste_docker_linux.py`.
- **[PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) (`develop → main` · commit `e0233fe`):** CI #47 e Quality Gate aprovados, sincronizando `main` e `develop` em conteúdo equivalente.
- **Execução pós-merge [GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525):** concluída com sucesso em **7 minutos e 35 segundos**, validando backend .NET 10, frontend Angular, suítes Python/ETL, homologação Docker Linux completa de 300 s, HTTPS/CSRF, SonarQube Cloud e `CI · Portão de Qualidade`.

| Indicador oficial no SonarQube Cloud | Antes (Execução #43) | Depois do PR #21 (29/12/2026) |
| --- | --- | --- |
| Quality Gate | Aprovado | Aprovado |
| Apontamentos abertos ou confirmados | 13 | **0** |
| Novos apontamentos / Novos Security Hotspots | 0 / 0 | **0 / 0** |
| Cobertura do código novo | 96,2% | **100%** |
| Cobertura geral (Overall Code) | 81,6% | **81,5%** |
| Duplicação do código novo / geral | 0% / 0,3% | **0% / 0,3%** |

- **Nota sobre a cobertura geral (`81,6% → 81,5%`):** a média global pondera todas as linhas e condições executáveis do repositório; alterações no total de linhas ou condições avaliadas podem deslocar a média em décimos de ponto percentual mesmo com 100% de cobertura no código novo. Sem cruzar os relatórios arquivo a arquivo, não se atribui essa diferença a uma causa isolada.
- **Limite da análise estática:** zero apontamentos no SonarQube Cloud confirma conformidade com as regras configuradas, mas não garante ausência de vulnerabilidades ou defeitos — testes automatizados, revisão de código e auditorias de dependências continuam obrigatórios.
- **Consolidação e separação documental (Etapas 18 e 18.1):** manuais públicos atualizados com os resultados oficiais dos PRs #20/#21 e da execução #48, mantendo o material exclusivamente pessoal separado em diretório independente fora do Git e preservando todos os fluxogramas públicos intactos.
- **Validação Docker em ambiente limpo (Etapa 18.2):** comprovada em daemon Linux descartável (`docker:29-dind`, zero imagens prévias) sem alterar recursos do host: **Cenário A** (imagem ausente → build preventivo automático em 25 s → validação TLS isolada → homologação completa de 300 s reais em 8 min 53 s totais, 450 registros, 150 TXT, 145 HTTP 200, 3 HTTP 304, 0 erros, sub-rede `172.19.67.0/24`); **Cenário B** (imagem já existente → sem rebuild desnecessário, mesmo ID/timestamp, 55 s, sub-rede `172.19.119.0/24`); **Cenário C** (falha de build simulada com mock → interrupção imediata com erro claro sem invocar validação TLS).
- **Auditoria das proteções do GitHub e correção de checks (Etapas 18.3 a 18.5 · PRs #22 e #25):** consulta somente leitura às rulesets confirmou `Protecao-develop` (id `30708042`) e `Protecao-main` (id `30709732`) ativas, sem regras clássicas sobrepostas, `bypass_actors: []` e com ambos os checks (`CI · Portão de Qualidade` e `CI · Validar origem da branch`) já ativos na `main`. Identificada causa real da liberação temporária do botão de merge durante o PR #21 (janela de 2 min 06 s entre `16:27:30Z` e `16:29:36Z`): o mesmo nome `CI · Portão de Qualidade` era publicado pelo evento `push` em `develop` (sem Sonar) e pelo `pull_request` para `main` no mesmo SHA `0a78cee`. A correção foi integrada em `.github/workflows/ci.yml` pelos PRs #22 e #25 (`main` `56eb392`), restringindo `CI · Portão de Qualidade` a `pull_request`, usando `CI · Portão de Qualidade (Branch)` em `push`/`workflow_dispatch` e exigindo explicitamente `RES_SONAR == "success"` quando `ALVO_MAIN == "true"`.
- **Consolidação documental em Markdown (Etapa 20.1 · Pacote A):** os 21 manuais HTML públicos foram convertidos para GitHub Flavored Markdown com revisão editorial completa, diagramas Mermaid nativos (incluindo fluxograma vertical ponta a ponta no `README.md`) e 14 SVGs versionados em `Docs/Manual/assets/diagramas/`, preservando as cópias HTML offline localmente em `Docs/HTML/` (ignorado pelo Git via `/Docs/HTML/` no `.gitignore`). As melhorias de interface/gráfico (Pacote B) e de demonstração local isolada (Pacote C) permanecem planejadas para as etapas seguintes.
