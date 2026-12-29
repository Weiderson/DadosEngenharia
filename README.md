# DadosEngenharia — Telemetria Industrial, ETL e Observabilidade

Aplicação full-stack de **engenharia de dados e telemetria industrial**. O sistema coleta medições de sensores industriais, enriquece e consolida os dados com **Polars + NumPy** em **Apache Parquet**, expõe uma API **ASP.NET Core (.NET 10)** com autenticação por cookie e CSRF e apresenta os gráficos em **Angular 22 + Chart.js** atrás de **Caddy HTTPS** em containers **Docker Linux**.

> **Nota de transparência:** A fonte de dados atual é um simulador configurável de sensores (`Scripts_ETL/sensores.json`) com curvas senoidais e ruído gaussiano via NumPy. Todos os números de benchmark, cobertura e consumo de recursos abaixo foram medidos diretamente em execuções reais isoladas neste repositório.

---

## Capturas reais da aplicação

### Painel de Telemetria (Perfil Operador · Chart.js com Linha de Referência e Desvio)
![Painel de Telemetria](Docs/Manual/assets/capturas/painel-telemetria.png)

### Tela de Autenticação (`/#/entrar`) e Página Sobre Pública (`/#/sobre`)
| Tela de Login (Cookie Seguro + CSRF) | Página Sobre Pública (Fluxos e Autor) |
|---|---|
| ![Tela de Login](Docs/Manual/assets/capturas/tela-login.png) | ![Página Sobre](Docs/Manual/assets/capturas/pagina-sobre.png) |

---

## Objetivo e problema de negócio

Ambientes industriais exigem visibilidade contínua sobre sensores críticos (temperatura de fornos, pressão de câmaras, vazão de compressores, potência elétrica), mesmo diante de falhas parciais de coleta ou atrasos no processamento de dados.

O **DadosEngenharia** resolve quatro desafios típicos desse domínio:
1. **Desacoplamento entre coleta e processamento:** o coletor e o processador ETL operam como processos/containers independentes ligados por arquivos atômicos e volume compartilhado.
2. **Qualidade e enriquecimento de dados em tempo quase real:** deduplicação determinística, retenção deslizante de 24 horas, isolamento de arquivos malformados em quarentena (`quarentena/`) e cálculo vetorizado de desvio em relação à referência nominal de cada sensor.
3. **Resiliência e recuperação automática:** dois *heartbeats* independentes (`coletor.online` e `processador.online`) e duas travas de arquivo separadas (`.simulacao.lock` e `.processamento.lock`) permitem pausar com preservação exata do tempo restante e retomar automaticamente sem depender do navegador aberto.
4. **Baixo consumo de rede e memória sob carga:** consulta dedicada `/api/registrosparquet/painel` com leitura colunar, cache compacto por versão do arquivo, `ETag` (`304 Not Modified`) e compressão HTTP (Brotli/Gzip).

---

## Arquitetura da aplicação

### Fluxo de dados e controle (ponta a ponta)

```mermaid
flowchart LR
    CAT["sensores.json<br/>Cadastro e parâmetros"] --> COL["Coletor Python<br/>NumPy · 3 leituras/2s"]
    COL -->|"TXT (.tmp → replace)"| ENT["entrada/*.txt"]
    ENT --> ETL["ETL Python<br/>Polars + NumPy · 24h"]
    ETL -->|"TXT inválidos"| QUA["quarentena/"]
    ETL -->|"Substituição atômica"| PQ["dados_campo.parquet<br/>9 colunas"]
    ETL -->|"Pós-publicação"| PROC["processados/*.txt"]
    PQ --> API["API .NET 10<br/>RepositorioParquet + Cache + ETag"]
    COL -.->|"coletor.online"| MON["MonitorSimulacao (.NET)<br/>250 ms · 300 s · retomada"]
    ETL -.->|"processador.online"| MON
    MON --> API
    API <-->|"HTTPS · mesma origem"| CAD["Caddy Proxy Reverso"]
    CAD <-->|"Cookie HttpOnly + CSRF"| ANG["Painel Angular 22<br/>Signals + Chart.js"]
```

