[← Central de manuais](README.md) · [Guia 03 · GitHub Actions](03-GitHub-Actions.md)

# SonarQube Cloud

Como identificar problemas no código, interpretar o resultado do Quality Gate e decidir se uma alteração pode entrar na `main`.

## 1. O Sonar faz análise sintática?

Sim. Ele reconhece a estrutura do código e aplica regras de análise estática. Dependendo da linguagem, também examina tipos, valores e caminhos possíveis de execução. Isso ajuda a encontrar problemas mesmo quando o código compila.

```csharp
int divisor = 0;
int resultado = 10 / divisor;
```

Em C#, esse trecho pode compilar e falhar ao executar a divisão. Uma regra de análise estática pode identificar o risco antecipadamente. A compilação e os testes continuam necessários.

**Exemplo real do painel:** o seletor de sensor funcionava com o mouse, mas faltava associá-lo ao rótulo (`WCAG 2-A`). No Angular, o atributo `for` do rótulo e o `id` do seletor receberam o mesmo valor único por instância (`seletor-sensor-<n>`), e um teste automatizado passou a verificar se `label.control` aponta para o campo correto.

## 2. Quando o Sonar entra no fluxo?

No plano gratuito do SonarQube Cloud, a análise via integração contínua (CI) acompanha a branch principal (`main`) e os Pull Requests (PRs) internos destinados a ela. A migração de *Automatic Analysis* para GitHub Actions foi concluída com `SONAR_TOKEN` configurado, importação dos três relatórios de cobertura (OpenCover do .NET, LCOV do Angular e XML do Python) e regras `Protecao-develop` e `Protecao-main` ativas no GitHub.

```mermaid
flowchart TD
    A["feature/* ou fix/* → PR para develop"] --> B["GitHub Actions: testes e homologação Docker<br/>(sem análise do Sonar nesta etapa)"]
    B -->|"Testes aprovados"| C["Integrar em develop e abrir PR para main"]
    C --> D["Sonar 1 · Antes do merge<br/>Analisar alterações e importar cobertura"]
    D --> E{"Quality Gate<br/>aprovado?"}
    E -->|"Não"| F["Corrigir na origem, atualizar PR e repetir análise"]
    F -.-> A
    E -->|"Sim"| G["Conferir demais testes e revisão antes do merge"]
    G --> H["Merge aprovado → push na main"]
    H --> I["Sonar 2 · Depois do merge<br/>Atualizar indicadores da versão integrada"]
    I --> J{"Resultado<br/>aprovado?"}
    J -->|"Não"| K["Investigar e corrigir por novo PR (merge já ocorreu)"]
    J -->|"Sim"| L["Versão candidata à próxima etapa de entrega"]
```

