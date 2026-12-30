[← Guia 03 · GitHub Actions](03-GitHub-Actions.md) · [Guia 03A · SonarQube Cloud](03-SonarQube-Cloud.md) · [Planejamento](../Etapas-Desenvolvimento.md) · [Central de manuais](README.md)

# Ativação do CI e Checklist no GitHub

O que acontece com cada alteração até chegar à `main`, na ordem de ativação e diagnóstico de falhas.

## 1. O que já foi validado

Os workflows (`ci.yml`, `homologacao-completa.yml` e `validar-origem-main.yml`), as regras de proteção (`Protecao-develop` e `Protecao-main`), a separação de checks `CI · Portão de Qualidade` (`pull_request`) × `CI · Portão de Qualidade (Branch)` (`push`/`workflow_dispatch`) com obrigatoriedade de sucesso do SonarQube na `main` (PRs #22 e #25), a análise do [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia) via GitHub Actions (`SONAR_TOKEN` ativo, *Automatic Analysis* desativada e importação das três coberturas) e a sessão Docker Linux de 300 s já estão validados no GitHub.

Após o [PR #20](https://github.com/Weiderson/DadosEngenharia/pull/20) (`0a78cee`), o [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) (`e0233fe`), a execução pós-merge [GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) (`7 min 35 s`) e os PRs #22–#25 (`main` `56eb392`), o projeto mantém **58 testes .NET**, **38 testes Angular**, **7 suítes Python** (`88%` de cobertura em `Scripts_ETL/`), homologação Docker Linux de 300 s (também comprovada do zero em `docker:29-dind`), **0 apontamentos abertos**, **0 novos Security Hotspots**, **100%** de cobertura no código novo e **81,5%** geral.

**Pendente de configuração externa / próximas etapas:** configurar *GitHub Environments* (`homologacao` e `producao`), publicar imagens por digest no GHCR, avaliar a capacidade real da EC2 e implantar na AWS.

## 2. Fluxo de uma alteração de código

```mermaid
flowchart TD
    A["feature/* ou fix/* → PR para develop"] --> B["GitHub Actions · identificar arquivos alterados (escopo)"]
    B --> C[".NET · Angular · Python<br/>Compilar, testar, auditar e gerar cobertura"]
    C --> D["Homologação temporária em Docker Linux<br/>Teste rápido no PR (--pular-300s)"]
    D --> E{"CI · Portão de Qualidade<br/>aprovado?"}
    E -->|"Não"| F["Corrigir na branch de origem e repetir"]
    F -.-> A
    E -->|"Sim"| G["Revisar e integrar em develop"]
    G --> H["PR interno de develop para main"]
    H --> I["CI · Validar origem da branch + testes + SonarQube Cloud"]
    I --> J{"Origem, CI e<br/>Quality Gate aprovados?"}
    J -->|"Não"| K["Consultar erros, corrigir em branch e repetir"]
    K -.-> A
    J -->|"Sim"| L["Revisar e integrar em main"]
    L --> M["Push na main · nova análise Sonar + sessão Docker de 300 s"]
```

Os testes de `.NET`, `Angular`, `Python` e `Docker` rodam em paralelo. O job do Sonar fica fora dos PRs para `develop` e de forks externos. Um PR exclusivamente documental conclui o check agregado sem deixar verificações pendentes.

## 3. Ativação inicial, na ordem

1. **Concluído (PR #1):** `ci/github-actions-sonar` integrado em `develop` após as correções de Kestrel TLS no Linux e hashes SHA-256 na CI, com GitHub Actions aprovado na aba [Actions](https://github.com/Weiderson/DadosEngenharia/actions).
2. **Concluído (PR #2):** `fix/sonar-docker-security` integrado em `develop` (`782e5a0`), consolidando hardening dos Dockerfiles, acessibilidade WCAG 2-A e homologação Docker Linux de 300 s.
3. **Concluído (PRs #6 e #7 · Sonar via Actions):** `SONAR_TOKEN` cadastrado, *Automatic Analysis* desativada, cobertura de `Program.cs`/`ConfiguracaoHttps.cs` ampliada, exclusão de testes em `sonar.coverage.exclusions` configurada e Quality Gate aprovado na `main` com as três coberturas importadas.
4. **Concluído (PR #10 e auditoria 18.3):** workflow `validar-origem-main.yml` (`CI · Validar origem da branch`) integrado na `main` e confirmado ativo como segundo check obrigatório na ruleset `Protecao-main` (id `30709732`) ao lado de `CI · Portão de Qualidade`.
5. **Concluído (28/12/2026 · Proteções de branches):** regras [`Protecao-develop`](03-GitHub-Actions.md) (homologação · Merge e Squash · conversas opcionais) e [`Protecao-main`](03-GitHub-Actions.md) (produção · apenas Merge · resolução obrigatória de conversas) ativadas e verificadas com origem GitHub Actions e zero aprovações para desenvolvimento individual.
6. **Concluído (PRs #14 a #21 · 29/12/2026):** eliminados os alertas de cookies CSRF (token em memória via `csrfInterceptor`, sem cookie `XSRF-TOKEN`), as 13 ocorrências restantes do código completo (TLS validado pela CA interna do Caddy + teste isolado no cliente, sub-rede Docker dinâmica, tolerância decimal e `[LoggerMessage]`) e confirmada a execução pós-merge **GitHub Actions #48** em 7 min 35 s com **0 apontamentos abertos** no SonarQube Cloud.
7. **Concluído (PRs #22 e #25 · 29/12/2026):** `ci-status` separado em `CI · Portão de Qualidade` (exclusivo de `pull_request`) e `CI · Portão de Qualidade (Branch)` (`push`/`workflow_dispatch`), com exigência explícita de `RES_SONAR == "success"` quando `ALVO_MAIN == "true"`.
8. **Próximo passo (Environments e entrega):** em *Settings → Environments*, criar `homologacao` para `develop`/`main` e `producao` somente para `main` com aprovador antes do futuro deploy na EC2, seguido da publicação de imagens por digest no GHCR.

## 4. Como investigar uma falha

Em *Actions*, abra a execução do commit e expanda o primeiro passo em vermelho. O arquivo `.github/workflows/ci.yml` reúne sete jobs:

- **`escopo`** — confira a lista de arquivos. O caminho rápido documental cobre apenas `Docs/`, `README.md`, `SECURITY.md` e `LICENSE`. Alterações em `.gitleaksignore`, `.gitignore` ou scripts disparam sempre a CI completa aplicável à branch de destino.
- **`backend-dotnet`** — .NET 10, build Release (`dotnet msbuild ... -clp:NoSummary -nologo`), 58 testes xUnit e auditoria NuGet. Verifique `coverage.opencover.xml`.
- **`frontend-angular`** — Node 24, `npm ci --ignore-scripts`, `npm audit`, 38 testes Vitest e build de produção. Confira os caminhos em `lcov.info`.
- **`python-etl`** — Python 3.13, `pip-audit` e 7 suítes isoladas. Confira `TestResults/python/coverage.xml`, subprocessos e certificado HTTPS de teste no Linux.
- **`docker-homologacao`** — valide Compose, permissões (`UID 1654`), heartbeats, TLS e limpeza de recursos isolados. Para diagnóstico completo, use *Actions → homologacao-completa.yml → Run workflow* (opção `--no-cache`) e consulte o artefato `homologacao-docker-300s`.
- **`sonarqube-cloud`** — confira destino do PR, token, chaves e importação dos relatórios. Cobertura ausente não significa cobertura zero. Mudanças menores que 20 linhas novas podem dispensar cobertura e duplicação.
- **`ci-status`** — confere falhas, cancelamentos, etapas ignoradas e exigência do Sonar na `main`. Para falha transitória de infraestrutura, repita os jobs com erro; para erro de código, corrija na branch e envie novo commit.

Metas para código novo: cobertura mínima de **80%**, duplicação até **3%**, zero novos bugs ou vulnerabilidades e 100% dos pontos sensíveis revisados.

## 5. Checklist de ativação

- [x] CI executada em PR para `develop`
- [x] Correções integradas, 58 testes .NET e 38 testes Angular aprovados
- [x] `SONAR_TOKEN` cadastrado e *Automatic Analysis* desligada na transição
- [x] PR para `main` com três coberturas importadas e Quality Gate aprovado
- [x] Sessão de 300 segundos concluída em Linux no GitHub e em daemon limpo
- [x] Regras `Protecao-develop` e `Protecao-main` ativas e separação de checks `pull_request` × `push` integrada
- [ ] Ambientes de homologação e produção (*GitHub Environments*) configurados