### Arquitetura Docker Linux (`compose.yaml`)

```mermaid
flowchart TD
    NAV["Navegador (HTTPS · mesma origem)"] --> CADDY["caddy (caddy:2-alpine)<br/>127.0.0.1:8480→80 · 8443→443"]
    CADDY -->|"rede_proxy (sub-rede confiável)"| WEB["web (.NET 10 + Angular wwwroot)<br/>Porta interna 8080 · UID 1654"]
    WEB --> CHAVES[("Volume privado dados_chaves<br/>/var/dados_engenharia_chaves (chmod 700)")]
    WEB --> DADOS[("Volume compartilhado dados_telemetria<br/>/var/dados_engenharia (UID 1654 · chmod 770)")]
    COL["coletor (Python 3.13-slim)<br/>network_mode: none · UID 1654"] --> DADOS
    ETL["etl (Python 3.13-slim)<br/>network_mode: none · UID 1654"] --> DADOS
```

---

## Tecnologias e responsabilidades

| Camada | Tecnologia | Responsabilidade principal |
|---|---|---|
| **Coleta** | Python 3.13 + NumPy `2.5.5` | Simulação periódica de sensores (`base + amplitude × sen(ângulo) + ruído`), publicação atômica `.tmp → os.replace` e heartbeat `coletor.online` |
| **ETL** | Python 3.13 + Polars `2.2.0` + NumPy `2.5.5` + Parquet | Extração com `infer_schema=False`, enriquecimento `m:1`, cálculo vetorizado de `DesvioReferencia`, retenção deslizante de 24 h, deduplicação, quarentena e publicação atômica |
| **API & Monitor** | ASP.NET Core (.NET 10) + `Parquet.Net 6.1.0` | Máquina de estados autônoma (`MonitorSimulacao`), leitura colunar com snapshot em memória e cache por versão (`RepositorioParquet`), ETag, Brotli/Gzip, autenticação e CSRF |
| **Frontend** | Angular 22 + Signals + Chart.js `4.6.3` (tree-shaken) + Lucide | Tela de login, página Sobre pública, cards, tabela e gráfico interativo de 30 leituras com linha de referência, desvio e formatação `pt-BR` |
| **Proxy & Containers** | Docker Multi-Stage Linux + Docker Compose + Caddy 2 | Isolamento de rede (`network_mode: none` para Python), TLS/HTTPS, cookies `Secure`, healthchecks, `SIGTERM` e fuso `America/Sao_Paulo` |
| **Testes** | xUnit (.NET) + Vitest (Angular) + Python (`unittest`/integração) | 58 testes unitários .NET (Windows + Linux), 38 testes Angular, 7 suítes Python locais e 1 suíte end-to-end Docker Linux (incluindo sessão real de 300 s com validação TLS pela CA do Caddy) |

---

## Pipeline ETL (Polars, NumPy e Parquet)

- **Extract:** lê arquivos `*.txt` publicados em `entrada/` (separador `;`, `infer_schema=False` para preservar identificadores como `001`). Arquivos vazios, sem linhas, com colunas ausentes ou `DataHora` corrompida são movidos para `quarentena/` sem interromper o processamento dos arquivos válidos.
- **Transform:**
  - Enriquecimento `m:1` com `sensores.json` pela chave `(Equipamento, Sensor)` validando compatibilidade de `Unidade`.
  - Cálculo vetorizado em NumPy: `DesvioReferencia = Valor - ValorReferencia` (preservando referência `0` e convertendo `NaN` de entradas inválidas em `null` real no Parquet).
  - Combinação com histórico existente via `how="diagonal_relaxed"` (garantindo compatibilidade com arquivos Parquet legados de 7 colunas sem atribuir referências retroativamente).
  - Retenção deslizante de **24 horas** (`America/Sao_Paulo`) e deduplicação por `(DataHora, Equipamento, Sensor)`.
