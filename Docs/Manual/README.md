# Central de Manuais — DadosEngenharia

[← Voltar ao README principal](../../README.md) · [Planejamento de desenvolvimento](../Etapas-Desenvolvimento.md) · [Política de segurança](../../SECURITY.md)

Índice oficial da documentação técnica do **DadosEngenharia** em GitHub Flavored Markdown. Todos os diagramas utilizam Mermaid nativo ou arquivos SVG versionados em [`assets/diagramas/`](assets/diagramas/).

> **Versões HTML offline locais:** as cópias HTML originais continuam disponíveis localmente em `Docs/HTML/` (ignoradas pelo Git via `/Docs/HTML/` no `.gitignore`).

---

## Guias principais (01 a 07)

| Capítulo | Arquivo | Escopo principal |
|---|---|---|
| **Guia 01** | [Arquitetura, Heartbeats e Segurança](01-Arquitetura.md) | Componentes do sistema, fluxo de coleta e ETL, dois heartbeats independentes, duas travas de sincronização, API `/painel` e controles de autenticação/CSRF |
| **Guia 02** | [Capacidade da EC2](02-Capacidade-EC2.md) | Roteiro de medição de memória, swap, disco e CPU antes de hospedar o stack em instância Linux enxuta (~2 GiB RAM) |
| **Guia 03** | [GitHub Actions, SonarQube Cloud e GHCR](03-GitHub-Actions.md) | Workflows `ci.yml`, `homologacao-completa.yml` e `validar-origem-main.yml`, proteções `Protecao-develop` e `Protecao-main`, Quality Gate e roadmap GHCR |
| **Guia 03A** | [SonarQube Cloud · Análise, Cobertura e Quality Gate](03-SonarQube-Cloud.md) | Análise estática, cobertura multi-linguagem (`OpenCover`, `LCOV`, `XML`), evolução até 0 apontamentos no PR #21 e lições técnicas |
| **Guia 03B** | [Ativação do CI e Checklist no GitHub](03-Ativacao-CI-Sonar.md) | Ordem de ativação dos workflows, diagnóstico rápido de falhas por job e checklist de governança |
| **Guia 04** | [Docker Compose, Validação Linux e Deploy](04-Deploy.md) | Dockerfiles multi-stage endurecidos, `compose.yaml`, Caddy HTTPS, validação em daemon limpo (`docker:29-dind`), consumo de recursos e orientações para EC2 |
| **Guia 05** | [Simulação de Sensores e Enriquecimento](05-Simulacao-Sensores.md) | Catálogo [`sensores.json`](../../Scripts_ETL/sensores.json), curvas senoidais com NumPy, enriquecimento Polars/NumPy, referência nominal, desvio no Chart.js e plano de integração com API de campo / Lambda |
| **Guia 06** | [Decisões Arquiteturais](06-Decisoes-Arquiteturais.md) | Registro das escolhas técnicas (Parquet, duas travas, CSRF em memória, `/painel`, SQLite/DynamoDB e S3/Lambda futuros) |
| **Guia 07** | [Infraestrutura e Serviços AWS](07-Servicos-AWS.md) | Separação entre o que já opera localmente em Docker e o que permanece planejado na AWS (EC2, Budgets, S3, Lambda, DynamoDB, SNS, Glue e Athena) |

---

## Fluxogramas, relatórios e auditorias

| Documento | Descrição |
|---|---|
| [Fluxo de Homologação e Produção](Fluxo-Homologacao-Producao.md) | Da branch de trabalho até a `main` e etapas planejadas de GHCR e EC2 |
| [Coleta, ETL e Monitoramento (Heartbeats)](Fluxos-ETL-Heartbeat.md) | Diagramas de onde começa o ETL e como os dois heartbeats alimentam a API |
| [Homologação Docker Linux (28/12/2026)](2026-12-28-Homologacao-Docker-Linux.md) | Evidências da sessão real de 300 s, falhas, travas, memória e reprodução local |
| [Relatório de Auditoria Técnica Completa](2026-12-23-Auditoria-Tecnica-v2.md) | Auditoria técnica completa (31 seções) e histórico consolidado das correções até os PRs #20–#25 |
| [Planejamento da Página Sobre](Planejamento-Pagina-Sobre.md) | Especificação inicial da página pública `/#/sobre` (já implementada) |

---

## Planejamento e guias complementares (`Docs/`)

| Documento | Descrição |
|---|---|
| [Etapas de Desenvolvimento](../Etapas-Desenvolvimento.md) | Quadro unificado de entregas validadas e próximas frentes planejadas |
| [Guia de Execução de Scripts no Windows](../Guia.md) | Políticas do PowerShell (`ExecutionPolicy`) e comandos para `iniciar-app.ps1` e `Scripts_ETL/iniciar.ps1` |
| [Validação da Sincronização do ETL (21/12/2026)](../2026-12-21-Validacao-Sincronizacao-ETL.md) | Relatório histórico da introdução das duas travas independentes e da pausa de 20 s |
| [Arquitetura de Ingestão ETL v5 (histórico)](../fluxo-etl-dados-campo-v5.md) | Registro histórico do desenho inicial do pipeline TXT → Parquet e gravação atômica |
| [Frontend Angular Signals (histórico)](../guia-angular-signals-telemetria.md) | Registro histórico da primeira versão do frontend Angular com Signals |
| [CancellationToken e Leitura de Parquet (histórico)](../guia-cancellationtoken-parquet.md) | Nota técnica sobre cancelamento cooperativo na leitura assíncrona do Parquet |
| [Heartbeat e Deploy no Ubuntu/Lightsail (histórico)](../guia-heartbeat-e-deploy-ubuntu.md) | Registro histórico da fase inicial com `systemd` antes da migração para Docker Compose |

---

## Estado consolidado do projeto

- **Testes automatizados:** `58` testes xUnit (.NET 10), `38` testes Vitest (Angular 22, LCOV `92,7%`), `7` suítes Python locais e `1` suíte Docker Linux end-to-end (300 s reais comprovados inclusive em daemon limpo `docker:29-dind`).
- **SonarQube Cloud:** Quality Gate aprovado na `main`, `0` apontamentos abertos ou confirmados, `0` novos Security Hotspots, `100%` de cobertura no código novo, `81,5%` geral e `0,3%` de duplicação geral.
- **Governança no GitHub:** rulesets `Protecao-develop` e `Protecao-main` ativas, com `CI · Portão de Qualidade` restrito a `pull_request` (PR #22/#25), `CI · Portão de Qualidade (Branch)` em `push`/`workflow_dispatch` e `CI · Validar origem da branch` ativo na `main`.
- **Planejado (não implantado):** *GitHub Environments*, publicação por digest no GHCR, avaliação/deploy na AWS EC2, histórico de eventos (SQLite/DynamoDB) e relatórios assíncronos S3 + Lambda.
