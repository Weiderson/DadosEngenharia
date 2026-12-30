# DadosEngenharia — Telemetria Industrial, ETL e Observabilidade

Aplicação full-stack de engenharia de dados e telemetria industrial. O sistema gera e coleta medições de sensores industriais, processa e enriquece os dados com **Polars + NumPy** em **Apache Parquet**, expõe uma API **ASP.NET Core (.NET 10)** com autenticação por cookie e proteção CSRF e exibe os gráficos em **Angular 22 + Chart.js** atrás de **Caddy HTTPS** em containers **Docker Linux**.

> **Nota de transparência:** a fonte de dados atual é um simulador configurável ([`Scripts_ETL/sensores.json`](Scripts_ETL/sensores.json)) com curvas senoidais e ruído gaussiano via NumPy. Todos os números de benchmark, cobertura e consumo de recursos abaixo vêm de execuções reais isoladas neste repositório.

---

## Objetivo e problema de negócio

Ambientes industriais exigem visibilidade contínua sobre sensores críticos (temperatura de fornos, pressão de câmaras, vazão de compressores e potência elétrica), mesmo diante de falhas parciais na coleta ou atrasos no processamento.

O **DadosEngenharia** resolve quatro problemas práticos desse cenário:

1. **Desacoplamento entre coleta e processamento:** coletor e processador ETL operam como processos ou containers independentes, integrados por arquivos atômicos e volume compartilhado.
2. **Qualidade e enriquecimento contínuo:** deduplicação determinística, retenção deslizante de 24 horas, quarentena para arquivos malformados (`quarentena/`) e cálculo vetorizado do desvio em relação à referência nominal de cada sensor.
3. **Resiliência e retomada automática:** dois *heartbeats* independentes (`coletor.online` e `processador.online`) e duas travas de arquivo separadas (`.simulacao.lock` e `.processamento.lock`) congelam o tempo restante em falhas e retomam a sessão sem depender do navegador aberto.
4. **Baixo consumo de rede e memória sob carga:** o endpoint `/api/registrosparquet/painel` usa leitura colunar, cache compacto por versão do arquivo, `ETag` (`304 Not Modified`) e compressão Brotli/Gzip.

---

## Capturas reais da aplicação

### Painel de Telemetria (Perfil Operador · Chart.js com Linha de Referência e Desvio)
![Painel de Telemetria](Docs/Manual/assets/capturas/painel-telemetria.png)

### Tela de Autenticação (`/#/entrar`) e Página Sobre Pública (`/#/sobre`)
| Tela de Login (Cookie Seguro + CSRF) | Página Sobre Pública (Fluxos e Autor) |
|---|---|
| ![Tela de Login](Docs/Manual/assets/capturas/tela-login.png) | ![Página Sobre](Docs/Manual/assets/capturas/pagina-sobre.png) |

---

## Arquitetura da aplicação

### Fluxo de dados e controle (ponta a ponta)

O fluxo principal percorre o eixo vertical da configuração dos sensores até o gráfico no navegador, com ramificações laterais para saídas auxiliares do ETL e monitoramento independente dos serviços:

```mermaid
flowchart TD
    CAT["Scripts_ETL/sensores.json<br/>Cadastro e parâmetros dos 5 sensores"] --> COL["Scripts_ETL/coletor_dados.py<br/>NumPy · 3 leituras/2 s"]
    COL -->|"TXT (.tmp → os.replace)"| TXT["Dados/entrada/medidores_*.txt<br/>entrada/*.txt"]
    TXT --> ETL["Scripts_ETL/processar_dados_campo.py<br/>Polars + NumPy · janela 24 h · .processamento.lock"]

    ETL -->|"TXT inválidos"| QUA["Quarentena<br/>Dados/quarentena/"]
    ETL -->|"Pós-publicação"| PROC["Arquivos processados<br/>Dados/processados/*.txt"]
    ETL -->|"Substituição atômica"| PQ["Apache Parquet<br/>Dados/dados_campo.parquet (9 colunas)"]

    COL -.->|"Sinal a cada 2 s (.simulacao.lock)"| HB_COL["Heartbeat do coletor<br/>coletor.online"]
    ETL -.->|"Sinal fim de ciclo (.simulacao.lock)"| HB_ETL["Heartbeat do processador<br/>processador.online"]
    HB_COL -.-> MON["MonitorSimulacao (.NET)<br/>250 ms · 300 s · simulacao.ativa / simulacao.restante"]
    HB_ETL -.-> MON

    PQ --> API["DadosEngenharia.Server (.NET 10)<br/>RepositorioParquet · Cache, ETag e CSRF<br/>/api/registrosparquet/painel · /api/simulacao/* · /api/auth/* · /healthz"]
    MON --> API
    API <-->|"HTTPS · mesma origem"| CAD["Caddy 2 (deploy/caddy/Caddyfile)<br/>Proxy reverso TLS"]
    CAD <-->|"Cookie HttpOnly + CSRF em memória"| ANG["Angular 22 + Chart.js<br/>Signals · 30 leituras · linha de referência"]
```

