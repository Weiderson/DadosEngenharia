[← Central de manuais](Manual/README.md) · [Guia 01 · Arquitetura](Manual/01-Arquitetura.md)

> *Relatório técnico · 21 dez 2026 · atualizacoes-v2*

# Validação da sincronização do ETL

Com o ETL parado por 20 segundos, a API respondeu às quatro consultas de status em cada ambiente. A separação das travas manteve o coletor online no Windows e no Linux.

> **Documento histórico de 21/12/2026 · resultados originais preservados:** este relatório registra a validação inicial das duas travas e da pausa de 20 s antes da retomada automática, do endpoint otimizado `/painel`, do bundle Angular tree-shaken e da homologação Docker Compose completa. Para a documentação atual, consulte [Guia 01 · Arquitetura](Manual/01-Arquitetura.md) e [Homologação Docker Linux (28/12/2026)](Manual/2026-12-28-Homologacao-Docker-Linux.md).

> **Resultado local · recuperação confirmada:** os dois processos voltaram a sinalizar sem reinício. A coleta só recomeçou após um novo comando. A regressão Linux passou com as duas travas. A limpeza recusada com HTTP 409 preservou todos os sete arquivos verificados.

## Onde os acessos concorriam

A API em C# decide quando a simulação pode começar, parar ou ser limpa. O coletor e o ETL em Python executam ciclos independentes. Uma decisão tomada no início de um ciclo podia perder a validade antes da gravação.

- **Início simultâneo.** Duas requisições podiam encontrar a simulação parada e regravar a hora inicial, prolongando a sessão.
- **Parada durante a coleta.** O coletor podia verificar a flag, receber uma parada e ainda publicar um TXT.
- **Limpeza durante o ETL.** Um lote já lido em memória podia recriar o Parquet depois da exclusão. O arquivamento também podia encontrar um TXT já removido.
- **Leitura concorrente.** Entre verificar a existência do Parquet e abrir o caminho, a versão podia mudar ou desaparecer.

## O que a primeira trava resolveu

O primeiro desenho usou o byte inicial de `.simulacao.lock` para todas as operações. O .NET usou `FileStream.Lock(0, 1)`. O Python usou `msvcrt.locking` no Windows e `fcntl.lockf` no Linux. O fechamento do descritor libera a trava. A presença do arquivo no disco é normal.

Um `SemaphoreSlim` também serializa os acessos locais da API, pois no Linux a trava de registro pertence ao processo. A API passou a verificar e alterar a flag sob proteção, sem reiniciar o relógio de uma sessão ativa. O mesmo bloqueio cobria o ciclo inteiro do ETL. Essa escolha funcionou com ciclos curtos, mas vinculou a disponibilidade de todos os serviços à duração do lote.

## Testes no Windows e no Docker Linux

Os testes usaram cópias dos scripts e dados temporários. No Docker Desktop, a API ASP.NET 10 e os processos Python 3.13 rodaram em dois containers Linux com um volume nativo compartilhado em `/dados`, sem publicar portas no host. O ambiente utilizou NumPy 2.5.5 e Polars 2.2.0.

**Validações com a trava única**

| Ambiente | Procedimento e resultado |
| --- | --- |
| Windows | O início simultâneo preservou a hora inicial. A limpeza foi rejeitada durante a simulação. Leitura, parada e limpeza passaram. A interrupção individual de cada serviço manteve o outro online. |
| Windows | Um registro antigo foi filtrado. A flag recuada em 301 segundos encerrou a sessão. O controle por PowerShell confirmou as paradas e os reinícios. |
| Linux | Três ciclos com oito inícios simultâneos e vinte chamadas concorrentes por ciclo. Nas 75 verificações após a limpeza, nenhum TXT reapareceu e a API continuou retornando 404 para o Parquet. |
| Linux | Com a trava ocupada, a API aguardou. Após SIGKILL no processo Python que a detinha, a API respondeu dentro do prazo de três segundos. O arquivo de trava permaneceu no volume. |

A API compilou em Release sem erros ou avisos. O Angular compilou com 511,51 kB no pacote inicial, 11,51 kB acima do orçamento. As rotas do pacote foram conferidas com os endpoints da API.

## A falha durante a pausa de 20 segundos

Encerrar um processo libera seus descritores. Para testar um processo ainda vivo, o ensaio seguinte inseriu uma pausa de 20 segundos na cópia do ETL, depois de adquirir a trava e antes de processar o lote. A API recebeu consultas de status aos 2, 7, 12 e 16 segundos, com prazo de 3 segundos por chamada. A idade dos sinais foi medida diretamente nos arquivos.

