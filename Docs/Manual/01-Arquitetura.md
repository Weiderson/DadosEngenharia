[← Central de manuais](README.md) · [Guia 02 · Capacidade da EC2](02-Capacidade-EC2.md) · [Guia 04 · Docker e Deploy](04-Deploy.md)

> *Guia 01 / 07 · Arquitetura, heartbeats e segurança*

# Arquitetura da demonstração

Como o painel recebe os dados, protege o acesso e convive com outras aplicações em uma instância EC2.

## Da coleta ao gráfico

**01 · Do sensor ao painel**

![Do sensor ao painel](assets/diagramas/01-sensor-ao-painel.svg)

O coletor e o processador trabalham de forma independente. **A pasta `entrada` faz a ligação entre eles.** O coletor grava os arquivos ali e o processador verifica periodicamente se há arquivos novos.

Durante a simulação, `coletor_dados.py` escolhe três dos cinco sensores simulados a cada dois segundos. Ele gera um TXT com as leituras separadas por ponto e vírgula. Às vezes, repete duas linhas de propósito para testar a remoção de duplicidades.

### O que significa ETL?

**02 · ETL · Exemplo com a base vazia**

![ETL · Exemplo com a base vazia](assets/diagramas/01-etl-base-vazia.svg)

ETL vem de *Extract, Transform, Load*. No DadosEngenharia, o script `processar_dados_campo.py` usa Polars no tratamento dos registros e NumPy no cálculo do desvio.

1. **E · Extract (extrair):** o processador lê os TXT da pasta `entrada` assim que aparecem no próximo ciclo. O coletor grava primeiro um arquivo `.tmp` e só publica o TXT completo por renomeação atômica. Cada linha informa data e hora, equipamento, sensor, grandeza, unidade e valor.
2. **T · Transform (transformar):** o processador converte datas e valores, enriquece o lote pela chave equipamento e sensor, reúne as leituras novas e as já armazenadas e mantém as últimas 24 horas. Quando data e hora, equipamento e sensor coincidem, preserva a primeira ocorrência. Em seguida, ordena as leituras e numera os registros.
3. **L · Load (carregar):** o processador grava o resultado em um arquivo temporário e substitui `dados_campo.parquet`. Só depois move os TXT de `entrada` para `processados`.

**Exemplo prático.** Se o primeiro TXT tiver três leituras diferentes e duas linhas repetidas, o ETL lerá cinco linhas e gravará três registros no Parquet. O TXT original continuará com as cinco linhas na pasta `processados`.

A API .NET lê o Parquet via `RepositorioParquet` (leitura colunar com `ParquetReader`, snapshot em memória fechando o descritor imediatamente e cache compacto por versão do arquivo) e serve ao painel Angular o endpoint otimizado `GET /api/registrosparquet/painel?equipamento=...&sensor=...`, com compressão HTTP (Brotli/Gzip). A consulta devolve apenas o total na janela de 24 h, o resumo dos sensores, os 15 registros mais recentes e as últimas 30 leituras da série selecionada (preservando `GET /api/registrosparquet` para compatibilidade). O painel envia o `ETag` da versão + série no cabeçalho `If-None-Match`; sem alteração, a API responde `304 Not Modified` sem recomputar nem reenviar dados.

**Retenção.** O filtro de 24 horas é aplicado quando o ETL processa novos dados. Sem novas entradas, as leituras antigas podem continuar no Parquet. O filtro também não apaga os TXT arquivados.

### Por que monitorar os dois processos?

**03 · Heartbeat · Como a API decide o status**

![Heartbeat · Como a API decide o status](assets/diagramas/01-heartbeat-decisao-status.svg)

O *heartbeat* é um sinal de vida. O coletor atualiza `coletor.online` em intervalos de até dois segundos e mantém a geração de TXT a cada dois segundos durante a simulação. O ETL atualiza `processador.online` ao completar cada ciclo e espera um segundo antes do próximo.

