[← Central de manuais](README.md) · [Guia 01 · Arquitetura](01-Arquitetura.md) · [Guia 07 · Serviços AWS](07-Servicos-AWS.md)

> *Guia 06 / 07 · Atualizado em 29 dez 2026*

# Decisões arquiteturais

Por que separar telemetria e eventos, como distribuir os containers e volumes e quando rever a escolha do SQLite.

> **Estado das decisões:**
> **Implementado e validado no GitHub (29/12/2026 · PR #21 / CI #48):** telemetria em Parquet (Polars + NumPy), dois heartbeats (`coletor.online` e `processador.online`), retomada automática, execução estruturada de travas (`TravaDados.Executar`), cookies exclusivamente `HttpOnly` de sessão (`SlidingExpiration = false` com `TimeProvider`) e antiforgery combinados a token CSRF em memória via JSON e `csrfInterceptor` no Angular (sem cookie legível por JavaScript), logs de autenticação com `[LoggerMessage]` sem exposição de credenciais, Docker Compose Linux com volumes `dados_telemetria` e `dados_chaves` e validação TLS pela CA do Caddy ([Guia 04](04-Deploy.md)), GitHub Actions e SonarQube Cloud aprovado com **0 apontamentos abertos**. **Planejado / pendências para AWS (Etapa 14):** separação entre `.env` (interpolação Compose) e `.env.docker` (hashes), parametrização do healthcheck do Caddy para domínio real, rotação de logs/limites de recursos, expurgo de `processados/`, medição real de 24 h na EC2, histórico persistente de eventos (SQLite/DynamoDB), deploy na EC2 e relatórios com S3 + Lambda.

## Por que usar Parquet e SQLite?

O DadosEngenharia é uma demonstração de telemetria industrial. A meta é executá-lo com baixo consumo de recursos, inclusive em uma instância EC2 de ~2 GiB de RAM compartilhada com outras aplicações web. A capacidade da instância sob carga simultânea deve sempre ser medida antes da publicação.

**Telemetria · já implementada.** O coletor grava as leituras em TXT. O ETL usa Polars e NumPy para enriquecer, eliminar duplicidades e gravar `dados_campo.parquet`. Na API .NET, `RepositorioParquet` indexa o arquivo uma única vez por versão via `ParquetReader` e serve ao painel o resumo otimizado em `GET /api/registrosparquet/painel` com compressão Brotli/Gzip e ETag 304 (preservando `GET /api/registrosparquet` para compatibilidade).

**Eventos · decisão para a próxima implementação.** A API .NET usará o SQLite como biblioteca dentro do próprio processo. O arquivo `eventos.db` guardará mudanças de estado. Consultas SQL permitirão filtrar por horário, origem e severidade, além de contar falhas e recuperações. A aplicação terá uma única instância da API e poucas gravações de eventos.

Por exemplo, uma temperatura de 1.465 °C pertence ao Parquet. A perda do sinal do coletor durante a medição pertence ao histórico de eventos.

## Como os containers usam os volumes

O Docker Compose atual executa três containers da aplicação (`web`, `coletor` e `etl`) mais um container `caddy` local para HTTPS em desenvolvimento e homologação. Em uma futura EC2 que já possua Caddy, o proxy ficará fora dessa contagem e encaminhará o domínio ao serviço `web`.

**Acesso atual e planejado aos volumes do DadosEngenharia**

| Container | `dados_telemetria` (ativo) | `dados_chaves` (ativo) | `dados_eventos` (planejado) |
| --- | --- | --- | --- |
| 1 · API .NET e Angular compilado (`web`) | Lê o Parquet e os sinais de vida, controla a simulação e limpa leituras. | Chaves de Data Protection (`chmod 700`, exclusivo da API). | Usará SQLite para criar, consultar e atualizar o histórico. |
| 2 · Coletor Python (`coletor`) | Gera TXT e atualiza `coletor.online`. | Sem montagem | Sem montagem |
| 3 · Processador ETL (`etl`) | Processa TXT, grava Parquet e atualiza `processador.online`. | Sem montagem | Sem montagem |

O SQLite dispensa um quarto container e uma porta própria. A API servirá os arquivos estáticos do Angular, que executa no navegador. O painel consultará os eventos pela API.

O volume `dados_eventos` deverá conter o diretório do banco, incluindo os arquivos auxiliares do SQLite. Ao atualizar a API, recrie o container mantendo esse volume. A persistência entre atualizações não substitui um backup testado.

## Por que manter o banco isolado de outras aplicações?

Aplicações podem compartilhar a mesma EC2 e o mesmo proxy reverso Caddy, mas cada projeto deve manter sua rede interna e seu próprio armazenamento. Apenas o serviço web do DadosEngenharia se comunica com o proxy, dispensando credenciais ou dependências de bancos externos de outros sistemas.

- **Reaproveitar um SGBD de outro projeto (ex.: MongoDB ou MySQL).** Seria possível com base e usuário exclusivos, mas criaria acoplamento de rede, disponibilidade e manutenção entre aplicações independentes.
- **JSON Lines.** Um arquivo `eventos.jsonl` seria simples para acrescentar eventos. A aplicação precisaria implementar a leitura filtrada e a remoção periódica dos registros antigos.
- **SQLite.** Oferece consultas SQL e permite rodar a demonstração localmente sem preparar outro servidor de banco. Essa vantagem atende ao cenário atual de uma API com poucos eventos.

O isolamento tem limites. Os projetos ainda disputarão CPU, RAM e disco. Uma falha da EC2 pode interromper ambos. Parar o Compose que hospeda o Caddy também pode afetar o acesso público aos dois painéis.

## Histórico, retenção e recuperação

A API em C# deverá criar a tabela e registrar cada mudança uma vez, mesmo que o painel esteja fechado. A verificação periódica de um serviço que continua offline não deverá gerar novas falhas a cada consulta.

O painel exibirá os eventos mais recentes primeiro, com horário, severidade, origem e descrição. O usuário poderá filtrar a lista e consultar os totais de falhas e recuperações.

1. Registrar início, parada manual, conclusão e limpeza das leituras.
2. Registrar perda e recuperação do heartbeat de cada serviço. Se a simulação estiver ativa, preservar o tempo restante ao pausar.
3. Retomar automaticamente apenas uma simulação pausada por falha e somente após os dois serviços voltarem. Uma parada manual durante a pausa cancela a retomada. Uma simulação concluída permanece parada.

**Hoje**, a pausa com preservação do tempo restante (`simulacao.restante`) e a retomada automática sem navegador já estão implementadas em `MonitorSimulacao.cs`. O histórico persistente de eventos (SQLite/DynamoDB) permanece como funcionalidade planejada.

**Retenção de 24 horas.** A API deverá remover periodicamente os eventos vencidos. Limpar as leituras pelo painel preservará o histórico, inclusive o evento de limpeza. No Parquet, a janela de 24 horas já é aplicada pelo ETL quando chegam novos dados.

## Como validar e quando rever a decisão

- Recriar o container da API e confirmar que os eventos continuam disponíveis após a atualização e a recarga da página.
- Interromper o ETL, verificar se há apenas um evento de falha e confirmar que a recuperação respeita uma parada manual.
- Limpar a telemetria e conferir se o histórico permanece. Testar a exclusão de eventos com mais de 24 horas.
- Conferir as montagens dos containers Python e medir memória, disco e tempo de resposta dos dois projetos na [EC2 compartilhada](02-Capacidade-EC2.md).

Reavaliar o SQLite caso a API passe a ter várias instâncias gravando simultaneamente, surjam esperas frequentes por escrita, outros sistemas precisem consultar o banco diretamente ou seja necessária alta disponibilidade distribuída. Nessa situação, comparar um servidor PostgreSQL dedicado com outras opções, considerando a carga medida e o custo.

## Como apresentar a arquitetura

> Hoje armazenamos as medições dos sensores em Parquet. Para o histórico futuro de falhas e recuperações, escolhemos o SQLite embarcado na API .NET (ou DynamoDB via `IRepositorioEventos` na AWS). O volume de eventos previsto é pequeno e mantém a demonstração independente de bancos externos, com opção de migração caso a concorrência de gravação aumente.

## AWS Lambda e Amazon S3 para relatórios de simulação

> **Proposta para avaliação futura:** a ideia é manter a telemetria contínua na EC2 e gerar o relatório após cada simulação. A integração com Lambda e S3 ainda não foi implementada; o desenho pode ser revisto quando o volume de dados e o custo de operação forem medidos.

### Quem executa o código e quem guarda os arquivos?

**Serverless** significa que a AWS administra os servidores do serviço. A equipe continua responsável pelo código, pelas permissões de acesso e pelos custos de uso.

| Serviço | Função | Exemplo no DadosEngenharia |
| --- | --- | --- |
| Amazon EC2 | Servidor virtual que a equipe administra. | Executar o coletor, o ETL e a aplicação em containers. |
| Amazon EBS | Armazenamento em blocos, como um disco conectado à EC2. | Guardar os arquivos locais dos volumes Docker se estiverem nesse disco. |
| Amazon S3 | O Simple Storage Service armazena objetos em recipientes chamados *buckets*. Cada objeto tem uma chave que o identifica. | Guardar o Parquet de cada simulação e o relatório JSON correspondente. |
| AWS Lambda | Computação serverless. Um evento pode disparar uma função sob demanda. | Executar uma função Python para calcular os indicadores do relatório. |
| Amazon CloudWatch | Logs e métricas. | Acompanhar erros e duração das execuções. |
| Amazon RDS | Banco relacional gerenciado. | Alternativa a avaliar se o histórico exigir um banco servidor. Esta proposta mantém o SQLite para eventos. |

### Exemplo de uma simulação de cinco minutos

1. Ao concluir a simulação, a API aguardaria o último ciclo do ETL e exportaria somente as leituras daquela execução. O Parquet atual pode conter até 24 horas de dados. Para separar execuções, a proposta prevê um identificador por simulação.
2. A API enviaria o arquivo ao S3. A criação de um objeto em `processados/` com sufixo `.parquet` acionaria o Lambda.
3. A função calcularia média, mínimo, máximo, desvio padrão e número de leituras por equipamento e sensor. O resultado seria gravado em `relatorios/`, fora do filtro de entrada, para evitar que o relatório acionasse a própria função.
4. O painel consultaria o relatório pela API .NET. Enquanto o processamento estivesse pendente, os gráficos ao vivo continuariam disponíveis.

### Exemplo de organização do bucket

O nome `dadosengenharia-telemetria` é ilustrativo. Os prefixos antes do nome do arquivo permitem agrupar objetos por finalidade e data.

```text
brutos/2026/12/18/sim-001/medidores_163000.txt
processados/2026/12/18/sim-001.parquet
relatorios/2026/12/18/sim-001.json
backups/2026/12/18/eventos.db
```

O fluxo de relatórios precisaria apenas de `processados/` e `relatorios/`. Arquivar TXT e manter backups seriam decisões separadas. Para o SQLite, usar uma cópia consistente do banco.

### O que validar antes de implementar

Manter o bucket privado, limitar as permissões de cada serviço e testar se uma notificação repetida gera um único relatório por simulação. Definir a retenção no S3 separadamente da janela local de 24 horas. Comparar custos de armazenamento, requisições, execução e logs com a opção de gerar o relatório na própria EC2.

## Histórico de eventos com SQLite e DynamoDB

**Proposta para avaliação · 21/12/2026.** A decisão inicial de usar SQLite continua válida para execução local. Na AWS, avaliar o DynamoDB como alternativa gerenciada para o histórico. Usar um provedor por ambiente, escolhido por configuração.

![Fluxo de medições e histórico de eventos](assets/diagramas/06-fluxo-medicoes-eventos.svg)

Na EC2 ficam o coletor, o ETL, a API e o painel. O coletor poderá consultar a Lambda de sensores por HTTPS com IAM. O ETL transforma TXT em Parquet. A API lê o Parquet para os gráficos e acompanha `coletor.online` e `processador.online` para detectar falhas. O painel recebe os dois tipos de informação pela API.

### O que registrar

Registrar mudanças de estado em vez de cada pulso. Exemplo de uma interrupção de 69 segundos durante uma simulação ativa.

| Hora | Origem | Evento |
| --- | --- | --- |
| 09:05:12 | Coletor | Heartbeat expirou |
| 09:05:12 | API | Simulação pausada com 180 s restantes |
| 09:06:21 | Coletor | Heartbeat restabelecido |
| 09:06:21 | API | ETL também online. Retomada com 180 s restantes |

Se o ETL continuar offline, manter a pausa. Parar ou limpar cancela a retomada. O Angular deve atualizar o painel sem F5, preservando o sensor selecionado. Limpar leituras preserva o histórico.

### Como persistir os eventos

A API .NET recebe uma implementação de `IRepositorioEventos` por injeção de dependência. O SQLite usa arquivo em volume persistente. O DynamoDB usa a tabela proposta `dadosengenharia-eventos`, totalmente isolada de outros sistemas. A Lambda de sensores não precisa acessar essa tabela.

```json
{
  "simulacaoId": "sim-001",
  "instanteEvento": "2026-12-21T12:05:12.000Z#evt-001",
  "processo": "coletor",
  "evento": "HEARTBEAT_OFFLINE",
  "severidade": "ERROR",
  "mensagem": "Coletor deixou de responder"
}
```

Para consultar eventos por simulação, usar `simulacaoId` como chave de partição e `instanteEvento` como chave de ordenação. Reutilizar o mesmo identificador nas tentativas de gravação. Definir como consultar eventos fora de uma simulação antes de fixar as chaves. Exibir somente as últimas 24 horas e tratar a limpeza física separadamente.

### Critérios para adotar na AWS

Comparar custo, latência e comportamento sem rede. Restringir o acesso da API à tabela necessária. Testar falha de gravação sem interromper o monitoramento, recuperação parcial, eventos duplicados e cancelamento manual. Confirmar que a execução local dispensa credenciais AWS.
