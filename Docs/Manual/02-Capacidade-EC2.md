[← Central de manuais](README.md) · [Guia 01 · Arquitetura](01-Arquitetura.md) · [Guia 04 · Docker e Deploy](04-Deploy.md)

> *Guia 02 / 07 · Planejamento de capacidade*

# Capacidade da EC2

Roteiro para medir consumo em repouso, durante a simulação e sob concorrência em uma instância EC2 enxuta (~2 GiB de RAM).

## Ponto de partida

Em servidores de ~2 GiB de RAM compartilhados com outras aplicações web, é necessário medir a folga real de memória e disco antes de manter a demonstração ativa continuamente.

Em homologação local em Docker Linux na branch `develop` (`782e5a0`, 28/12/2026), os quatro containers registraram amostras pontuais de `166,91 MiB` em repouso e `212,40 MiB` em carga durante a sessão completa de 303,8 s ([ver relatório de homologação](2026-12-28-Homologacao-Docker-Linux.md)). Na validação inicial da Etapa 6 (24/12/2026), as amostras haviam sido de `111,09 MiB` em repouso e `165,85 MiB` em carga. Ambos os conjuntos são amostras locais e não substituem a medição real na instância EC2 de destino.

## 1. Medir antes de iniciar

No servidor Linux via SSH, registre a coluna `available` de `Mem`, a swap usada, o espaço livre e o consumo de cada container.

```bash
free -h
swapon --show
df -h /
nproc
docker stats --no-stream
```

## 2. Repetir em quatro cenários

1. Instância com os serviços existentes sozinhos, como linha de base.
2. DadosEngenharia ligado, sem simulação ativa.
3. Simulação ativa com o painel aberto.
4. Simulação ativa sob uso simultâneo da instância.

Use um arquivo representativo de 24 horas. O painel consulta `GET /api/registrosparquet/painel` (índice compacto em cache por versão do arquivo, ETag e compressão Brotli/Gzip — cerca de 10,55 KB JSON / 1,38 KB gzip em 129.600 linhas), enquanto `GET /api/registrosparquet` permanece disponível para exportação completa. O processador ETL mantém dados antigos e novos em memória durante a combinação. Observe vários ciclos.

```bash
watch -n 2 "free -h && docker stats --no-stream"
```

Finalize a observação com Ctrl+C.

## 3. Critérios de decisão

Anote para cada cenário a menor RAM disponível, o pico por container, o uso de swap e o tempo de resposta dos painéis. Verifique reinícios e eventos de falta de memória.

```bash
docker ps -a
sudo journalctl -k --since "1 hour ago" | grep -Ei "out of memory|oom|killed process"
```

Se houver encerramentos, lentidão persistente ou crescimento contínuo da swap, interrompa o stack do DadosEngenharia. Avalie executar os processos Python sob demanda, definir limites de memória após medir ou utilizar uma instância com 4 GiB de RAM. Uma área de swap (ex.: 2 GiB) atua apenas como reserva para picos, sem substituir capacidade efetiva de RAM.