O painel consulta o status e os registros a cada dois segundos. Se um sinal estiver ausente ou tiver mais de dez segundos, o início fica bloqueado. O coletor verifica o ETL mesmo sem navegador aberto. Com os dois serviços online, a API retoma apenas uma sessão pausada por falha.

**04 · Falha do ETL com o coletor ativo**

![Falha do ETL com o coletor ativo](assets/diagramas/01-falha-etl-coletor-ativo.svg)

Na transformação, o Polars cruza o equipamento e o sensor do TXT com `sensores.json`. O NumPy subtrai a base da medição. O Parquet conserva `Valor` e inclui `ValorReferencia` e `DesvioReferencia`. Veja o [cálculo e os casos sem referência](05-Simulacao-Sensores.md).

**05 · Onde começa o ETL?**

![Onde começa o ETL?](assets/diagramas/01-onde-comeca-etl.svg)

**06 · Dois heartbeats · Monitoramento dos serviços**

![Dois heartbeats · Monitoramento dos serviços](assets/diagramas/01-dois-heartbeats.svg)

| Heartbeat | O que monitora |
| --- | --- |
| `coletor.online` | Disponibilidade do processo de coleta |
| `processador.online` | Disponibilidade do processo ETL completo (E, T e L) |

O segundo heartbeat acompanha o ciclo completo do ETL, permitindo identificar se o processamento travou em alguma das três etapas.

Se o sinal deixar de ser atualizado, consulte os logs do processador para descobrir em qual etapa ocorreu a interrupção.

Os pontos verdes representam os dois processos online. O processador atualiza seu sinal ao concluir cada ciclo, inclusive quando verifica a pasta e não encontra arquivos novos. Assim, o painel pode distinguir um ETL em espera de um ETL que deixou de responder.

[Abrir o resumo isolado de coleta, ETL e heartbeats](Fluxos-ETL-Heartbeat.md)

### Mensagens e diagnóstico

**Painel · Falha de serviço**

“Coletor de dados offline.”, “Processador ETL offline.” ou “Coletor e processador ETL offline.”

Confira os dois scripts e a pasta compartilhada. Se um processo local encerrou, reinicie apenas o serviço afetado.

**Painel · Falha da API**

“Sem conexão com a API. Tentando verificar os serviços novamente.”

Os indicadores ficam em Verificando até a API voltar a responder.

**Painel · Primeira leitura**

“Aguardando primeira geração do arquivo dados_campo.parquet...”

Essa mensagem aparece quando a consulta dos registros retorna 404. Se persistir com a simulação ativa, verifique se os TXT chegam a `entrada` e se o ETL os move para `processados`.

**Painel · Falha na leitura**

“Erro ao comunicar com a API .NET.”

Confira a resposta de `GET /api/registrosparquet/painel` (e do endpoint legado `GET /api/registrosparquet`) nos logs da API.

**Painel · Após a limpeza**

“Base limpa. Clique em "Iniciar Simulação" para gerar novos dados.”

Na consulta seguinte, a mensagem de espera pode reaparecer porque o Parquet foi removido.

### Respostas da API

O endpoint `GET /api/simulacao/status` retorna `coletorOnline` e `processadorOnline`. O campo `servicoOnline` só é verdadeiro quando ambos estão online. O início com algum serviço indisponível retorna HTTP 400.

## Um diretório compartilhado

Em produção, a configuração da API aponta `Dados:PastaBase` para `/var/dados_engenharia`. Nos dois scripts Python, configure `DADOS_PASTA_BASE` com o mesmo caminho. Monte o mesmo volume persistente nos três serviços e teste as permissões de leitura e escrita. Caminhos iguais em containers isolados não compartilham arquivos.

## Dois endereços, um proxy

### HTTP local e HTTPS com Caddy