Nos dois sistemas, todas as consultas de status excederam o prazo. A espera bloqueou a renovação do coletor e impediu a API de informar qual serviço estava atrasado. No Windows, o coletor saiu com código 1 após `Resource deadlock avoided`. No Linux, aguardou a liberação e voltou a funcionar.

## Como as duas travas trabalham

**Sincronização entre API, coletor e ETL**

```mermaid
flowchart TD
    subgraph EST["Estado (.simulacao.lock)"]
        A["API .NET e Coletor Python"] --> B["Flag, heartbeats e publicação de TXT"]
    end
    subgraph PROC["Processamento (.processamento.lock)"]
        C["ETL Python"] --> D["TXT → Parquet → arquivamento"]
    end
    D -->|"Fim do ciclo: libera processamento"| E["Adquire .simulacao.lock → atualiza heartbeat → libera"]
    A -->|"Limpeza: adquire estado e testa processamento"| F{"Processamento<br/>livre?"}
    F -->|"Sim"| G["Limpa sob as duas travas"]
    F -->|"Ocupado"| H["Retorna HTTP 409"]
```

O ETL solta a trava de processamento antes de pedir a de estado. A limpeza não espera pelo ETL enquanto mantém o estado bloqueado. Assim, um lote demorado não impede o coletor de renovar seu sinal nem a API de consultar a sessão.

Parar impede novas coletas. Os TXT já publicados ainda podem ser processados. Só uma limpeza concluída confirma a exclusão. Se a simulação continua ativa, a API rejeita a limpeza com HTTP 400.

## Resultados antes e depois

**Pausa de 20 s · uma execução por configuração e ambiente**

| Medição | Windows | Linux Docker |
| --- | --- | --- |
| **Antes · trava única** |  |  |
| Status dentro de 3 s | 0 de 4 | 0 de 4 |
| Idade do coletor aos 16 s | 17,25 s | 17,09 s |
| Idade do ETL aos 16 s | 18,07 s | 17,01 s |
| Após a liberação | Coletor encerrado | Ambos online |
| **Depois · travas separadas** |  |  |
| Status dentro de 3 s | 4 de 4 | 4 de 4 |
| Maior latência de status observada | 5 ms | 12 ms |
| Idade do coletor aos 16 s | 1,63 s | 1,18 s |
| Idade do ETL aos 16 s | 17,02 s | 17,08 s |
| 3 s após a liberação | Mesmos processos online, simulação parada | Mesmos processos online, simulação parada |
| Novo início após limpeza | 3 registros | 3 registros |

Aos 2 e 7 segundos, os dois serviços estavam online. Aos 12 e 16 segundos, somente o ETL estava offline. Aos 16 segundos, a parada respondeu 200, o início retornou 400 e a leitura retornou 404 porque o primeiro Parquet ainda não havia sido publicado.

A limpeza retornou **409 em 11 ms no Windows e 22 ms no Linux**. Após a liberação, a limpeza foi aceita e um novo início produziu dados. A suíte de sincronização do Windows também passou novamente.

### Regressão no Docker Linux com as duas travas

O ensaio repetiu três ciclos com oito inícios simultâneos e vinte chamadas concorrentes por ciclo, entre leituras, paradas, limpezas e consultas de status. Após cada limpeza final, foram feitas 25 verificações. Em todas as 75, a API retornou 404 para o Parquet e nenhum TXT reapareceu. A interrupção individual dos serviços preservou o outro heartbeat. O encerramento forçado do processo que detinha a trava de estado liberou a consulta de status em até três segundos.

### Limpeza com dados existentes e ETL travado

Em uma nova simulação, o primeiro lote gerou três registros. O ETL permaneceu vivo e reteve a trava de processamento por 20 segundos no ciclo seguinte. Quando o sinal do ETL venceu, o coletor continuou online e a sessão parou.

**Resultado da tentativa de limpeza no volume isolado**

| Etapa | Resultado observado |
| --- | --- |
| Durante a pausa | `POST /api/simulacao/limpar` retornou **HTTP 409 em 1,27 ms**. |
| Integridade | O Parquet, o TXT arquivado e os cinco TXT pendentes mantiveram os mesmos caminhos e conteúdo byte a byte. A API devolveu os mesmos três registros. |
| Recuperação | O mesmo ETL retomou o processamento dos cinco TXT. O lote terminou com 18 registros no total. |
| Nova limpeza | A API aceitou a operação. Após três segundos, a consulta retornou 404 e não havia TXT no volume. |