- **Load:** grava `dados_campo.tmp.parquet`, substitui atomicamente `dados_campo.parquet` (com retry curto no Windows) e só então move os TXT válidos para `processados/`.

---

## Heartbeats, concorrência e recuperação automática

- **Dois heartbeats independentes (tolerância de 10 s):**
  - `coletor.online`: atualizado pelo coletor a cada 2 s.
  - `processador.online`: atualizado pelo ETL somente ao concluir o ciclo completo (inclusive quando não há novos TXT).
- **Duas travas independentes (compatíveis Windows `msvcrt`/`FileStream.Lock` e Linux `fcntl.lockf`/`F_SETLK`):**
  - `.simulacao.lock`: protege estado da sessão, heartbeats, publicação de TXT e abertura do Parquet.
  - `.processamento.lock`: protege o ciclo do ETL, gravação do Parquet e arquivamento. Se o ETL estiver ocupado durante uma solicitação de limpeza, a API responde **HTTP `409 Conflict`** imediatamente sem apagar arquivos nem alterar o saldo da sessão.
- **Máquina de estados (`MonitorSimulacao`, cadência de 250 ms):**
  - Estados: `parada`, `emExecucao` (300 s), `pausadaPorFalha` (preserva frações de segundo em `simulacao.restante` em ticks `.NET`) e `concluida`.
  - Retoma automaticamente quando **ambos** os serviços voltam, mesmo sem navegador aberto. Parada manual ou limpeza aceita cancelam a retomada; sessão concluída nunca reinicia sozinha.

---

## Autenticação, autorização e segurança

Aplicada integralmente no backend ASP.NET Core em **todos os ambientes** (inclusive `Development`, sem mecanismo de bypass):

| Funcionalidade / Rota | Anônimo | `Visitante` | `Operador` |
|---|:---:|:---:|:---:|
| Página `/#/sobre` e tela `/#/entrar` | Público | Público | Público |
| `GET /api/simulacao/status`, `/api/registrosparquet/painel`, `/api/registrosparquet` | `401` | Permitido | Permitido |
| `POST /api/simulacao/iniciar`, `/parar`, `/limpar` | `401` | `403` | Permitido (com CSRF) |

- **Credenciais fora do repositório:** hashes `PBKDF2-HMAC-SHA512` com mínimo de **220.000 iterações** (OWASP), salt aleatório de 16 bytes, comparação em tempo constante e equalização de tempo. CLI dedicada: `--gerar-hash`.
- **Sessão e CSRF:** cookie `DadosEngenharia.Sessao` (`HttpOnly`, `SameSite=Strict`, `Secure` em produção, `SlidingExpiration = false` com expiração determinística via `TimeProvider`) + `IAntiforgery` nativo do ASP.NET Core (`DadosEngenharia.Antiforgery` `HttpOnly` + `ProvedorDadosSessaoCsrf` vinculando o token ao usuário, perfil e `sid` único da sessão). Nenhum cookie legível por JavaScript é emitido: o `RequestToken` trafega via JSON (`/api/auth/csrf`, `/api/auth/sessao`, `/api/auth/login`, `/api/auth/logout`), permanece apenas em memória no Angular e é anexado pelo `csrfInterceptor` somente em requisições mutantes de mesma origem para `/api/*`, com proteção contra tokens ausentes/inválidos (`CSRF_INDISPONIVEL`) e respostas atrasadas de sessões anteriores (`geracaoSessao`).
- **Logs e proteções adicionais:** logs de autenticação estruturados com `[LoggerMessage]` em `ServicoAutenticacao.cs` (com teste comprovando ausência de senhas e hashes nos registros), limitador de tentativas de login (`HTTP 429` + `Retry-After`, expiração de janela e teto de memória `MaxEntradasLimitadorLogin`), cabeçalhos contra cache compartilhado (`Cache-Control: private, no-store` / `Vary: Cookie`), `AllowedHosts` *fail-closed*, `ProxyReverso` restrito à sub-rede do proxy e chaves de Data Protection persistidas em volume privado (`dados_chaves`).

