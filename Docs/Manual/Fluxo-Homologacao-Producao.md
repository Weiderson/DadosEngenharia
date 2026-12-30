[← Guia 03 · GitHub Actions](03-GitHub-Actions.md) · [Planejamento](../Etapas-Desenvolvimento.md) · [Central de manuais](README.md)

# Da alteração ao ambiente de produção

**CI, SonarQube via Actions, homologação Docker e proteções de branches ativos (29/12/2026) · GHCR e EC2 pendentes** — Os workflows `.github/workflows/ci.yml`, `.github/workflows/homologacao-completa.yml` e `.github/workflows/validar-origem-main.yml`, as regras `Protecao-develop` e `Protecao-main` (com `CI · Portão de Qualidade` e `CI · Validar origem da branch` ativos) e o Quality Gate do [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia) já protegem o repositório no GitHub. A configuração de *GitHub Environments*, a publicação no GHCR e a implantação na EC2 permanecem como próximas etapas.

## 1. Fluxo de entrega (CI + Homologação + SonarQube ativos · GHCR/EC2 planejados)

![Fluxo de entrega: desenvolvimento à produção](assets/diagramas/03-fluxo-entrega-ci.svg)

> **Nota sobre o plano gratuito do SonarQube Cloud:** no diagrama conceitual acima, o Quality Gate aparece antes de `develop` como fluxo-alvo. No plano gratuito atual, a análise do SonarQube executa nos PRs internos destinados à `main` e nos pushes na `main`.

<details>
<summary>Consultar detalhes de cada etapa</summary>

1. **Desenvolvimento local** — Windows · branch `feature/*`, `fix/*` ou `docs/*`.
2. **Pull Request para `develop`** — revisão e disparo automático da CI.
3. **GitHub Actions** — compila e testa `.NET`, `Angular` e `Python` em paralelo.
4. **Homologação temporária em Docker Linux** — valida login, permissões, coleta, ETL, gráfico, travas e retomada com limpeza garantida (`if: always()`).
5. **Testes aprovados?** — Se não: bloqueia o merge, corrige na branch de origem e repete os testes. Se sim: integra em `develop`.
6. **Pull Request interno de `develop` para `main`** — valida origem (`CI · Validar origem da branch`), repete testes/homologação e envia as três coberturas ao **SonarQube Cloud**.
7. **Quality Gate e CI aprovados?** — Se não: bloqueia a integração na `main`. Se sim: libera o merge para `main` (`CI · Portão de Qualidade`, exclusivo de `pull_request`).
8. **Push na `main`** — executa nova análise do SonarQube e sessão completa de 300 s em Docker Linux (`CI · Portão de Qualidade (Branch)`).
9. **Build e publicação no GHCR *(planejado)*** — publicar imagens imutáveis identificadas por digest (`@sha256:...`).
10. **Aprovação manual para produção *(planejado)*** — via *GitHub Environment* `producao`.
11. **Produção na AWS EC2 *(planejado)*** — usar as mesmas imagens por digest sem recompilar, validar saúde dos serviços e manter a versão anterior para reversão.

</details>

## 2. Ambientes, proteção de branches e checks

Configurar **GitHub Environments** separados (próxima etapa): `homologacao` (associado a `develop`/`main` para homologação temporária sem custo de segunda instância) e `producao` (restrito à `main` com aprovação manual obrigatória para o futuro deploy na EC2).

**Proteções ativas (confirmadas via GitHub API em 29/12/2026):** as regras `Protecao-develop` (id `30708042` · homologação · Merge e Squash · conversas opcionais) e `Protecao-main` (id `30709732` · produção · apenas Merge · resolução obrigatória de conversas) exigem Pull Request, branch atualizada e lista de exceções vazia (`bypass_actors: []`), com `0` aprovações para desenvolvimento individual ([ver tabela comparativa completa](03-GitHub-Actions.md)). Na `main`, ambos os checks **`CI · Portão de Qualidade`** e **`CI · Validar origem da branch`** (vinculados ao GitHub Actions, `integration_id: 15368`) estão ativos. Desde os PRs #22 e #25, `CI · Portão de Qualidade` é publicado exclusivamente em eventos `pull_request`, enquanto `push`/`workflow_dispatch` publica `CI · Portão de Qualidade (Branch)`, evitando liberação prematura de merge antes do SonarQube concluir.

No plano gratuito do SonarQube Cloud (`Weiderson_DadosEngenharia` / organização `weiderson`), após o [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) (`e0233fe`) e a [execução pós-merge #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) (`7 min 35 s`), o projeto registrou Quality Gate aprovado, **0 apontamentos abertos**, **0 novos Security Hotspots**, **100%** de cobertura no código novo e **81,5%** geral.

**Convenção de branches:** use `feature/*` para funcionalidades, `fix/*` para correções, `docs/*` para documentação, `ci/*` para automação, `develop` para integração/homologação e `main` para versões de produção. Toda correção é integrada e homologada em `develop` antes de ser promovida para `main`.

## 3. Metas para código novo e cobertura importada

Cobertura mínima de **80%**, duplicação máxima de **3%**, nenhum bug ou vulnerabilidade nova e **100%** dos pontos sensíveis de segurança revisados. O workflow importa relatórios reais de **C#** (`OpenCover`), **TypeScript** (`LCOV`) e **Python** (`Cobertura XML`) sem excluir código de produção.

Publicação de imagens no GHCR por digest e implantação na EC2 permanecem planejadas, condicionadas às pendências de prontidão AWS levantadas na Etapa 14 (separação de `.env` e `.env.docker`, parametrização do healthcheck do Caddy, rotação de logs, medição real de 24 h na instância e alertas no AWS Budgets).