O Quality Gate reúne critérios de qualidade. Para impedir um merge, o GitHub exige o check `CI · Portão de Qualidade`, emitido exclusivamente em eventos `pull_request` (separado de `CI · Portão de Qualidade (Branch)` nos PRs #22 e #25) e configurado para falhar quando o SonarQube reprova ou é ignorado em alterações de código para a `main`. A segunda análise pós-merge não desfaz o merge. A publicação no GHCR e o deploy na AWS continuam planejados.

**Status atual (29/12/2026):** após a integração do [PR #20](https://github.com/Weiderson/DadosEngenharia/pull/20) (`fix/sonar-quality → develop`, commit `0a78cee`), do [PR #21](https://github.com/Weiderson/DadosEngenharia/pull/21) (`develop → main`, commit `e0233fe`), da execução pós-merge [GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) (`7 min 35 s`) e dos ajustes de governança de CI nos PRs #22 e #25 (`56eb392`), o [SonarQube Cloud](https://sonarcloud.io/dashboard?id=Weiderson_DadosEngenharia) registra Quality Gate aprovado com **0 apontamentos abertos ou confirmados**, **0 novos Security Hotspots**, **100% de cobertura no código novo** e **81,5% de cobertura geral**.

## 3. Como ler o painel

- **Security · Segurança:** abra as ocorrências e examine cada regra. As análises iniciais apontaram seis itens nos Dockerfiles (dependências e permissões), seguidos dos alertas de cookies CSRF e da validação TLS na homologação Docker — todos resolvidos e encerrados até o PR #21.
- **Reliability · Confiabilidade:** reúne defeitos potenciais, como a associação de rótulos no seletor de sensores (WCAG 2-A) e as oito comparações exatas de ponto flutuante (`python:S1244`) nos testes Python, agora tratadas com tolerância controlada em `tests/_comparacao.py`.
- **Maintainability · Manutenibilidade:** indica pontos que dificultam manutenção ou geram custo desnecessário, como o aviso `CA1873` em `ServicoAutenticacao.cs`, resolvido com `[LoggerMessage]` gerado em tempo de compilação. A duplicação geral permanece em **0,3%** (**0%** no código novo).
- **New Code × Overall Code e critérios do Quality Gate:** *New Code* (código novo) avalia apenas linhas criadas ou alteradas no PR ou desde a última linha de base; *Overall Code* (código completo) soma todo o repositório. O Quality Gate do perfil *Sonar way* bloqueia o merge com base no código novo (cobertura mínima de **80%**, duplicação máxima de **3%**, zero novos bugs ou vulnerabilidades e zero pontos sensíveis sem revisão). Um PR aprovado no código novo não zera automaticamente ocorrências antigas — por isso as 13 ocorrências restantes do código completo foram corrigidas na Etapa 16.3 e confirmadas no PR #21.
- **Coverage · Cobertura:** mostra quais linhas e condições os testes executaram. O projeto importa três relatórios independentes: `OpenCover` (.NET), `LCOV` (Angular) e `Cobertura XML` (Python, `88%` em `Scripts_ETL/`).
- **Not computed · Ainda sem resultado:** confira o método de análise e o último commit processado. A regra para pequenas alterações pode dispensar cobertura e duplicação com menos de 20 linhas novas; essa dispensa não equivale a uma aprovação geral.
- **Alerta de segurança (Security Hotspot) × Vulnerabilidade confirmada:** uma **vulnerabilidade** indica falha explorável confirmada que exige correção no código. Um **Security Hotspot** indica trecho sensível que depende de contexto e pede revisão humana. Os alertas `S2092` e `S3330` apareciam enquanto existia o cookie legível por JavaScript `XSRF-TOKEN`. Após sua remoção na Etapa 16.2, a aplicação emite apenas `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` (ambos `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção), e o token CSRF trafega em JSON apenas na memória do Angular via `csrfInterceptor`.

### Lições práticas da Etapa 16.3 (TLS, decimais e logging)

- **Validação de certificados TLS:** confere se o servidor é quem diz ser (cadeia assinada por autoridade certificadora confiável + nome do host no certificado). Desativar essa conferência (`CERT_NONE` / `check_hostname = False`) aceita qualquer certificado forjado. Na homologação local, o Caddy cria uma autoridade certificadora interna (`tls internal`) e grava o certificado público em `/data/caddy/pki/authorities/local/root.crt`; o teste copia somente esse arquivo público para uma pasta temporária e valida a cadeia e o nome `localhost` sem tocar na chave privada nem na confiança global do sistema.
- **Tolerância em números decimais:** em aritmética binária IEEE-754 (`Float64`), operações simples podem deixar resíduos na casa de `10`<sup>`-16`</sup> (por exemplo, `1,32 − 1,45`). Comparar igualdade exata (`==`) pode falhar sem erro real. Os testes passaram a usar `math.isclose` com `rel_tol=1e-9` e `abs_tol=1e-9`, absorvendo arredondamentos binários enquanto rejeitam desvios de `0,001`, `NaN` e infinitos.
- **Logging estruturado com `[LoggerMessage]` (.NET):** métodos como `logger.LogInformation(...)` podem alocar um array de argumentos mesmo quando o nível de log está desativado (aviso `CA1873`). Com `[LoggerMessage]` em `ServicoAutenticacao.cs`, o compilador gera a checagem de nível e evita alocações extras, mantendo as mensagens estruturadas e sem registrar senhas ou hashes.

### Resultados confirmados no SonarQube Cloud após o PR #21 (29/12/2026)

Evolução oficial entre a execução #43 e a consolidação na `main` após o PR #21 (commit `e0233fe`, execução pós-merge [GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) em **7 min 35 s**):

| Indicador no SonarQube Cloud | Antes (execução #43) | Depois do PR #21 (29/12/2026) |
| --- | --- | --- |
| Quality Gate | Aprovado | **Aprovado** |
| Apontamentos abertos ou confirmados | 13 | **0** |
| Novos apontamentos | 0 | **0** |
| Novos Security Hotspots | 0 | **0** |
| Cobertura do código novo | 96,2% | **100%** |
| Cobertura geral (Overall Code) | 81,6% | **81,5%** |
| Duplicação do código novo | 0% | **0%** |
| Duplicação geral (Overall Code) | 0,3% | **0,3%** |

**Por que a cobertura geral pode variar mesmo com 100% no código novo?** A cobertura geral combina linhas e condições executáveis de todo o repositório. Quando alterações incluem, movem ou removem linhas e desvios condicionais, o denominador total e o peso relativo de cada arquivo mudam — por isso a média global pode oscilar em décimos de ponto percentual (`81,6% → 81,5%`) mesmo com 100% de cobertura nas linhas novas. Sem cruzar o comparativo arquivo a arquivo nos relatórios detalhados, não se atribui essa variação a um único arquivo.

**Limite da análise estática:** zerar os apontamentos no SonarQube Cloud mostra conformidade com as regras configuradas, mas não garante ausência de vulnerabilidades ou defeitos. Testes automatizados, revisão de código, auditorias de dependências e validação em ambiente real continuam necessários.

**Principais melhorias consolidadas até o PR #21:**

- **Cookies e CSRF:** cookies `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` estritamente `HttpOnly`, `SameSite=Strict` e `Secure` em produção; remoção do cookie `XSRF-TOKEN` com token CSRF mantido apenas em memória no Angular via `csrfInterceptor`, validação de tokens ausentes/inválidos (`CSRF_INDISPONIVEL`) e controle de geração de sessão contra respostas atrasadas.
- **Expiração e logs:** expiração fixa com `TimeProvider` (`SlidingExpiration = false`) e logs de autenticação com `[LoggerMessage]` testados contra exposição de credenciais.
- **Docker e TLS:** validação TLS estrita com a CA interna do Caddy + teste isolado de hostname no cliente (`SSLCertVerificationError`, `verify_code=62`), seleção dinâmica de sub-redes `/24` e construção preventiva de `dadosengenharia-etl:local` (comprovada na Etapa 18.2 em daemon limpo `docker:29-dind`).
- **Precisão numérica nos testes Python:** comparações decimais com `math.isclose` (`1e-9`) centralizadas em `tests/_comparacao.py`.

## 4. Ativar e verificar a análise pelo GitHub Actions

1. Abra o [painel do projeto](https://sonarcloud.io/project/overview?id=Weiderson_DadosEngenharia). Confira a organização `weiderson`, o projeto `Weiderson_DadosEngenharia` e a branch principal `main`.
2. Em [My Account → Security](https://sonarcloud.io/account/security), gere um token com o menor acesso necessário. Salve o valor em [Settings → Secrets and variables → Actions](https://github.com/Weiderson/DadosEngenharia/settings/secrets/actions) como `SONAR_TOKEN`. Não exponha o valor em arquivos, capturas ou logs.
3. Confirme o workflow `.github/workflows/ci.yml` em `develop`. Antes da primeira análise via CI, desative **Automatic Analysis** em *Administration → Analysis Method* do projeto — os dois métodos simultâneos causam falha.
4. Abra o PR interno para `main`. Em [Actions](https://github.com/Weiderson/DadosEngenharia/actions), abra o job `sonarqube-cloud` e confirme a importação de OpenCover (.NET), LCOV (Angular) e XML Cobertura (Python).
5. Verifique o resultado do Sonar e dos checks obrigatórios **CI · Portão de Qualidade** (em `Protecao-develop` e `Protecao-main`, publicado somente em `pull_request`) e **CI · Validar origem da branch** (em `Protecao-main`). Em PRs internos de código para `main`, falhas ou omissão de `sonarqube-cloud` reprovam `ci-status` e bloqueiam o merge; PRs exclusivamente documentais seguem aprovando sem travar.
6. Após o merge, confira no painel se a análise da `main` corresponde ao novo commit. Se o job foi ignorado, examine o destino do PR, a origem por fork e o filtro de documentação. Nunca conceda tokens a código externo para forçar a execução.

**Se a cobertura não aparecer:** confira primeiro se os testes geraram `coverage.opencover.xml`, `lcov.info` e `TestResults/python/coverage.xml`. Verifique depois se os artefatos chegaram ao job do scanner e se os caminhos internos correspondem aos arquivos do repositório.

## Referências oficiais

- [SonarQube Cloud · Cobertura de testes](https://docs.sonarsource.com/sonarqube-cloud/analyzing-source-code/test-coverage/overview)
- [SonarQube Cloud · Análise via CI](https://docs.sonarsource.com/sonarqube-cloud/analyzing-source-code/ci-based-analysis/overview-of-integrated-cis)
- [SonarQube Cloud · Quality Gate](https://docs.sonarsource.com/sonarqube-cloud/managing-your-projects/project-analysis/changing-quality-gate)