Consulte também [SECURITY.md](SECURITY.md).

---

## Dashboard Angular e linha de referência

- Construído com **Angular 22 Signals**, componentes desacoplados (`TelemetriaService`, `GraficoTelemetria`, `AutenticacaoService`, `Login`, `Sobre`, `Shell`) e **Chart.js tree-shaken** (8 módulos registrados).
- Exibe cards de resumo por sensor, seletor de série, indicadores de **Medição atual**, **Referência nominal** e **Desvio** com sinal, curva das últimas 30 leituras + linha tracejada de referência, tooltip completo e tabela dos últimos 15 registros.
- Localização padronizada em **`pt-BR`**; medições nulas são exibidas como `—` (sem conversão para zero) e referências iguais a `0` (`0,00 Pa`) são preservadas integralmente.
- Proteção contra corrida na troca rápida de sensores (cancelamento de requisição + sequência monotônica + conferência de chave). Responsivo validado em `1280×800`, `390×844` e `320×640`.

---

## Como executar

### Opção 1 — Docker Compose (Linux + Caddy HTTPS · Recomendado)

```bash
# 1. Construir as imagens multi-stage
docker compose -p dadosengenharia build

# 2. Copiar o modelo de configuração (fora do Git)
cp .env.docker.example .env.docker

# 3. Gerar os hashes PBKDF2-HMAC-SHA512 (>= 220.000 iterações) e preencher .env.docker
docker run --rm -i dadosengenharia-web:local --gerar-hash

# 4. Subir os 4 serviços (web, coletor, etl, caddy)
docker compose -p dadosengenharia up -d
docker compose -p dadosengenharia ps
```

Acesse `https://localhost:8443/` (certificado interno do Caddy). Para parar preservando os volumes: `docker compose -p dadosengenharia stop`.

### Opção 2 — Desenvolvimento local no Windows (PowerShell)

1. Configure os usuários de demonstração em `dotnet user-secrets` (fora do Git), a partir da pasta `DadosEngenharia.Server/`:
   ```powershell
   dotnet run -- --gerar-hash
   dotnet user-secrets set "Autenticacao:Usuarios:0:Usuario" "visitante"
   dotnet user-secrets set "Autenticacao:Usuarios:0:NomeExibicao" "Visitante Demo"
   dotnet user-secrets set "Autenticacao:Usuarios:0:Perfil" "Visitante"
   dotnet user-secrets set "Autenticacao:Usuarios:0:SenhaHash" "<HASH_VISITANTE>"

   dotnet user-secrets set "Autenticacao:Usuarios:1:Usuario" "operador"
   dotnet user-secrets set "Autenticacao:Usuarios:1:NomeExibicao" "Operador Demo"
   dotnet user-secrets set "Autenticacao:Usuarios:1:Perfil" "Operador"
   dotnet user-secrets set "Autenticacao:Usuarios:1:SenhaHash" "<HASH_OPERADOR>"
   ```
2. Terminal 1 (raiz do repositório): `.\iniciar-app.ps1` (Painel em `http://127.0.0.1:63905`, API em `http://127.0.0.1:5002`, Scalar em `http://127.0.0.1:5002/scalar/v1`).
3. Terminal 2 (`Scripts_ETL/`): `.\iniciar.ps1`.
4. Terminal 3 opcional (`Scripts_ETL/`): `.\controlar.ps1 coletor parar|iniciar` e `.\controlar.ps1 etl parar|iniciar`.

---

## Testes automatizados e resultados reais

