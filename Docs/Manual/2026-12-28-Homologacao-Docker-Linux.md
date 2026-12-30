[← Central de manuais](README.md) · [Guia 02 · Capacidade da EC2](02-Capacidade-EC2.md) · [Guia 04 · Docker e Deploy](04-Deploy.md) · [Planejamento](../Etapas-Desenvolvimento.md)

> *Relatório de homologação · 28 dez 2026*

# Homologação em Docker Linux

**Sessão de 300 segundos aprovada.** Os quatro serviços passaram nas verificações de saúde. Os dados e a sessão permaneceram disponíveis após a reinicialização dos contêineres.

- **303,8 s** — Duração observada
- **450** — Registros
- **150** — TXT processados
- **0** — Erros nas 50 leituras

## Como a sessão evoluiu

O teste registrou 49 respostas HTTP 200 e uma resposta 304, indicando que o conteúdo daquela consulta permanecia inalterado.

| Tempo decorrido | Restante | Registros |
| --- | --- | --- |
| 2 s | 298 s | 6 |
| 63 s | 237 s | 96 |
| 124 s | 176 s | 189 |
| 187,9 s | 113 s | 285 |
| 248,9 s | 52 s | 378 |
| 303,8 s | Concluída | 450 |

A suíte inteira levou 7 min 14 s, das 09h41min50s às 09h49min04s, no horário de São Paulo.

## Falhas e recuperação

Antes da sessão contínua, o teste interrompeu os serviços e verificou se o cronômetro permanecia congelado durante cada pausa.

| Interrupção | Tempo preservado |
| --- | --- |
| Coletor | 298 s |
| Processador ETL | 296 s |
| Ambos | 295 s |

Na falha dupla, o retorno de apenas um serviço manteve a pausa. A simulação retomou quando os dois voltaram a emitir seus sinais de atividade.

- A trava compartilhada entre .NET e Python impediu a limpeza durante o processamento (HTTP 409). O teste de espera pela trava gerou o tempo limite esperado em 0,97 s.
- O teste verificou o processamento com Polars e NumPy, a gravação em Parquet, a quarentena e a exclusão de registros com mais de 26 horas na janela de retenção de 24 horas.
- O acesso por HTTPS via Caddy passou nas verificações de cookies e proteção contra requisições indevidas (CSRF). A operação restrita devolveu HTTP 403 ao visitante e foi permitida ao operador autorizado.

## Memória dos quatro serviços

| Serviço | Repouso MiB | Em carga MiB |
| --- | --- | --- |
| Web (.NET e Angular) | 73,87 | 106,70 |
| Coletor | 31,48 | 20,35 |
| ETL | 41,27 | 59,98 |
| Caddy | 20,29 | 25,37 |
| Total | 166,91 | 212,40 |

O volume de telemetria ocupou 640 KiB e o de chaves, 8 KiB. As imagens web, ETL e Caddy mediram respectivamente 340,6 MB, 496,9 MB e 87,4 MB.

**Capacidade da EC2 ainda em avaliação.** O Docker local informou um limite de 15,49 GiB, e os dois valores de memória registrados (166,91 MiB em repouso e 212,40 MiB em carga) são amostras locais pontuais. Antes de compartilhar uma instância EC2 de 1,9 GiB com outras aplicações hospedadas no mesmo servidor, é necessário medir picos simultâneos, memória disponível, uso de swap e pressão de disco sob carga representativa.

## Como reproduzir

Na raiz do projeto, use Docker em modo Linux. Reserve o projeto `dadosengenharia_teste` para esta suíte, pois ela remove os volumes de teste na preparação e na limpeza.

```bash
docker compose -p dadosengenharia_teste build web etl
python tests/teste_docker_linux.py
```

O comando padrão inclui os 300 segundos reais. A opção `--pular-300s` serve para uma verificação reduzida.

**Origem dos resultados** · Saída local da suíte em 28/12/2026 com Docker Compose v5.7.1. O Git indicava [develop · 782e5a0](https://github.com/Weiderson/DadosEngenharia/commit/782e5a03ee64dccc3dd97d84c93be142ff2b260d) antes do teste.