<br/>

---

<br/>

### Arquitetura Docker Linux (`compose.yaml`)

No ambiente containerizado, os quatro serviços ficam isolados por rede e permissão: apenas o `caddy` publica portas no loopback local e encaminha requisições à API `web` pela rede interna `rede_proxy`. Os containers `coletor` e `etl` executam sem acesso à rede (`network_mode: none`) e trocam arquivos com a API apenas pelo volume compartilhado `dados_telemetria`, enquanto as chaves de criptografia de sessão ficam em `dados_chaves`, acessível somente ao container `web`.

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
| **ETL** | Python 3.13 + Polars `2.2.0` + NumPy `2.5.5` + Parquet | Extração com `infer_schema=False`, enriquecimento `m:1`, cálculo vetorizado de `DesvioReferencia`, retenção de 24 h, deduplicação, quarentena e publicação atômica |
| **API & Monitor** | ASP.NET Core (.NET 10) + `Parquet.Net 6.1.0` | Máquina de estados (`MonitorSimulacao`), leitura colunar com snapshot e cache por versão (`RepositorioParquet`), ETag, Brotli/Gzip, autenticação e CSRF |
| **Frontend** | Angular 22 + Signals + Chart.js `4.6.3` (tree-shaken) + Lucide | Tela de login, página Sobre pública, cards, tabela e gráfico de 30 leituras com linha de referência, desvio e formatação `pt-BR` |
| **Proxy & Containers** | Docker Multi-Stage Linux + Docker Compose + Caddy 2 | Isolamento de rede (`network_mode: none` para Python), TLS/HTTPS, cookies `Secure`, healthchecks, `SIGTERM` e fuso `America/Sao_Paulo` |
| **Qualidade & CI** | xUnit + Vitest + Python + GitHub Actions + SonarQube Cloud | 58 testes .NET, 38 testes Angular, 7 suítes Python, homologação Docker Linux de 300 s e Quality Gate com cobertura consolidada |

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

Acesse `https://localhost:8443/` (certificado interno do Caddy). Para parar preservando os volumes: `docker compose -p dadosengenharia stop`. Detalhes em [Guia 04 · Docker e Deploy](Docs/Manual/04-Deploy.md).

### Opção 2 — Desenvolvimento local no Windows (PowerShell)

1. Configure pelo menos um usuário em `dotnet user-secrets` (fora do Git) a partir de `DadosEngenharia.Server/`, gerando o hash com `dotnet run -- --gerar-hash` e gravando `Autenticacao:Usuarios:<idx>:*` (passo a passo completo no [Guia 01 · Segurança](Docs/Manual/01-Arquitetura.md)).
2. Terminal 1 (raiz do repositório): `.\iniciar-app.ps1` (sobe o painel Angular em `http://127.0.0.1:63905`, a API em `http://127.0.0.1:5002` e o Scalar em `http://127.0.0.1:5002/scalar/v1`).
3. Terminal 2 (`Scripts_ETL/`): `.\iniciar.ps1` (cria `.venv`, instala `requirements.txt` e inicia coletor e processador ETL em espera; a simulação permanece parada até o comando manual no painel).
4. Terminal 3 opcional (`Scripts_ETL/`): `.\controlar.ps1 coletor parar|iniciar` e `.\controlar.ps1 etl parar|iniciar` para testar falhas e retomada automática.

