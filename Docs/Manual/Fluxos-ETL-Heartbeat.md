[← Central de manuais](README.md) · [Guia 01 · Arquitetura](01-Arquitetura.md) · [Guia 05 · Simulação](05-Simulacao-Sensores.md)

# Coleta, ETL e monitoramento

O coletor simula os sensores e grava os arquivos TXT. O processador lê esses arquivos, transforma as medições e grava o Parquet.

Na transformação, o Polars cruza o equipamento e o sensor do TXT com `sensores.json`. O NumPy subtrai a base da medição. O Parquet conserva `Valor` e inclui `ValorReferencia` e `DesvioReferencia`. Veja o [cálculo e os casos sem referência](05-Simulacao-Sensores.md).

**01 · Onde começa o ETL?**

![Onde começa o ETL?](assets/diagramas/01-onde-comeca-etl.svg)

**02 · Dois heartbeats · Monitoramento dos serviços**

![Dois heartbeats · Monitoramento dos serviços](assets/diagramas/01-dois-heartbeats.svg)

| Heartbeat | O que monitora |
| --- | --- |
| `coletor.online` | Disponibilidade do processo de coleta |
| `processador.online` | Disponibilidade do processo ETL completo (E, T e L) |

O segundo heartbeat acompanha o ciclo completo do ETL, permitindo identificar se o processamento travou em alguma das três etapas.

Se o sinal deixar de ser atualizado, consulte os logs do processador para descobrir em qual etapa ocorreu a interrupção.

Os pontos verdes representam os dois processos online. O processador atualiza seu sinal ao concluir cada ciclo, inclusive quando verifica a pasta e não encontra arquivos novos. Assim, o painel pode distinguir um ETL em espera de um ETL que deixou de responder.