Na raiz do projeto, `.\iniciar-app.ps1` inicia o Angular em `http://127.0.0.1:63905` e a API em `http://127.0.0.1:5002`. O script isola as portas HTTPS herdadas pelos processos locais e restaura o ambiente ao sair. Para conferir, abra o [Scalar](http://127.0.0.1:5002/scalar/v1) (em `Development`) e o [login do painel](http://127.0.0.1:63905/#/entrar). As rotas `/api/simulacao/*` e `/api/registrosparquet/*` exigem autenticação em todos os ambientes (HTTP 401 sem sessão), respondendo em HTTP local sem o aviso `Failed to determine the https port for redirect.`

O aviso ocorria porque o redirecionamento era solicitado mesmo sem um destino HTTPS. Em desenvolvimento, `ConfiguracaoHttps.cs` resolve antecipadamente a porta HTTPS explícita (`HTTPS_PORT`, `ANCM_HTTPS_PORT`, `HTTPS_PORTS` e `--urls`/`ASPNETCORE_URLS`) e registra-a via `AddHttpsRedirection` em `Program.cs`, eliminando a condição de corrida no startup do Kestrel TLS no Linux e preservando o fallback para porta dinâmica `:0`. Os perfis de `launchSettings.json` são independentes do script: o perfil `http` usa a porta 5001 e o perfil `https` também atende em 7069, redirecionando HTTP para HTTPS com 307. Para testar os três cenários com portas temporárias e certificado de desenvolvimento válido, execute na raiz:

```bash
dotnet build DadosEngenharia.Server -p:ApiOnly=true
python tests/teste_https.py
```

**Implantação planejada.** O Caddy deve atender nas portas públicas 80 e 443, redirecionar HTTP para HTTPS e encaminhar a requisição à API em uma rede privada. Mantenha a porta do Kestrel fora do acesso público. A API processa `X-Forwarded-Proto` e `X-Forwarded-For` antes das rotas somente a partir de loopback ou de proxies/redes explicitamente listados em `ProxyReverso:ProxiesConfiaveis` e `ProxyReverso:RedesConfiaveis` (limitados por `LimiteEncaminhamentos`), evitando confiança indiscriminada em cabeçalhos encaminhados. Restrinja `AllowedHosts` ao domínio real de produção.

Em teste local isolado no Docker, o Caddy redirecionou o status com 308 e a conexão HTTPS com certificado local validado retornou 200. Ainda é necessário conferir o domínio, o certificado público e a rede da EC2.

### Painel e Sobre

Abra o [Painel](http://127.0.0.1:63905/#/) para operar a simulação ou a página [Sobre](http://127.0.0.1:63905/#/sobre) para entender a arquitetura. Use a navegação no topo para alternar. O Angular carrega cada página sob demanda. Ao sair do painel, suas consultas periódicas param. A API continua monitorando a simulação. Ao voltar, o painel consulta o estado e os dados atuais.

Em Sobre, o primeiro fluxograma acompanha as medições de `sensores.json` ao Chart.js. O segundo mostra como os dois heartbeats controlam a pausa e a retomada. A página descreve as travas, separa o ambiente local dos planos para a AWS e apresenta Weiderson Mendes Queiroz com os links profissionais e a foto local `weiderson-perfil.webp`.

**Execução local.** Após atualizar as dependências, execute `npm ci --ignore-scripts --no-audit --no-fund` na pasta `DadosEngenharia.client` com o Angular encerrado. Inicie o projeto pelo roteiro abaixo. Se o servidor Angular já estava aberto, reinicie-o para carregar o novo proxy. Verifique os links Status da API e Scalar. O proxy encaminha `/api/**`, `/scalar/**` e `/openapi/**` para o backend.

**Implantação futura na EC2.** Sirva o conteúdo gerado em `browser` na raiz do site e encaminhe `/api/` à API preservando o caminho. O fragmento `#/sobre` fica no navegador, portanto a recarga solicita a raiz ao servidor. O link de status usa a mesma origem. O build de produção omite o Scalar, que a API disponibiliza somente em desenvolvimento. A página não depende de outros serviços nem de caminhos locais do Windows.

[Abrir o roteiro das três sessões do PowerShell](#inicialização-e-testes-de-recuperação-dos-serviços)

Plano para testes em servidor compartilhado: apontar um subdomínio dedicado (ex.: DuckDNS ou domínio próprio) para a instância EC2 e usar o Caddy existente para encaminhar cada domínio ao serviço correto. Conectar o serviço web à rede compartilhada com o proxy e manter o ETL isolado. Neste desenho, apenas o Caddy ocupa as portas 80 e 443.

## Segurança, autenticação e controle de acesso

Desde a Etapa 5 (**A-03**), todas as rotas de dados e simulação da API exigem sessão autenticada por cookie em **todos os ambientes** (inclusive `Development`, sem mecanismo de bypass). A página [Sobre](http://127.0.0.1:63905/#/sobre) e a tela [Entrar](http://127.0.0.1:63905/#/entrar) permanecem públicas. Não há cadastro público nem banco de usuários nesta etapa.

| Funcionalidade / Rota | Não autenticado | Visitante | Operador |
| --- | --- | --- | --- |
| Página `/#/sobre` e `/#/entrar` | Público | Público | Público |
| `GET /api/simulacao/status` · `/api/registrosparquet/painel` · `/api/registrosparquet` | HTTP 401 | Permitido (200/304) | Permitido (200/304) |
| `POST /api/simulacao/iniciar` · `/parar` · `/limpar` | HTTP 401 | Bloqueado (HTTP 403) | Permitido (com CSRF) |

- **Sessão por cookie seguro e expiração determinística:** cookie `DadosEngenharia.Sessao` com `HttpOnly`, `SameSite=Strict`, expiração fixa configurável (`ExpiracaoSessaoMinutos`, padrão 30 min, `SlidingExpiration = false`, calculada via `TimeProvider` em `AuthController.cs` e validada por testes determinísticos sem esperas reais) e `Secure` obrigatório em `Production` (`SameAsRequest` em `Development` para loopback HTTP local).
- **Proteção CSRF/XSRF vinculada à sessão (token em memória):**
  - **Backend:** usa `IAntiforgery` nativo do ASP.NET Core (cookie `DadosEngenharia.Antiforgery` `HttpOnly` protegido por Data Protection + `RequestToken` entregue em JSON por `GET /api/auth/csrf`, `/api/auth/sessao`, `/api/auth/login` e `/api/auth/logout`) combinado ao `ProvedorDadosSessaoCsrf` (`IAntiforgeryAdditionalDataProvider`), que vincula criptograficamente o token ao usuário, perfil e identificador único de sessão (`sid`). Nenhum cookie legível por JavaScript (como `XSRF-TOKEN`) é emitido: `DadosEngenharia.Sessao` e `DadosEngenharia.Antiforgery` mantêm `HttpOnly = true`, `SameSite = Strict` e `SecurePolicy = Always` em produção. O filtro `[ValidarCsrf]` roda como `IAsyncActionFilter` após `[Authorize]`, preservando `401`/`403`.
  - **Frontend Angular:** `AutenticacaoService` guarda o `RequestToken` apenas em memória (nunca em `localStorage`, `sessionStorage` ou `document.cookie`), valida o payload em tempo de execução, descarta tokens antigos se uma nova sessão vier sem token válido e controla a geração da sessão contra respostas atrasadas. `csrfInterceptor` envia `X-XSRF-TOKEN` somente em requisições mutantes de mesma origem para `/api/*` e retorna erro controlado (`CSRF_INDISPONIVEL`) se não houver token válido. No login e no logout, o token é rotacionado imediatamente; após o logout, `DadosEngenharia.Sessao` é descartado e o token anterior é rejeitado (`400`).
- **Hash de senha OWASP, logs estruturados e força bruta:** senhas armazenadas exclusivamente como hash `PBKDF2-HMAC-SHA512` com no mínimo **220.000 iterações** (salt aleatório de 16 bytes, comparação em tempo constante com equalização para usuário inexistente, duplicado ou com hash inválido). Em `ServicoAutenticacao.cs`, os registros de auditoria usam `[LoggerMessage]` gerado em tempo de compilação (evitando alocações quando o nível de log está desativado) e testes unitários comprovam que senhas e hashes nunca aparecem nos logs. O `LimitadorTentativasLogin` controla tentativas por IP+usuário e por IP retornando HTTP `429 Too Many Requests` com `Retry-After`, possui expiração automática de janela e teto configurável em memória (`MaxEntradasLimitadorLogin`, padrão 4.096) que preserva bloqueios ativos por IP sob flood.
- **Proteção contra cache compartilhado:** middleware em `Program.cs` garante `Vary: Cookie` (preservando `Accept-Encoding`) e `Cache-Control: private, no-store, no-cache, must-revalidate` + `Pragma: no-cache` em todas as respostas de `/api/*` (incluindo `AuthController`, `SimulacaoController` e erros `401`/`403`/`404`/`429`); em `RegistrosParquetController` aplica `Cache-Control: private, no-cache, must-revalidate` com `Vary: Cookie`, preservando `ETag`/`304` apenas no navegador privado.
- **`AllowedHosts` e proxy reverso (Caddy):** quando ausente, `AllowedHosts` falha fechado para `localhost;127.0.0.1;[::1]`. Em produção, informe o domínio em `AllowedHosts` e os IPs/CIDRs do Caddy em `ProxyReverso:ProxiesConfiaveis` / `ProxyReverso:RedesConfiaveis` (com `LimiteEncaminhamentos` padrão 1). Scalar e OpenAPI permanecem ativos somente em `Development`.

### Como configurar credenciais no Windows (desenvolvimento local)

Nunca grave senhas ou hashes reais em `appsettings.json` nem no Git. Gere cada hash com a própria CLI da API — o comando `--gerar-hash` lê a senha de forma interativa (sem exibir caracteres no terminal) ou via entrada padrão (`stdin`), evitando expor a senha no histórico do shell — e salve os usuários no `dotnet user-secrets` (fora do repositório):

```powershell
cd DadosEngenharia.Server
# Executar uma vez para cada usuário (a senha é solicitada de forma oculta no terminal)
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

Essas credenciais ficam armazenadas fora do repositório e são carregadas apenas em `ASPNETCORE_ENVIRONMENT=Development`, sendo ignoradas em `Production`, nos containers Docker e na AWS.

### Como configurar credenciais e proxy no Docker Linux e na futura EC2 (produção)

No Docker Compose local (`.env.docker`, copiado de `.env.docker.example`) ou na futura instância EC2, forneça as configurações por variáveis de ambiente ou arquivo `.env` com permissão `chmod 600` fora do repositório (usando `__` como separador de seção do ASP.NET Core):

```text
ASPNETCORE_ENVIRONMENT=Production
AllowedHosts=dados.seu-dominio.duckdns.org
ProxyReverso__LimiteEncaminhamentos=1
ProxyReverso__RedesConfiaveis__0=172.18.0.0/16
Autenticacao__ExpiracaoSessaoMinutos=30
Autenticacao__MaxTentativasLogin=5
Autenticacao__JanelaBloqueioMinutos=5
Autenticacao__MaxEntradasLimitadorLogin=4096
Autenticacao__Usuarios__0__Usuario=visitante
Autenticacao__Usuarios__0__NomeExibicao=Visitante Demo
Autenticacao__Usuarios__0__Perfil=Visitante
Autenticacao__Usuarios__0__SenhaHash=pbkdf2-sha512$220000$...
Autenticacao__Usuarios__1__Usuario=operador
Autenticacao__Usuarios__1__NomeExibicao=Operador Demo
Autenticacao__Usuarios__1__Perfil=Operador
Autenticacao__Usuarios__1__SenhaHash=pbkdf2-sha512$220000$...
```

## Inicialização e testes de recuperação dos serviços

Abra três sessões do PowerShell. Execute as duas primeiras na ordem indicada e mantenha-as abertas. Use a terceira para simular falhas sem encerrar o gerenciador Python. Se definir `DADOS_PASTA_BASE`, use o mesmo caminho absoluto nas sessões 1 e 2.

### Sessão 1 — API e Angular

```powershell
# A partir da raiz do repositório (inicia API .NET e painel Angular em loopback local)
.\iniciar-app.ps1
```

Aguarde a compilação do Angular. Com os parâmetros padrão de `iniciar-app.ps1`, o painel e a API usam HTTP em loopback local e o proxy do Angular encaminha as chamadas de `/api` para a API. Em seguida, inicie o coletor e o ETL na Sessão 2 (a simulação permanece parada até clicar em **Iniciar Simulação**).

| Serviço | Endereço local | O que conferir |
| --- | --- | --- |
| Angular | [http://127.0.0.1:63905/](http://127.0.0.1:63905/) | Painel, indicadores e cronômetro. |
| API .NET | [http://127.0.0.1:5002/](http://127.0.0.1:5002/) | A raiz redireciona para o Scalar. Use `GET /healthz` para verificação pública de saúde e `GET /api/simulacao/status` (com sessão autenticada) para conferir os dois serviços. |
| Scalar | [http://127.0.0.1:5002/scalar/v1](http://127.0.0.1:5002/scalar/v1) | Documentação interativa da API, disponível no ambiente `Development` usado pelo script. |

### Sessão 2 — Coletor e ETL

```powershell
cd Scripts_ETL
.\iniciar.ps1
```

O script prepara o ambiente virtual e inicia o gerenciador dos dois processos. Aguarde os indicadores **Coletor de dados** e **Processador ETL** ficarem online. No painel, clique em **Iniciar Simulação** e espere aparecerem as primeiras leituras.

### Sessão 3 — Controle dos serviços

Execute **uma linha por vez**. Aguarde a confirmação no terminal e confira o painel antes de passar ao próximo comando.

```powershell
cd Scripts_ETL
.\controlar.ps1 coletor parar
.\controlar.ps1 coletor iniciar
.\controlar.ps1 etl parar
.\controlar.ps1 etl iniciar
```

**Pausar por falha ou cancelar a simulação?**

O comando `parar` da sessão 3 desliga apenas o serviço escolhido. Durante uma simulação, isso provoca uma pausa recuperável. O botão **Parar Simulação** do painel cancela a retomada, inclusive durante a pausa.

### Roteiro de verificação

1. **Pausa por falha do coletor.** Execute `coletor parar` com o script acima. Confira que o ETL permanece online e o painel mostra **Pausada por falha**. Anote o tempo restante e aguarde duas atualizações do painel. O valor deve permanecer igual.
2. **Retomada automática.** Execute `coletor iniciar`. Com os dois indicadores online, confira que o painel volta a **Em execução** e a contagem continua do tempo restante, sem voltar a 05:00. Repita com `etl parar` e `etl iniciar`. Confira as novas leituras no gráfico.
3. **Retorno parcial.** Durante a execução, pare os dois serviços. Inicie apenas o coletor. A sessão deve continuar pausada. Inicie o ETL e confira a retomada sem clicar em Iniciar Simulação.
4. **Parada manual.** Pare o ETL novamente. Quando o painel indicar a pausa, clique em **Parar Simulação**. Reinicie o ETL pela sessão 3. A simulação deve permanecer **parada** com os dois serviços online. Somente um novo clique em **Iniciar Simulação** deve iniciar outra sessão.

Para encerrar o teste, deixe a simulação parada e use Ctrl+C na sessão 2 e depois na sessão 1. Consulte também os comandos de diagnóstico e as regras de retomada sem navegador.

## Como testar os dois heartbeats pelo PowerShell

O script `controlar.ps1` permite parar e reiniciar cada serviço Python separadamente. Deixe o Angular e a API rodando durante o teste. Abra os terminais na raiz do repositório.

### 1. Inicie o gerenciador

Se o terminal Python ainda estiver executando a versão anterior, pressione Ctrl+C nele uma vez. Com NumPy e Polars instalados no Python local, execute o comando abaixo e mantenha esse terminal aberto.

```text
.\Scripts_ETL\iniciar.ps1 -UsarPythonLocal
```

Para usar o ambiente virtual, execute `.\Scripts_ETL\iniciar.ps1` sem o parâmetro. Aguarde os dois indicadores ficarem online no [painel local](http://127.0.0.1:63905).

### 2. Controle os serviços em outro terminal

Execute uma linha por vez, na ordem da tabela. Aguarde a confirmação do comando e confira os indicadores antes de avançar.

| Comando no segundo PowerShell | Coletor | ETL |
| --- | --- | --- |
| `.\Scripts_ETL\controlar.ps1 coletor parar` | Offline | Online |
| `.\Scripts_ETL\controlar.ps1 coletor iniciar` | Online | Online |
| `.\Scripts_ETL\controlar.ps1 etl parar` | Online | Offline |
| `.\Scripts_ETL\controlar.ps1 etl iniciar` | Online | Online |

### 3. Teste uma interrupção durante a coleta

1. Com ambos online, clique em **Iniciar Simulação** e aguarde as primeiras leituras.
2. Execute o comando `etl parar` da tabela. O ETL termina o ciclo em andamento. O painel deve indicar o coletor online, o ETL offline e a simulação pausada por falha, com o contador congelado.
3. Execute o comando `etl iniciar`. Com ambos online, o alerta desaparece e a sessão continua do tempo restante. O botão de início permanece desabilitado durante a execução.
4. Repita com o coletor. Para conferir o resultado diretamente na API (após autenticar no painel ou com cookie de sessão), consulte `GET /api/simulacao/status` e compare `coletorOnline`, `processadorOnline` e `ativa`.

**Por que o alerta pode aparecer antes de 10 segundos?**

A parada controlada remove o sinal ao encerrar o processo. O painel consulta a API a cada 2 segundos. Se um processo travar e deixar o arquivo no disco, a API considera o sinal vencido após 10 segundos sem atualização.

Se aparecer “Gerenciador ausente”, volte ao passo 1. Se não houver confirmação em 15 segundos, consulte as mensagens do terminal Python. Para encerrar os dois serviços e o gerenciador, pressione Ctrl+C nesse terminal.

### 4. Retomada automática e cancelamento

Com a API em execução, o serviço `MonitorSimulacao` verifica os sinais a cada 250 ms, mesmo com o navegador fechado. O painel consulta `GET /api/simulacao/status` a cada dois segundos e acompanha o campo `estado`. O cronômetro local só avança em execução.

| Estado da API | Comportamento |
| --- | --- |
| `emExecucao` | O início exige os dois serviços online. Cada nova sessão dispõe de 300 segundos. Repetir o início durante a execução não zera o relógio. |
| `pausadaPorFalha` | Ao detectar ausência ou idade superior a 10 s em qualquer sinal, a API preserva o tempo restante. O tempo até detectar a falha conta como execução. Um único sinal recuperado não basta. |
| `parada` | Estado inicial, após parada manual ou limpeza aceita. Mesmo com os serviços offline, Parar Simulação cancela a retomada. |
| `concluida` | O tempo acabou. A recuperação dos serviços não cria outra sessão. Use Iniciar Simulação para começar novamente. |

Somente a API altera a sessão sob `.simulacao.lock`, sempre por meio de `TravaDados.Executar(...)` com liberação garantida em bloco `try/finally` (tanto do semáforo interno quanto da trava de arquivo do sistema operacional). A data de `simulacao.ativa` representa o início ajustado pelos períodos de pausa. O arquivo `simulacao.restante` conserva a duração restante em ticks (100 ns por tick) durante a pausa ou zero após a conclusão. Não há histórico de eventos. O ETL mantém a trava independente de processamento.

Durante a pausa, Limpar Dados cancela a retomada se a limpeza for aceita. Com o ETL ocupado, HTTP 409 preserva o tempo restante, os arquivos e os registros do painel. Para impedir que a coleta volte, clique em Parar Simulação antes de tentar limpar novamente. Durante a execução, a limpeza retorna HTTP 400.

1. Inicie uma sessão, feche o navegador e pare os dois serviços Python, mantendo a API ligada. Confira que o arquivo `simulacao.restante` aparece.
2. Reinicie apenas um serviço e aguarde. O tempo restante permanece fixo. Reinicie o segundo e confira o retorno de `simulacao.ativa` antes de abrir o painel.
3. Repita com parada manual durante a pausa e depois com limpeza aceita. Em ambos os casos o retorno dos serviços deve manter a sessão parada.

O teste `tests/teste_travamento.py` passou no Windows e no Docker Linux. Na falha dupla o tempo restante observado foi de 290 s nos dois ambientes. O teste também verifica retomada após HTTP 409, cancelamento e conclusão por ajuste do relógio da flag. Os testes do Angular usam respostas HTTP simuladas.

### 5. ETL travado com o processo vivo

O teste `tests/teste_travamento.py` insere uma pausa de 20 segundos em uma cópia temporária do ETL, após adquirir a trava e antes de processar o lote. A API e o coletor continuam em execução. O teste consulta o status aos 2, 7, 12 e 16 segundos e usa um prazo de 3 segundos por requisição.

Com a trava única, as quatro consultas excederam o prazo nos dois ambientes. Aos 16 segundos, o sinal do coletor tinha mais de 17 segundos. No Windows, o coletor encerrou com erro de bloqueio. No Linux, voltou a funcionar após a liberação.

**Como as travas funcionam.** A API e o coletor usam `.simulacao.lock` para proteger o estado, os sinais de vida e a publicação do TXT. O ETL usa `.processamento.lock` durante o ciclo de leitura, transformação, publicação atômica do Parquet e arquivamento. Ele libera essa trava antes de atualizar seu heartbeat sob a trava de estado. Um ciclo travado deixa de renovar apenas o sinal do ETL.

| Medição histórica antes da retomada automática | Windows | Linux no Docker Desktop |
| --- | --- | --- |
| Maior tempo observado nas quatro consultas de status | 5 ms | 12 ms |
| Maior idade observada do heartbeat do coletor | 1,67 s | 1,20 s |
| Idade do sinal do ETL aos 16 s | 17,02 s | 17,08 s |
| Status aos 12 e 16 s | Coletor online, ETL offline, simulação parada | Coletor online, ETL offline, simulação parada |
| Primeira consulta 3 s após a liberação | Ambos online com os mesmos processos, simulação parada | Ambos online com os mesmos processos, simulação parada |
| Novo início após a limpeza | 3 registros | 3 registros |

A tolerância é de 10 segundos. Aos 16 segundos, a parada respondeu HTTP 200 e a tentativa de início retornou 400 por indisponibilidade do ETL. A leitura retornou 404 porque ainda não havia Parquet publicado. A limpeza tentou obter a trava de processamento sem esperar e retornou **409 (ETL ocupado)**, sem apagar dados. Aguarde o fim do ciclo e solicite a limpeza novamente com a simulação parada. Esses tempos são da versão anterior à retomada. No teste atual a pausa de 20 segundos termina sem comando de parada, e a API retoma automaticamente quando o ETL volta.

Para repetir no Windows, use um ambiente com as dependências de `Scripts_ETL/requirements.txt` e execute na raiz do projeto.

```bash
dotnet test DadosEngenharia.Server.Tests/DadosEngenharia.Server.Tests.csproj -c Release
dotnet build DadosEngenharia.Server -c Release -p:ApiOnly=true
python tests/teste_seguranca.py
python tests/teste_travamento.py
python tests/teste_concorrencia_parquet.py
python tests/teste_painel_otimizado.py --benchmark
```

No Docker Linux, use uma API de teste na porta 8080 com `Dados__PastaBase=/dados`. Compartilhe o volume temporário vazio e a rede da API com o container Python, mantendo as pastas `Scripts_ETL` e `tests` lado a lado. Execute `python tests/teste_travamento.py --docker` somente nesse ambiente isolado. As medições são de uma execução por ambiente.

[↑ Voltar ao monitoramento dos dois heartbeats](#por-que-monitorar-os-dois-processos) · [Consultar as decisões sobre SQLite, Docker e isolamento dos projetos →](06-Decisoes-Arquiteturais.md)