O tempo de 1,27 ms corresponde a uma única tentativa com dados existentes. As medições anteriores de 11 ms e 22 ms correspondem à pausa antes da primeira publicação.

## Integridade dos dados e sinais de vida

- **Publicação atômica.** O coletor termina o TXT temporário antes de usar `os.replace`. O ETL só seleciona arquivos `*.txt`, substitui o Parquet pelo temporário concluído e depois arquiva os TXT. A API publica a flag por renomeação.
- **Leitura.** A API abre uma versão do Parquet e usa o mesmo descritor para o ETag e a leitura. Uma resposta iniciada antes da limpeza pode terminar com a versão anterior.
- **Retenção.** Ao incorporar novos lotes, o ETL mantém as últimas 24 horas no Parquet e elimina duplicatas por data e hora, equipamento e sensor. Esse filtro não apaga os TXT arquivados.
- **Disponibilidade.** O coletor renova `coletor.online` a cada ciclo de aproximadamente 2 s. O ETL renova `processador.online` após o ciclo e espera 1 s. Um sinal com mais de 10 s indica indisponibilidade.
- **Sessão.** A simulação dura até 300 s. Um sinal vencido interrompe a sessão. Hoje é preciso solicitar um novo início após a recuperação.

## Arquivos e reprodução dos testes

### Arquivos envolvidos na sincronização

- `DadosEngenharia.Server/Controllers/` — `SimulacaoController.cs` controla sessão e limpeza. `RegistrosParquetController.cs` abre a versão de leitura. O novo `TravaDados.cs` coordena os bloqueios.
- `Scripts_ETL/` — `heartbeat.py` fornece sinais e travas. `coletor_dados.py` protege a publicação. `processar_dados_campo.py` separa processamento e renovação do sinal.
- `rodar_teste_local.py` e `controlar.ps1` gerenciam os processos e confirmam a parada. O `.gitignore` exclui sinais de controle e arquivos de trava.
- O [guia de arquitetura](Manual/01-Arquitetura.md) registra o ensaio. A [central](Manual/README.md) reúne os guias e este relatório.

### Repetir no Windows

Na raiz do projeto, use Python com as dependências de `Scripts_ETL/requirements.txt`. O primeiro teste procura a API em Debug e o segundo em Release.

```bash
dotnet build DadosEngenharia.Server -p:ApiOnly=true
python tests/teste_sincronizacao.py
dotnet build DadosEngenharia.Server -c Release -p:ApiOnly=true
python tests/teste_travamento.py
```

No Linux, execute `python tests/teste_travamento.py --docker` em um container de teste com a mesma rede da API de teste na porta 8080. Monte um volume vazio e exclusivo em `/dados` nos dois containers e configure `Dados__PastaBase=/dados` na API. O ensaio envia comandos de limpeza. Nunca o aponte para uma base em uso.

## Limites da validação

As latências são amostras locais. O ensaio pausou o ETL antes do lote e não simulou falha de disco durante a substituição, bloqueio prolongado da trava de estado ou carga contínua. A publicação atômica de um arquivo não torna o lote e o arquivamento uma transação única.

A regressão adicional com a base preenchida foi executada em um ensaio isolado no Docker Linux. O teste salvo em `tests/teste_travamento.py` cobre a pausa antes do primeiro Parquet. Ainda falta conferir a mensagem de conflito no Angular e repetir o cenário de base preenchida no Windows.

Não houve teste visual completo no navegador, ensaio de 300 segundos em tempo real, validação em armazenamento de rede ou implantação na EC2.

## Próximas etapas

1. **Regressão de concorrência no Linux · concluída.** Três ciclos e 75 verificações passaram com as travas separadas.
2. **HTTP 409 · validado na API Linux.** Conferir o aviso no painel e incorporar a verificação dos arquivos preenchidos à suíte automatizada.
3. **Realizar um commit de segurança.** Revisar o diff e os arquivos novos, separando os testes e a documentação dos dados gerados.
4. **Implementar a retomada automática da simulação.** Distinguir falha temporária de parada manual e respeitar o tempo restante da sessão.
5. **Implementar o histórico de eventos.** Registrar início, parada, expiração, indisponibilidade e recuperação.
6. **Integrar Lambda e DynamoDB.** Definir o formato dos eventos e evitar duplicação em reenvios.
7. **Implantar na EC2.** Validar capacidade, volumes, isolamento de outros containers na instância e procedimento de reversão antes da implantação.