Se o Windows restringir a execução de scripts `.ps1`, consulte a seção de solução de problemas no [Guia de Execução de Scripts no Windows](Docs/Guia.md).

---

## Autenticação, autorização e segurança

Aplicada integralmente no backend ASP.NET Core em todos os ambientes (inclusive `Development`, sem bypass):

| Funcionalidade / Rota | Anônimo | `Visitante` | `Operador` |
|---|:---:|:---:|:---:|
| Página `/#/sobre` e tela `/#/entrar` | Público | Público | Público |
| `GET /api/simulacao/status`, `/api/registrosparquet/painel`, `/api/registrosparquet` | `401` | Permitido | Permitido |
| `POST /api/simulacao/iniciar`, `/parar`, `/limpar` | `401` | `403` | Permitido (com CSRF) |

- **Credenciais fora do repositório:** hashes `PBKDF2-HMAC-SHA512` (mínimo de 220.000 iterações OWASP), salt de 16 bytes, comparação em tempo constante e equalização de tempo.
- **Cookies e CSRF em memória:** apenas `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` são emitidos (ambos `HttpOnly`, `SameSite=Strict`, `Secure` em produção, `SlidingExpiration = false` via `TimeProvider`). Nenhum cookie `XSRF-TOKEN` legível por JavaScript existe: o `RequestToken` trafega em JSON e permanece somente em memória no Angular via `csrfInterceptor`, com controle de geração de sessão contra respostas atrasadas.
- **Defesas adicionais:** logs estruturados com `[LoggerMessage]` (sem credenciais), rate limit `429` com teto de memória, cabeçalhos contra cache compartilhado (`Vary: Cookie` / `Cache-Control: private, no-store`), `AllowedHosts` *fail-closed*, `ProxyReverso` restrito à sub-rede do proxy e Data Protection em volume privado (`dados_chaves`). Consulte [SECURITY.md](SECURITY.md) e [Guia 01 · Arquitetura](Docs/Manual/01-Arquitetura.md).

---

## Testes automatizados e resultados reais

