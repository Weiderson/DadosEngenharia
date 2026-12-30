[← Central de manuais](README.md) · [Guia 03A · SonarQube Cloud](03-SonarQube-Cloud.md) · [Guia 03B · Ativação do CI](03-Ativacao-CI-Sonar.md)

> *Guia 03 / 07 · Proteções ativas e CI/CD · 29 dez 2026*

# GitHub Actions, SonarQube Cloud e GHCR

Pipeline de integração contínua (CI) implementada em `.github/workflows/ci.yml`, `.github/workflows/homologacao-completa.yml` e `.github/workflows/validar-origem-main.yml`, regras de proteção ativas para `develop` (`Protecao-develop`) e `main` (`Protecao-main`), análise via GitHub Actions integrada ao SonarQube Cloud e etapas futuras de publicação no GHCR (GitHub Container Registry) e implantação na AWS.

## Estado atual da integração (Implementado × Validado × Pendente)

- **Implementado no código:** workflows `ci.yml`, `homologacao-completa.yml` e `validar-origem-main.yml`, Actions fixadas por commit SHA, detecção de escopo documental (`escopo`), coleta de cobertura (.NET `OpenCover`, Angular `LCOV`, Python `Cobertura XML`), homologação Docker Linux isolada, job `sonarqube-cloud` e separação de `ci-status` entre `CI · Portão de Qualidade` (`pull_request`) e `CI · Portão de Qualidade (Branch)` (`push`/`workflow_dispatch`) com exigência explícita de sucesso do SonarQube na `main` (PRs #22 e #25).
- **Validado no GitHub (29/12/2026 · PRs #20–#25 · `develop` `c20816b` / `main` `56eb392`):** regras `Protecao-develop` (id `30708042`) e `Protecao-main` (id `30709732`, com ambos os checks `CI · Portão de Qualidade` e `CI · Validar origem da branch` ativos); análise do [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia) operando via GitHub Actions com `SONAR_TOKEN` e importação das três coberturas; execução pós-merge [#48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) aprovada em **7 min 35 s** com **58/58 testes xUnit**, **38/38 testes Angular**, **7 suítes Python**, homologação Docker Linux completa de 300 s (TLS validado pela CA interna do Caddy e sub-rede dinâmica), Quality Gate aprovado, **0 apontamentos abertos**, **0 novos Security Hotspots**, **100%** de cobertura no código novo e **81,5%** geral.
- **Validado em ambiente Docker limpo (Etapa 18.2):** o commit `87029e0` (construção preventiva de `dadosengenharia-etl:local` quando ausente antes da verificação TLS isolada) foi comprovado em daemon Docker Linux descartável (`docker:29-dind`, zero imagens prévias) com sessão completa de 300 s (`450` registros, `0` erros), reexecução sem rebuild (`55 s`) e teste controlado de falha de build.
- **Pendente de configuração externa / etapas futuras:** incorporar testes de regressão do build preventivo ETL na suíte `tests/`, avaliar mitigação contra edição de workflow em PR, configurar *GitHub Environments* (`homologacao` e `producao`), publicar imagens por digest no GHCR e realizar avaliação/implantação na AWS EC2.

**Homologação e produção · CI, Homologação Docker e SonarQube Cloud implementados (GHCR e EC2 planejados)**

![Fluxo de entrega: desenvolvimento à produção](assets/diagramas/03-fluxo-entrega-ci.svg)

[Ver fluxograma dedicado e critérios de aprovação →](Fluxo-Homologacao-Producao.md)

## 1. Revisar o projeto local

Na raiz do repositório, confira a branch ativa (`develop` ou `feature/*`), os arquivos alterados e certifique-se de que credenciais e arquivos de runtime não foram rastreados:

```bash
git branch --show-current
git status --short --untracked-files=all
git diff --check
```

Revise `appsettings.Production.json` e `.env.docker.example` antes de publicar. Exclua credenciais, arquivos de simulação e ambientes virtuais das imagens e do repositório.

## 2. Workflows implementados e portão único de qualidade

- **`.github/workflows/ci.yml` (CI · Qualidade, Segurança e Homologação):** dispara em `push` e `pull_request` para `develop` e `main`, além de execução manual (`workflow_dispatch` com opção de sessão real de 300 s).
- **Detecção de escopo sem travar checks:** o job `escopo` analisa o `git diff`; em alterações exclusivamente documentais (`Docs/`, `README.md`, `SECURITY.md` e `LICENSE`), os jobs pesados são pulados e o job consolidado `CI · Portão de Qualidade` (`ci-status`) aprova automaticamente sem deixar checks pendentes. Arquivos de configuração de segurança (como `.gitleaksignore`) disparam sempre a CI completa.
- **Jobs paralelos independentes:**
    - `backend-dotnet`: .NET 10, cache NuGet, build Release (`dotnet msbuild ... -clp:NoSummary -nologo`), 58 testes xUnit com cobertura `OpenCover` e auditoria NuGet (direta e transitiva).
    - `frontend-angular`: Node.js 24, cache npm, `npm ci --ignore-scripts`, `npm audit`, 38 testes Vitest com cobertura `LCOV` (normalizada para a raiz) e build de produção com `./node_modules/.bin/ng` (sem `npx`).
    - `python-etl`: Python 3.13, cache pip ativo (`--require-hashes --only-binary :all:` sem `--no-cache-dir` no runner para popular `~/.cache/pip` mantendo verificação SHA-256) tanto para `Scripts_ETL/requirements.txt` quanto para `.github/requirements-ci-tools.txt`, `pip-audit --strict --require-hashes --disable-pip`, execução das **7 suítes Python no Linux** e geração de cobertura XML consolidada via `coverage.py`.
    - `docker-homologacao`: valida `compose.yaml`, constrói imagens `web` e `etl` (mantendo `--no-cache-dir` dentro do `Scripts_ETL/Dockerfile`), valida `UID 1654` e executa `tests/teste_docker_linux.py --pular-300s` em PRs (ou sessão completa de 300 s reais em `push` para `main` / `workflow_dispatch`), removendo containers/redes/volumes com `if: always()`.
- **`.github/workflows/homologacao-completa.yml`:** execução manual dedicada com build `--no-cache`, sessão completa de **300 segundos reais**, publicação do log de métricas como artefato e limpeza garantida com `if: always()`.
- **`.github/workflows/validar-origem-main.yml` (Etapa 13):** workflow independente com `permissions: {}` (sem checkout, sem segredos e sem execução de código do PR) que emite o job `CI · Validar origem da branch` em todo Pull Request destinado à `main`, aceitando exclusivamente a branch `develop` do próprio repositório.
- **Compatibilidade Windows × Linux:** todas as 7 suítes automatizadas Python executam nativamente no runner Linux; apenas os scripts interativos de desenvolvimento local (`iniciar-app.ps1`, `Scripts_ETL/iniciar.ps1`) e a medição de memória WorkingSet no modo `--benchmark` de `teste_painel_otimizado.py` são específicos do Windows.

## 2.1. Quality Gate do SonarQube × CI · Portão de Qualidade

Embora atuem de forma complementar na proteção do repositório, os dois mecanismos têm responsabilidades distintas:

- **Quality Gate do SonarQube Cloud (`sonarqube-cloud`):** avalia a qualidade estática e de segurança do código analisado (C#, TypeScript, Python e Dockerfiles) — bugs, vulnerabilidades, *security hotspots*, duplicação e cobertura consolidada (`OpenCover`, `LCOV` e `Cobertura XML`). Se qualquer critério falhar, o scanner retorna erro via `sonar.qualitygate.wait=true` e reprova o job `sonarqube-cloud`.
- **CI · Portão de Qualidade (`ci-status` no GitHub Actions):** é o check obrigatório exigido tanto pela regra `Protecao-develop` quanto pela regra `Protecao-main`. Ele consolida os resultados de todos os jobs aplicáveis (`backend-dotnet`, `frontend-angular`, `python-etl`, `docker-homologacao` e `sonarqube-cloud`). Para alterações de código, todos os testes obrigatórios devem passar; a exigência do SonarQube depende da branch de destino.

**Fluxo de aprovação na branch `main`**

```mermaid
flowchart TD
    A[Pull Request] --> B[GitHub Actions]
    B --> C[Testes .NET]
    B --> D[Testes Angular]
    B --> E[Testes Python]
    B --> F[Docker Linux]
    C --> G[SonarQube]
    D --> G
    E --> G
    G --> H{Quality Gate do Sonar}
    H -->|Aprovado| I[Portão de Qualidade da CI]
    H -->|Reprovado| J[CI reprovada]
    F --> I
    I --> K{Tudo aprovado?}
    K -->|Sim| L[Merge liberado]
    K -->|Não| J
```

**Escopo do fluxograma (`main`):** o diagrama acima representa o fluxo completo de Pull Requests internos destinados à `main` (e pushes na `main`), onde o SonarQube Cloud recebe a cobertura de .NET, Angular e Python e seu Quality Gate alimenta o `CI · Portão de Qualidade` junto com a homologação `Docker Linux`.

### Comportamento por branch e antes/depois do merge

- **Em `develop` (homologação):** PRs e pushes de código executam os quatro blocos técnicos em paralelo (`Testes .NET`, `Testes Angular`, `Testes Python` e `Docker Linux` rápido com `--pular-300s`). Por limitação do plano gratuito do SonarQube Cloud (que analisa apenas a branch principal `main` e PRs direcionados a ela) e para não expor `SONAR_TOKEN` em forks externos, `sonarqube-cloud` fica `skipped` e `ci-status` aceita esse estado como esperado.
- **Em `main` (produção):** além dos quatro blocos técnicos, PRs internos com código e pushes na `main` acionam `sonarqube-cloud` com importação das três coberturas e `sonar.qualitygate.wait=true`. No `push` pós-merge na `main`, `docker-homologacao` executa também a sessão completa de 300 s reais.
- **Antes × depois do merge:** no Pull Request (*antes do merge*), as regras `Protecao-develop` e `Protecao-main` impedem a integração enquanto `CI · Portão de Qualidade` não for aprovado. Após o merge (*push*), a CI reexecuta sobre o estado integrado para atualizar os indicadores; se falhar depois do merge, o merge não é desfeito automaticamente e a correção deve entrar por novo PR.
- **Alterações exclusivamente documentais:** quando o job `escopo` confirma que todos os arquivos alterados estão em `Docs/`, `README.md`, `SECURITY.md` ou `LICENSE`, os jobs pesados são pulados e `ci-status` aprova imediatamente (comportamento validado em PR documental para `develop`). Qualquer arquivo de código, workflow ou segurança (como `.gitleaksignore`) dispara a CI completa.
- **Análise via GitHub Actions ativa:** a migração do SonarQube Cloud (desativação da *Automatic Analysis* e cadastro de `SONAR_TOKEN`) foi concluída e validada nos PRs #6, #7 e #10, importando os relatórios `OpenCover` (.NET), `LCOV` (Angular) e `Cobertura XML` (Python) com Quality Gate ativo na `main`.

## 2.2. Do Pull Request à validação pós-merge

O diagrama acompanha uma alteração de código. Em `develop`, a CI valida a aplicação. No PR para `main`, o GitHub também confere a origem da alteração e exige a aprovação do Quality Gate. Algumas verificações rodam em paralelo.

![O PR para develop depende dos testes. O PR de develop para main exige a origem correta, os testes e o Quality Gate. Uma reprovação bloqueia o merge. Após o merge, a CI valida a main.](assets/diagramas/03-pr-validacao-pos-merge.svg)

<details>
<summary>Código Mermaid do fluxograma</summary>

```text
flowchart TD
    A[Alteração de código] --> B[PR para develop]
    B --> C[Testes GitHub Actions]
    C --> D{Aprovado?}
    D -- Não --> E[Merge bloqueado]
    D -- Sim --> F[Merge na develop]
    F --> G[PR para main]
    G --> H[Validar origem]
    H --> I[Testes completos]
    I --> J[SonarQube Cloud]
    J --> K{Quality Gate aprovado?}
    K -- Não --> E
    K -- Sim --> L[Portão de Qualidade do PR]
    L --> M[Merge na main]
    M --> N[Validação pós-merge]

    style E fill:#fee2e2,stroke:#dc2626,color:#991b1b
    style M fill:#dcfce7,stroke:#16a34a,color:#166534
    style J fill:#dbeafe,stroke:#2563eb,color:#1e40af
    style L fill:#fef3c7,stroke:#d97706,color:#92400e
```

</details>

**Qual resultado libera o merge?** As regras de proteção exigem `CI · Portão de Qualidade` no PR. Pushes e execuções manuais usam `CI · Portão de Qualidade (Branch)`. Assim, o resultado do push em `develop` fica separado do resultado do PR para `main`, mesmo quando os dois usam o mesmo commit.

Em alterações de código para a `main`, o portão reprova se o SonarQube falhar, for cancelado ou for ignorado. A análise pós-merge verifica o código já integrado. Uma falha nessa fase exige investigação e não desfaz o merge.

## 3. Ativação manual do SonarQube Cloud (plano gratuito)

1. **Confirmar identificadores:** Project Key `Weiderson_DadosEngenharia` e Organization Key `weiderson` (visível na URL `https://sonarcloud.io/organizations/weiderson/projects` e em *Information* do projeto).
2. **Desativar Automatic Analysis (obrigatório):** no SonarQube Cloud, acesse *Project → Administration → Analysis Method* e desative **Automatic Analysis**. A análise automática conflita com a análise baseada em CI via `SonarScanner for .NET`.
3. **Gerar e cadastrar `SONAR_TOKEN`:** no SonarQube Cloud, gere um token em *My Account → Security → Generate Tokens*. No GitHub, acesse *Settings → Secrets and variables → Actions → New repository secret*, crie `SONAR_TOKEN` com esse valor e nunca o versione no repositório.
4. **Escopo do job `sonarqube-cloud`:** roda apenas em `push` para `main`, em PRs internos destinados à `main` e em `workflow_dispatch` na `main` (respeitando o limite do plano gratuito e sem expor secrets em PRs de forks externos nem usar `pull_request_target`). Importa OpenCover (.NET), LCOV (Angular) e Cobertura XML (Python), e aguarda o Quality Gate com `sonar.qualitygate.wait=true`.

## 4. Proteção das branches `develop` e `main`

As duas branches permanentes do repositório possuem regras de proteção (*Rulesets*) criadas, ativadas e verificadas em **28/12/2026**. Nenhuma alteração entra por push direto em `develop` (homologação) nem em `main` (produção): toda mudança passa por Pull Request (PR) e pelo check obrigatório `CI · Portão de Qualidade` do GitHub Actions.

### 4.1. Configurações reais no GitHub (develop × main)

| Configuração | `develop` | `main` |
| --- | --- | --- |
| Nome da regra | `Protecao-develop` | `Protecao-main` |
| Status | `Active` | `Active` |
| Finalidade | Homologação | Produção |
| Bloquear exclusão | Sim | Sim |
| Bloquear force push | Sim | Sim |
| Pull Request obrigatório | Sim | Sim |
| Aprovações obrigatórias | 0 | 0 |
| Resolver conversas antes do merge | Não | Sim |
| Métodos de merge permitidos | Merge e Squash | Merge |
| Exigir branch atualizada | Sim | Sim |
| `CI · Portão de Qualidade` obrigatório | Sim | Sim |
| `CI · Validar origem da branch` obrigatório | Não | Sim (ativo desde 28/12/2026) |
| Origem da verificação | GitHub Actions (`integration_id: 15368`) | GitHub Actions (`integration_id: 15368`) |
| Lista de exceções | Vazia | Vazia |
| Deploy obrigatório | Não | Não |
| Assinatura digital obrigatória | Não | Não |

### 4.2. Finalidade das regras e diferenças entre as branches

- **Bloquear exclusão e `force push`:** protege o histórico das duas branches permanentes contra remoção acidental ou reescrita de commits.
- **Pull Request obrigatório e lista de exceções vazia:** garante que toda alteração — inclusive do administrador do repositório — passe pelo mesmo fluxo auditável de PR e verificações automatizadas.
- **Zero aprovações obrigatórias (`0`):** permite o desenvolvimento individual sem bloqueio artificial de autor único, mantendo obrigatórios o Pull Request, a branch atualizada e o check `CI · Portão de Qualidade`. Em trabalho em equipe, basta elevar esse número para 1 ou mais revisores.
- **Exigir branch atualizada + origem `GitHub Actions`:** impede integrar código testado contra uma base antiga e garante que somente o check oficial emitido pelo GitHub Actions libere o merge.
- **Resolver conversas antes do merge (`Não` na `develop` / `Sim` na `main`):** na `develop`, comentários abertos não travam ciclos rápidos de homologação; na `main`, toda pendência apontada em revisão precisa estar resolvida antes de promover para produção.
- **Métodos de merge (`Merge e Squash` na `develop` / apenas `Merge` na `main`):** na `develop`, *Squash* permite compactar vários commits intermediários de uma branch de trabalho; na `main`, restringir a *Merge* preserva a rastreabilidade exata do commit homologado vindo da `develop`.
- **Deploy e assinatura digital desativados (`Não`):** o deploy automatizado na AWS ainda não existe (etapa futura) e a assinatura criptográfica GPG/SSH não é exigida nesta fase.

### 4.3. Fluxo de desenvolvimento com proteções ativas

**Do desenvolvimento local à AWS · etapas ativas e evolução futura**

![Fluxo de desenvolvimento com proteções da develop e main](assets/diagramas/03-fluxo-protecoes-branches.svg)

### 4.4. Validação da origem dos PRs para `main` (Etapa 13) e proteção de workflows

O workflow `.github/workflows/validar-origem-main.yml` garante que a `main` receba alterações somente via promoção da `develop` do próprio repositório, sem depender de filtro de caminhos e sem executar código do PR:

| Origem | Destino | Comportamento |
| --- | --- | --- |
| `feature/*`, `fix/*`, `docs/*` | `develop` | Permitido (passa por `CI · Portão de Qualidade`) |
| `develop` (mesmo repositório) | `main` | Permitido (passa por `CI · Validar origem da branch` + `CI · Portão de Qualidade` + Sonar) |
| Qualquer outra branch (ex.: `feature/*`, `fix/*`, `docs/*`) | `main` | Bloqueado explicitamente por `CI · Validar origem da branch` |
| Fork externo (mesmo chamado `develop`) | `main` | Bloqueado explicitamente (`head.repo.full_name != github.repository`) |

- **Segundo check obrigatório confirmado ativo em `Protecao-main` (auditoria 18.3 · 29/12/2026):** consulta direta às rulesets do repositório confirmou que `Protecao-develop` (id `30708042`) e `Protecao-main` (id `30709732`) estão ativas sem regras clássicas sobrepostas, com lista de exceções vazia (`bypass_actors: []`) e com `CI · Validar origem da branch` já exigido ao lado de `CI · Portão de Qualidade` na `main` (ambos vinculados ao GitHub Actions, `integration_id: 15368`).
- **Achado da auditoria 18.3 — colisão de nome entre `push` e `pull_request` (corrigido nos PRs #22 e #25):** no PR #21 (`develop → main`, commit `0a78cee`), o check `CI · Portão de Qualidade` da execução `push` em `develop` (Run #46, onde `sonarqube-cloud` é pulado) concluiu com `success` às `16:27:30Z` — 2 min 06 s antes de o mesmo check do evento `pull_request` (Run #47, após o SonarQube Cloud) finalizar às `16:29:36Z–16:29:40Z`. Como o GitHub avalia checks obrigatórios por `(commit SHA, nome do check, origem)`, o botão de merge ficou temporariamente liberado enquanto o SonarQube ainda executava. **Solução aplicada em `.github/workflows/ci.yml` (PRs #22 e #25):** `ci-status` passou a emitir `CI · Portão de Qualidade` exclusivamente em eventos `pull_request` e `CI · Portão de Qualidade (Branch)` em `push`/`workflow_dispatch`, além de exigir explicitamente `RES_SONAR == "success"` quando `ALVO_MAIN == "true"` em alterações de código.
- **Limitação de edição do próprio workflow em PR e mitigações no plano GitHub Free:** em eventos `on: pull_request`, o GitHub executa o YAML do próprio PR (permitindo, em tese, editar o arquivo antes do merge). No plano gratuito de conta pessoal (sem *Push rules / File path restrictions*), as defesas práticas compatíveis são: (1) manter *Require approval for all outside collaborators* em *Settings → Actions → General*; (2) manter `ci.yml` em `pull_request` (nunca usar `pull_request_target` com checkout/secrets); (3) avaliar migrar apenas `validar-origem-main.yml` (100% metadados, `permissions: {}`, sem checkout) para `pull_request_target` para que execute sempre a versão da `main`; e (4) adicionar `.github/CODEOWNERS` com revisão consciente de diffs em `.github/workflows/`.

### 4.5. Como conferir as proteções e tratar falhas

1. **Conferir no GitHub:** em *Settings → Rules → Rulesets*, abra `Protecao-develop` e `Protecao-main`. Confirme o status *Active*, o alvo correto, os checks com origem *GitHub Actions* (`CI · Portão de Qualidade` em ambas e `CI · Validar origem da branch` na `main`), a exigência de branch atualizada e, na `main`, *Require conversation resolution* + apenas *Merge*.
2. **GitHub Environments (`homologacao` e `producao` · planejados):** criar `homologacao` (restrito a `develop` e `main`) e `producao` (restrito à `main`, com *Required reviewers* antes do futuro deploy na EC2).
3. **Reexecução em caso de falha:** para erro transitório de rede ou runner, use *Re-run failed jobs* na aba *Actions*; para falha de código, teste ou Quality Gate, corrija na branch de trabalho e envie novo commit (a execução anterior do PR é cancelada automaticamente).

## 5. Próxima etapa planejada: GHCR e produção na EC2

A publicação das imagens `web` e `etl` no **GHCR** (com digests imutáveis `@sha256:...`) e a promoção controlada para a instância EC2 de produção com aprovação manual permanecem planejadas para etapa posterior, reutilizando o fluxo já validado em `compose.yaml` e no [Guia 04 · Deploy](04-Deploy.md).

## 6. Incidente real do PR #1 (Etapa 11.1 · Diagnóstico e Correções)

Na primeira execução real da pipeline no PR #1 (`ci/github-actions-sonar → develop`, run `52281360857`, commit `db4ba2e`), os jobs `escopo`, `backend-dotnet`, `frontend-angular` e `docker-homologacao` foram aprovados, `sonarqube-cloud` foi corretamente ignorado (`skipped` em PR para `develop`) e duas correções concretas foram identificadas e resolvidas:

1. **Condição de corrida Kestrel TLS no Linux (`tests/teste_https.py`, L75):**
    - **Sintoma reproduzido:** em 15 execuções em container Linux `mcr.microsoft.com/dotnet/sdk:10.0`, o cenário Kestrel TLS falhou em **5 de 15** execuções recebendo `(200, None)` em vez de `(307, 'https://127.0.0.1:<porta>/api/auth/sessao')`.
    - **Causa raiz confirmada:** o Kestrel abre o socket da primeira URL (`http://127.0.0.1:<porta>`) antes de concluir o carregamento do certificado `dev-certs` e registrar a segunda URL (`https://localhost:<porta>`) em `IServerAddressesFeature.Addresses` (`app.Urls`). Durante essa janela de milissegundos, `app.Urls.Any(u => u.StartsWith("https://"))` retornava `false`, pulando `UseHttpsRedirection()`.
    - **Solução aplicada:** criada a classe `DadosEngenharia.Server/Seguranca/ConfiguracaoHttps.cs` (com 3 testes xUnit em `ConfiguracaoHttpsTests.cs`) para resolver antecipadamente a porta HTTPS explícita a partir de `HTTPS_PORT`, `ANCM_HTTPS_PORT`, `HTTPS_PORTS` e `--urls`/`ASPNETCORE_URLS` e registrá-la em `AddHttpsRedirection(o => o.HttpsPort = ...)` em `Program.cs`, preservando o fallback de `app.Urls` para porta dinâmica `:0`. Em `tests/teste_https.py`, todas as asserções foram preservadas com mensagens detalhadas e espera pela abertura da porta HTTPS quando `tls=True`. Revalidação no Linux: **0/15 falhas** mesmo sob disparo imediato na porta HTTP.
2. **Alertas de segurança do SonarQube Cloud nos workflows (3 ocorrências Medium):**
    - **Causa:** ramos `else` sem `--require-hashes` em `.github/workflows/ci.yml` (L237 e L372) e `.github/workflows/homologacao-completa.yml` (L59), além da instalação sem hashes de `pip-audit` e `coverage`.
    - **Solução aplicada:** incorporado seletivamente `Scripts_ETL/requirements.txt` travado com hashes SHA-256 do commit `1acb226` (sem merge da branch `fix/sonar-docker-security`), criado `.github/requirements-ci-tools.txt` (28 pacotes diretos e transitivos de `pip-audit==2.10.1` e `coverage==7.18.0` com hashes SHA-256 oficiais) e eliminados todos os fallbacks sem `--require-hashes --only-binary :all:`.
3. **Portão de Qualidade (`ci-status`):** confirmado que a reprovação de `CI · Portão de Qualidade` no PR #1 foi consequência direta da falha do job obrigatório `python-etl`, mostrando como o resultado da CI é calculado enquanto `sonarqube-cloud` permanece `skipped` em PRs para `develop`.

## 7. Revisão técnica da execução #21 (Etapa 14 · 12 avisos)

Após o merge do PR #10 na `main` (execução #21, run `52360294684`, commit `1098cee`), todos os jobs e o Quality Gate foram aprovados, mas foram registrados **12 avisos**. Na branch `fix/ci-warnings-security`, cada grupo foi tratado sem silenciar regras (`NOSONAR`) nem reduzir segurança:

- **Cache do `pip` inexistente (2 avisos em `ci.yml`):** `actions/setup-python` habilitava `cache: pip` enquanto `pip install` passava `--no-cache-dir`. Removido `--no-cache-dir` apenas nos workflows do runner (mantendo `--require-hashes --only-binary :all:` no CI e mantendo `--no-cache-dir` no `Scripts_ETL/Dockerfile`). Validado em container Linux (`/root/.cache/pip` populado com 15 arquivos).
- **Operações assíncronas (5 avisos `S6966` em `Program.cs`):** CLI `--gerar-hash` extraído para `UtilitarioHashCli.cs` com `ReadLineAsync`, `WriteAsync` e `WriteLineAsync` (cobertura 100% em `UtilitarioHashCliTests.cs`) e `app.Run()` atualizado para `await app.RunAsync()`.
- **Liberação de bloqueios (2 avisos `S2222` em `TravaDados.cs`):** `TravaDados.Adquirir` refatorado para execução em escopo `TravaDados.Executar(...)` mantendo `SemaphoreSlim.Wait` e `Release` no mesmo método com `try/finally`, mais compilação única sem duplicação no job `sonarqube-cloud` (evitando avisos duplicados).
- **Cookies em `ValidarCsrfAttribute.cs:47` (2 avisos `S3330` + 1 aviso `S2092`):** confirmados como **comportamento intencional** do cookie de transporte `XSRF-TOKEN` exigido pelo `withXsrfConfiguration` do Angular (`HttpOnly = false`; `Secure = true` em produção/HTTPS e condicional apenas em HTTP local de desenvolvimento). Os cookies sensíveis (`DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery`) mantêm sempre `HttpOnly = true`, `SameSite = Strict` e `Secure = Always` em produção. Nenhuma regra foi silenciada no código.

### 7.1. Avisos restantes e duplicidade na execução #25 (Etapa 15 · commit `4d9a713`)

A execução #25 confirmou a eliminação dos nove avisos corrigidos na Etapa 14 (cache do `pip`, `S6966` e `S2222`), mantendo três avisos distintos impressos em duplicidade no job `sonarqube-cloud` (seis anotações no total). Na branch `fix/sonar-remaining-warnings`:

- **`HashSenhaTests.cs:52` (`S2699`):** o teste de `EqualizarTempoVerificacao` validava ausência de exceção sem asserção explícita. Atualizado para usar `Record.Exception(...)` + `Assert.Null(...)` para senha vazia e preenchida.
- **`ValidarCsrfAttribute.cs:47` (`S3330` e `S2092`):** mantidos sem `NOSONAR` nem enfraquecimento de segurança — `XSRF-TOKEN` precisa ser lido pelo Angular (`HttpOnly = false`) e aceitar loopback HTTP local em `Development`, mantendo `Secure = true` em produção e HTTPS. Ampliadas as asserções de cookies em `InicializacaoAplicacaoTests.cs` cobrindo Development HTTP, Development HTTPS e Production HTTPS.
- **Duplicidade de avisos no GitHub Actions:** o log bruto da execução #25 mostrou compilação única (`3 Warning(s)`), mas o `ConsoleLogger` do MSBuild repetiu os três avisos após `Build succeeded.`, fazendo o *problem matcher* do `actions/setup-dotnet` registrar duas anotações por diagnóstico. Como o wrapper `dotnet build` anexa `-clp:Summary` após os argumentos do usuário, o workflow `ci.yml` passou a invocar `dotnet msbuild ... -clp:NoSummary -nologo` em `backend-dotnet` e `sonarqube-cloud`, emitindo cada aviso exatamente uma vez sem ocultar diagnósticos nem alterar o SonarScanner.

### 7.2. Revisão final de segurança na execução #29 (Etapa 16 · commit `c510ab2`)

Após o PR #14, a execução #29 da `main` (run `52413554452`) aprovou todos os jobs e o Quality Gate e confirmou a redução progressiva de **12 avisos** (execução #21) → **6 avisos** (execução #25) → **2 avisos** (execução #29), restando apenas `S2092` (`Secure`) e `S3330` (`HttpOnly`) em `ValidarCsrfAttribute.cs:47`.

- **Alerta de segurança × vulnerabilidade confirmada:** `S2092` e `S3330` são *Security Hotspots* — sinalizam pontos sensíveis que exigem análise humana no contexto da aplicação, e não vulnerabilidades confirmadas.
- **Decisão técnica baseada em Angular, ASP.NET Core, OWASP e SonarSource:** os cookies sensíveis (`DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery`) mantêm sempre `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção. O cookie `XSRF-TOKEN` precisa de `HttpOnly = false` para o interceptor nativo do Angular (`withXsrfConfiguration`) ler o `RequestToken` e usa `Secure = !ambienteDesenvolvimento || context.Request.IsHttps` (sempre `Secure` em produção/HTTPS; sem `Secure` apenas em HTTP loopback local). A implementação foi preservada sem `NOSONAR` nem alterações arquiteturais desnecessárias, com **57 testes xUnit** (incluindo testes independentes para CSRF, logout e expiração fixa com `TimeProvider`, sem esperas reais).
- **Revisão manual no SonarQube Cloud:** consulte o procedimento passo a passo em [Guia 03A · Revisão manual de Security Hotspots](03-SonarQube-Cloud.md).

### 7.3. Eliminação dos avisos `S2092` e `S3330` na execução #33 (Etapa 16.2 · commit `52889e5`)

Na Etapa 16.2 (branch `fix/sonar-zero-cookie-warnings`), foram avaliadas quatro alternativas arquiteturais para os dois últimos alertas em `ValidarCsrfAttribute.cs:47`: manter o cookie `XSRF-TOKEN` (opção A), exigir HTTPS também em desenvolvimento local (opção B — eliminaria apenas `S2092`, mantendo `S3330`), trafegar o `RequestToken` por JSON mantendo-o somente em memória no Angular com `HttpInterceptor` (opção C) ou substituir por `Sec-Fetch-Site` isolado (opção D).

- **Escolha técnica (Opção C):** o cookie legível por JavaScript `XSRF-TOKEN` foi removido. `CookiesCsrf.Emitir` passou a retornar apenas o `RequestToken` do `IAntiforgery` no corpo JSON de `/api/auth/csrf`, `/api/auth/sessao`, `/api/auth/login` e `/api/auth/logout`. Restam somente os cookies `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery`, ambos com `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção.
- **Frontend Angular:** criado `csrfInterceptor` (`DadosEngenharia.client/src/app/csrf.interceptor.ts`) e armazenamento exclusivo em memória em `AutenticacaoService` (sem `localStorage`, `sessionStorage` ou `document.cookie`), com validação de payload em tempo de execução, controle de geração de sessão contra respostas atrasadas, deduplicação de chamadas simultâneas, envio restrito a requisições mutantes de mesma origem para `/api/*`, bloqueio controlado (`CSRF_INDISPONIVEL`) sem encaminhar mutações sem token válido e sem retentativas em loop.
- **Verificação local do analisador:** validado em container Linux com `SonarAnalyzer.CSharp 10.*` (mesma família do `csharpenterprise 10.38` usado na execução #33): queda de **2 avisos → 0 avisos** (`S2092` e `S3330` eliminados sem `NOSONAR`, `SuppressMessage` ou exclusões). Confirmado oficialmente na execução #43 da `main` (PR #18, commit `8969f6e`): **0 Security Hotspots**, **96,2%** de cobertura no código novo e Quality Gate aprovado.

### 7.4. Correção das 13 ocorrências e consolidação na `main` (Etapas 16.3 e 17 · PRs #20 e #21)

Mesmo com o Quality Gate aprovado na execução #43 (critério aplicado sobre o *New Code*), o código completo (*Overall Code*) ainda exibia 13 ocorrências abertas. Todas foram corrigidas sem supressões na branch `fix/sonar-quality` e integradas via [PR #20](https://github.com/Weiderson/DadosEngenharia/pull/20) (`develop`, commit `0a78cee`, CI #45) e [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) (`main`, commit `e0233fe`, CI #47):

- **Segurança em `tests/teste_docker_linux.py` (4 ocorrências · `S4830` ×2, `S5527`, `S1313`):** substituído o cliente TLS sem validação por validação estrita usando somente o certificado público raiz da CA interna do Caddy (`/data/caddy/pki/authorities/local/root.crt`) em diretório temporário, somada a um servidor TLS efêmero isolado que comprova diretamente no cliente a aceitação de `localhost` e a rejeição de CA não confiável e de hostname incompatível (`ssl.SSLCertVerificationError`, `verify_code=62`); sub-rede fixa substituída por seleção aleatória `/24` via IPAM do Docker com tratamento de conflitos, limpeza em `finally` e suporte a `DADOS_PROXY_SUBNET`. No commit `87029e0` (PR #20), foi adicionada construção preventiva da imagem `dadosengenharia-etl:local` quando ausente antes da verificação TLS isolada (comprovada na Etapa 18.2 em daemon Docker Linux limpo `docker:29-dind`).
- **Confiabilidade em testes Python (8 ocorrências · `S1244`):** criado `tests/_comparacao.py` com `math.isclose` (`rel_tol=1e-9`, `abs_tol=1e-9`, rejeição de `NaN`/infinitos/não numéricos e testes de limite), aplicado em `teste_concorrencia_parquet.py` (4), `teste_docker_linux.py` (3) e `teste_painel_otimizado.py` (1 + 1 negativo).
- **Manutenibilidade em `ServicoAutenticacao.cs` (1 ocorrência · `CA1873`):** logging estruturado migrado para `[LoggerMessage]` gerado em tempo de compilação, eliminando criação de array quando o nível de log está desativado, sem expor senhas ou hashes e validado em novo teste xUnit (**58/58**).
- **Confirmação oficial na `main` ([GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) · 29/12/2026):** execução pós-merge concluída com sucesso em **7 min 35 s** (.NET 10, Angular, Python/ETL, Docker Linux 300 s, HTTPS/CSRF, SonarQube Cloud e `CI · Portão de Qualidade`). No [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia): Quality Gate aprovado, **0 apontamentos abertos ou confirmados**, **0 novos apontamentos**, **0 novos Security Hotspots**, **100%** de cobertura no código novo, **81,5%** de cobertura geral, **0%** de duplicação no código novo e **0,3%** de duplicação geral.