```bash
# Testes unitários .NET (xUnit + TimeProvider, sem esperas reais)
dotnet test DadosEngenharia.Server.Tests/DadosEngenharia.Server.Tests.csproj -c Release

# Testes unitários Angular (Vitest, usando o CLI local sem npx)
cd DadosEngenharia.client && npm ci --ignore-scripts --no-audit --no-fund && ./node_modules/.bin/ng test --watch=false

# Ambiente Python com verificação de wheels binários e hashes SHA-256
pip install --no-cache-dir --require-hashes --only-binary :all: -r Scripts_ETL/requirements.txt

# Suítes Python isoladas (da raiz do repositório, após compilar a API em Debug e Release)
dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Debug
dotnet build DadosEngenharia.Server -p:ApiOnly=true -c Release
python tests/teste_seguranca.py
python tests/teste_enriquecimento.py
python tests/teste_https.py
python tests/teste_sincronizacao.py
python tests/teste_travamento.py
python tests/teste_concorrencia_parquet.py
python tests/teste_painel_otimizado.py --benchmark
python tests/teste_docker_linux.py
```

| Suíte / Validação | Ambiente | Resultado medido |
|---|---|---|
| **xUnit .NET** (`DadosEngenharia.Server.Tests`) | Windows e Docker Linux (`net10.0`) | **58 / 58 aprovados** (`9 s` Win / `9 s` Linux) · `ServicoAutenticacao` 100% (`[LoggerMessage]`), `CookiesCsrf` e `ValidarCsrfAttribute` 100%, `UtilitarioHashCli` 100%, `SimulacaoController` 100%, `ConfiguracaoHttps` 100%, `MonitorSimulacao` 94,1%, `RepositorioParquet` 95,9%, `Program.cs` 92,1% |
| **Vitest Angular** (`app`, `login`, `sobre`, `csrf.interceptor`) | Windows (`Angular 22.3` / `Vitest 5.1`) | **38 / 38 aprovados** (LCOV `92,7%` linhas · `autenticacao.service.ts` 100%, `csrf.interceptor.ts` 100%, incl. acessibilidade WCAG 2-A e concorrência de sessão) · build de produção (`370,35 kB`) com **0 warnings** |
| **7 suítes Python locais** | Windows e Linux (dados e portas isolados) | **7 / 7 aprovadas** (segurança/CSRF em memória/rate limit/cache, enriquecimento/quarentena, HTTPS, sincronização, travamento 20 s + 409, concorrência 60/60 Windows, painel otimizado, comparações decimais com `math.isclose` · cobertura XML `88%`) |
| **Docker Linux end-to-end** (`teste_docker_linux.py`) | Docker Linux ([CI #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) + DinD limpo em 29/12/2026) | **Aprovado (`7 min 35 s` na CI #48 · sessão real de `300,0 s` em daemon limpo `docker:29-dind`)** — 4 containers `healthy`, build preventivo de `dadosengenharia-etl:local` (`87029e0`) comprovado do zero em máquina limpa (e reutilizado sem rebuild na execução seguinte), Caddy HTTPS com validação TLS estrita pela CA interna temporária + teste isolado no cliente (`SSLCertVerificationError`, `verify_code=62`), sub-rede `/24` alocada dinamicamente com tratamento de conflitos, cookies exclusivamente `HttpOnly`/`Secure`/`SameSite=Strict` (sem `XSRF-TOKEN`), travas cross-container `.NET ↔ Python` (HTTP `409` e `TimeoutError`), `450` registros, `150` TXT, `0` erros, retomada automática e persistência pós-restart ([relatório](Docs/Manual/2026-12-28-Homologacao-Docker-Linux.html)) |
| **SonarQube Cloud** ([painel](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia)) | GitHub Actions (`main` após [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) · `e0233fe`) | **Quality Gate aprovado** — **0 apontamentos abertos ou confirmados**, **0 novos apontamentos**, **0 novos Security Hotspots**, **100%** cobertura no código novo, **81,5%** cobertura geral, **0%** duplicação no código novo e **0,3%** geral *(zero apontamentos não garante ausência absoluta de vulnerabilidades ou defeitos)* |
| **Auditoria de dependências e segredos** | NuGet + npm + `pip-audit` + Gitleaks | **0 vulnerabilidades** (NuGet, npm, Python) · **0 segredos reais** no histórico |

### Consumo de recursos medido no Docker Linux (4 containers · amostras locais)

Na homologação de **28/12/2026** (`develop`, commit `782e5a0`, após hardening dos Dockerfiles e correções do PR #2):
- **Repouso:** `166,91 MiB` RAM total (`web` 73,87 MiB, `coletor` 31,48 MiB, `etl` 41,27 MiB, `caddy` 20,29 MiB).
- **Carga ativa (sessão real de `303,8 s`):** `212,40 MiB` RAM total (`web` 106,70 MiB, `coletor` 20,35 MiB, `etl` 59,98 MiB, `caddy` 25,37 MiB) · `640 KiB` em `dados_telemetria` e `8 KiB` em `dados_chaves`.
- *Observação:* esses números (assim como a amostra anterior da Etapa 6 em 24/12: `111,09 MiB` / `165,85 MiB`) foram medidos em Docker local e não substituem a medição real na instância EC2 compartilhada antes da produção ([detalhes](Docs/Manual/2026-12-28-Homologacao-Docker-Linux.html)).

---

## Benchmark da API otimizada (129.600 linhas · janela de 24 h)

Medido em processos isolados via `python tests/teste_painel_otimizado.py --benchmark` sobre um Parquet real de 129.600 registros (`958,5 KB`):

| Métrica | Legado `GET /api/RegistrosParquet` | Otimizado `GET /api/RegistrosParquet/painel` | Ganho |
|---|---:|---:|---|
| Payload JSON bruto | `27,24 MB` | **`10,55 KB`** | **-99,96%** (~2.644× menor) |
| Payload HTTP com `gzip` | `3,07 MB` | **`1,38 KB`** | **-99,96%** vs legado gzip |
| Latência 1ª leitura (fria) | `956,1 ms` (raw) / `598,6 ms` (gzip) | **`429,5 ms`** | **2,2× mais rápida** |
| Troca de sensor (cache quente, média 20 reqs) | `598,6 ms` | **`6,11 ms`** | **~98× mais rápida** |
| Polling inalterado (`ETag 304`) | `0 bytes` | **`4,66 ms` (`0 bytes`)** | Sem releitura nem serialização |
| Working Set na API | `63,0 → 178,1 MB` (`+115,1 MB`) | **`63,3 → 128,4 MB` (`+65,1 MB`)** | **-49,7 MB** e estável sob carga |

---

## Estado atual vs. Roadmap planejado

### Implementado e validado (`v2.0.0`)
- [x] Pipeline desacoplado Python (NumPy + Polars + Parquet) com enriquecimento, retenção 24 h, deduplicação e quarentena.
- [x] Heartbeats independentes, duas travas de sincronização (Windows + Linux), HTTP `409` e retomada automática sem navegador.
- [x] API .NET 10 otimizada (`/painel`), cache por versão, ETag `304`, Brotli/Gzip e Data Protection persistente.
- [x] Segurança completa (cookies exclusivamente `HttpOnly`/`SameSite=Strict`/`Secure` em produção, PBKDF2 220k OWASP, CSRF nativo + `sid` entregue em JSON e mantido apenas em memória via `csrfInterceptor`, rate limit `429`, proteção anti-cache compartilhado, `AllowedHosts` e `ProxyReverso`).
- [x] Dashboard Angular 22 + Chart.js responsivo (`320 px`, `390 px`, desktop), localização `pt-BR`, tela de login e página Sobre pública.
- [x] Dockerfiles multi-stage Linux com hardening de cadeia de suprimentos (`npm ci --ignore-scripts`, CLI Angular local sem `npx`, `pip --require-hashes --only-binary :all:`, `/app` somente leitura sob `root:root`), `compose.yaml`, Caddy HTTPS e validação Linux completa (incluindo sessão real de 300 s).
- [x] Suíte de testes automatizados (58 xUnit .NET + 38 Vitest Angular com cobertura LCOV + 7 suítes Python locais com cobertura XML + 1 suíte end-to-end Docker Linux com validação TLS pela CA do Caddy).
- [x] Integração contínua no **GitHub Actions** (`.github/workflows/ci.yml`, `.github/workflows/homologacao-completa.yml` e `.github/workflows/validar-origem-main.yml`), análise via CI no **SonarQube Cloud** com importação das três coberturas e Quality Gate aprovado na `main` (**0 apontamentos abertos**, **100%** cobertura no código novo e **81,5%** geral após [PR #20](https://github.com/Weiderson/DadosEngenharia/pull/20), [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) e [CI #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525)), homologação Docker Linux (rápida em PR e 300 s reais em `main`/manual) e regras de proteção ativas no GitHub para `develop` (`Protecao-develop`) e `main` (`Protecao-main`, com `CI · Portão de Qualidade` e `CI · Validar origem da branch` ativos).

### Planejado (ainda não implementado ou pendente de ativação)
- [ ] **Ajuste fino de governança de CI:** separar o nome do check de `push` × `pull_request` em `ci.yml` (evitando liberação prematura de merge na `main` por check aprovado no `push` da `develop`), exigir explicitamente `RES_SONAR == "success"` em PRs de código para `main`, incorporar testes de regressão para o build preventivo do ETL e configurar *GitHub Environments* (`homologacao` e `producao`).
- [ ] **Publicação no GHCR e deploy controlado na AWS EC2:** resolver pendências P0 de prontidão AWS (separação `.env` × `.env.docker`, healthcheck do Caddy para domínio real, rotação de logs), publicar imagens Docker por digest imutável no GHCR, medir capacidade real de 24 h na instância de destino e implantar com aprovação manual na AWS.
- [ ] **Histórico persistente de eventos:** `IRepositorioEventos` com provedor local (**SQLite**) e opção gerenciada em nuvem (**Amazon DynamoDB**).
- [ ] **Relatórios assíncronos serverless na AWS:** exportação de Parquet por simulação para **Amazon S3** e geração de relatórios estatísticos via **AWS Lambda** (e avaliação futura de SNS, Glue e Athena).

---

## Documentação técnica

Os manuais detalhados em HTML estão disponíveis em [`Docs/Manual/index.html`](Docs/Manual/index.html):
- [Arquitetura, Heartbeats e Segurança](Docs/Manual/01-Arquitetura.html)
- [Capacidade da EC2](Docs/Manual/02-Capacidade-EC2.html)
- [GitHub Actions, SonarQube Cloud e Proteção de Branches](Docs/Manual/03-GitHub-Actions.html)
- [SonarQube Cloud · Análise, Cobertura e Quality Gate](Docs/Manual/03-SonarQube-Cloud.html)
- [Ativação do CI e Checklist no GitHub](Docs/Manual/03-Ativacao-CI-Sonar.html)
- [Docker Compose, Validação Linux e Deploy](Docs/Manual/04-Deploy.html)
- [Simulação de Sensores e Enriquecimento](Docs/Manual/05-Simulacao-Sensores.html)
- [Decisões Arquiteturais](Docs/Manual/06-Decisoes-Arquiteturais.html)
- [Infraestrutura e Serviços AWS](Docs/Manual/07-Servicos-AWS.html)
- [Fluxo de Homologação e Produção](Docs/Manual/Fluxo-Homologacao-Producao.html)
- [Homologação Docker Linux (28/12/2026)](Docs/Manual/2026-12-28-Homologacao-Docker-Linux.html)
- [Relatório de Auditoria Técnica Completa](Docs/Manual/2026-12-23-Auditoria-Tecnica-v2.html)
- [Planejamento de Desenvolvimento](Docs/Etapas-Desenvolvimento.html)

---

## Licença

Este projeto está licenciado sob a **Licença MIT** — consulte o arquivo [LICENSE](LICENSE) para mais detalhes.

---

## Autor

**Weiderson Mendes Queiroz** — Analista Desenvolvedor Full Stack .NET

- GitHub: [https://github.com/Weiderson](https://github.com/Weiderson)
- LinkedIn: [https://www.linkedin.com/in/weiderson/](https://www.linkedin.com/in/weiderson/)