```bash
# Testes unitários .NET (xUnit + TimeProvider, sem esperas reais)
dotnet test DadosEngenharia.Server.Tests/DadosEngenharia.Server.Tests.csproj -c Release

# Testes unitários Angular (Vitest, usando o CLI local sem npx)
cd DadosEngenharia.client && npm ci --ignore-scripts --no-audit --no-fund && ./node_modules/.bin/ng test --watch=false

# Dependências Python com verificação de wheels binários e hashes SHA-256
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
| **xUnit .NET** (`DadosEngenharia.Server.Tests`) | Windows e Docker Linux (`net10.0`) | **58 / 58 aprovados** (`9 s` Win / `9 s` Linux) · `ServicoAutenticacao`, `CookiesCsrf`, `ValidarCsrfAttribute`, `UtilitarioHashCli`, `SimulacaoController` e `ConfiguracaoHttps` em `100%`; `MonitorSimulacao` `94,1%`, `RepositorioParquet` `95,9%`, `Program.cs` `92,1%` |
| **Vitest Angular** (`app`, `login`, `sobre`, `csrf.interceptor`) | Windows (`Angular 22.3` / `Vitest 5.1`) | **38 / 38 aprovados** (LCOV `92,7%` linhas · `autenticacao.service.ts` e `csrf.interceptor.ts` em `100%`) · build de produção (`370,35 kB`) com **0 warnings** |
| **7 suítes Python locais** | Windows e Linux (dados isolados) | **7 / 7 aprovadas** (segurança/CSRF, enriquecimento/quarentena, HTTPS, sincronização, travamento 20 s + HTTP `409`, concorrência 60/60 e painel otimizado) |
| **Docker Linux end-to-end** (`teste_docker_linux.py`) | [CI #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) + daemon limpo `docker:29-dind` (29/12/2026) | **Aprovado (`7 min 35 s` na CI #48 · sessão real de `300,0 s` em `docker:29-dind`)** — 4 containers `healthy`, build preventivo de `dadosengenharia-etl:local` (`87029e0`) comprovado do zero em máquina limpa (e reutilizado sem rebuild em `55 s`), Caddy HTTPS com validação TLS estrita pela CA interna + teste isolado (`verify_code=62`), sub-rede `/24` dinâmica, travas cross-container (HTTP `409`), `450` registros, `150` TXT, `0` erros e persistência pós-restart ([relatório](Docs/Manual/2026-12-28-Homologacao-Docker-Linux.md)) |
| **SonarQube Cloud** ([painel](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia)) | GitHub Actions (`main` após [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) · `e0233fe`) | **Quality Gate aprovado** — **0 apontamentos abertos ou confirmados**, **0 novos Security Hotspots**, **100%** cobertura no código novo, **81,5%** geral, **0%** duplicação nova e **0,3%** geral *(zero apontamentos não garante ausência absoluta de defeitos)* |
| **Auditoria de dependências e segredos** | NuGet + npm + `pip-audit` + Gitleaks | **0 vulnerabilidades** (NuGet, npm, Python) · **0 segredos reais** |

### Benchmark da API otimizada (129.600 linhas · janela de 24 h)

Medido via `python tests/teste_painel_otimizado.py --benchmark` sobre um Parquet real de 129.600 registros (`958,5 KB`):

| Métrica | Legado `GET /api/RegistrosParquet` | Otimizado `GET /api/RegistrosParquet/painel` | Ganho |
|---|---:|---:|---|
| Payload JSON bruto | `27,24 MB` | **`10,55 KB`** | **-99,96%** (~2.644× menor) |
| Payload HTTP com `gzip` | `3,07 MB` | **`1,38 KB`** | **-99,96%** vs legado gzip |
| Latência 1ª leitura (fria) | `956,1 ms` (raw) / `598,6 ms` (gzip) | **`429,5 ms`** | **2,2× mais rápida** |
| Troca de sensor (cache quente, média 20 reqs) | `598,6 ms` | **`6,11 ms`** | **~98× mais rápida** |
| Polling inalterado (`ETag 304`) | `0 bytes` | **`4,66 ms` (`0 bytes`)** | Sem releitura nem serialização |
| Working Set na API | `63,0 → 178,1 MB` (`+115,1 MB`) | **`63,3 → 128,4 MB` (`+65,1 MB`)** | **-49,7 MB** sob carga |

---

## Estado atual vs. Roadmap planejado

### Implementado e validado
- [x] Pipeline desacoplado Python (NumPy + Polars + Parquet) com enriquecimento, retenção 24 h, deduplicação e quarentena.
- [x] Heartbeats independentes, duas travas de sincronização (Windows + Linux), HTTP `409` e retomada automática sem navegador.
- [x] API .NET 10 otimizada (`/painel`), cache por versão, ETag `304`, Brotli/Gzip e Data Protection persistente.
- [x] Autenticação por cookie `HttpOnly`/`SameSite=Strict`/`Secure`, PBKDF2 220k, token CSRF em memória (`csrfInterceptor`), rate limit `429` e logs `[LoggerMessage]`.
- [x] Dashboard Angular 22 + Chart.js responsivo (`320 px`, `390 px`, desktop), localização `pt-BR`, tela de login e página Sobre pública.
- [x] Documentação pública consolidada em GitHub Flavored Markdown (`Docs/Manual/README.md`) com SVGs versionados e cópias HTML offline preservadas fora do versionamento (`/Docs/HTML/`).
- [x] Dockerfiles multi-stage Linux endurecidos, `compose.yaml`, Caddy HTTPS e validação Linux completa de 300 s (inclusive do zero em daemon limpo `docker:29-dind`).
- [x] GitHub Actions (`.github/workflows/ci.yml`, `homologacao-completa.yml`, `validar-origem-main.yml`), separação de checks `CI · Portão de Qualidade` (`pull_request`) × `CI · Portão de Qualidade (Branch)` (`push`/`workflow_dispatch`) com exigência de SonarQube na `main` (PRs #22 e #25), Quality Gate aprovado (**0 apontamentos**) e rulesets `Protecao-develop` e `Protecao-main` ativas.

### Planejado (ainda não implementado ou não implantado)
- [ ] **Usabilidade, integridade operacional e demonstração local isolada (Etapas 20.2 e 20.3):** confirmação `<dialog>` antes da limpeza, bloqueio de limpeza durante pausa por falha, preservação do sensor selecionado na navegação, gráfico com `LinearScale` temporal, acessibilidade dos cartões e modo local isolado `.\iniciar-app.ps1 -Demo` (dados em `DadosDemo/`, credenciais e Data Protection efêmeros).
- [ ] **Governança e regressão complementares:** incorporar testes automatizados de regressão do build preventivo ETL na suíte `tests/` e configurar *GitHub Environments* (`homologacao` e `producao`).
- [ ] **Publicação no GHCR e deploy controlado na AWS EC2:** resolver pendências P0 de prontidão AWS (limites de recursos dos containers, rotação de logs, separação `.env` × `.env.docker`, healthcheck do Caddy para domínio real), medir capacidade real na instância e implantar com aprovação manual.
- [ ] **Histórico persistente de eventos:** `IRepositorioEventos` com provedor local (**SQLite**) e opção em nuvem (**Amazon DynamoDB**).
- [ ] **Relatórios assíncronos serverless na AWS:** exportação de Parquet por simulação para **Amazon S3** e geração de relatórios via **AWS Lambda** (com avaliação futura de SNS, Glue e Athena).

---

## Documentação técnica

Toda a documentação versionada está em GitHub Flavored Markdown a partir da **[Central de Manuais (`Docs/Manual/README.md`)](Docs/Manual/README.md)**:

- [Guia 01 · Arquitetura, Heartbeats e Segurança](Docs/Manual/01-Arquitetura.md)
- [Guia 02 · Capacidade da EC2](Docs/Manual/02-Capacidade-EC2.md)
- [Guia 03 · GitHub Actions, SonarQube Cloud e Proteção de Branches](Docs/Manual/03-GitHub-Actions.md)
- [Guia 03A · SonarQube Cloud · Análise, Cobertura e Quality Gate](Docs/Manual/03-SonarQube-Cloud.md)
- [Guia 03B · Ativação do CI e Checklist no GitHub](Docs/Manual/03-Ativacao-CI-Sonar.md)
- [Guia 04 · Docker Compose, Validação Linux e Deploy](Docs/Manual/04-Deploy.md)
- [Guia 05 · Simulação de Sensores e Enriquecimento](Docs/Manual/05-Simulacao-Sensores.md)
- [Guia 06 · Decisões Arquiteturais](Docs/Manual/06-Decisoes-Arquiteturais.md)
- [Guia 07 · Infraestrutura e Serviços AWS](Docs/Manual/07-Servicos-AWS.md)
- [Fluxo de Homologação e Produção](Docs/Manual/Fluxo-Homologacao-Producao.md)
- [Coleta, ETL e Heartbeats (Fluxogramas)](Docs/Manual/Fluxos-ETL-Heartbeat.md)
- [Homologação Docker Linux (28/12/2026)](Docs/Manual/2026-12-28-Homologacao-Docker-Linux.md)
- [Relatório de Auditoria Técnica Completa](Docs/Manual/2026-12-23-Auditoria-Tecnica-v2.md)
- [Planejamento de Desenvolvimento](Docs/Etapas-Desenvolvimento.md)
- [Guia de Execução de Scripts no Windows](Docs/Guia.md)

---

## Licença

Este projeto está licenciado sob a **Licença MIT** — consulte [LICENSE](LICENSE).

## Autor

**Weiderson Mendes Queiroz** — Analista Desenvolvedor Full Stack .NET

- GitHub: [https://github.com/Weiderson](https://github.com/Weiderson)
- LinkedIn: [https://www.linkedin.com/in/weiderson/](https://www.linkedin.com/in/weiderson/)
