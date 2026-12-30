[← Central de manuais](Manual/README.md)

# Monitoramento de Heartbeat & Deploy no Ubuntu (Lightsail)

Sintonia fina da detecção de status offline na interface e configuração de serviços systemd em produção.

> **Documento histórico (fase inicial · systemd/Lightsail):** a implementação atual substituiu o arquivo único `servico.online` por dois heartbeats independentes (`coletor.online` e `processador.online`, tolerância de 10 s monitorada por `MonitorSimulacao`) e adotou containers Docker Linux (`compose.yaml` + Caddy) em vez de serviços `systemd` no Lightsail. Consulte [Guia 01 · Arquitetura](Manual/01-Arquitetura.md), [Guia 04 · Docker e Deploy](Manual/04-Deploy.md) e [Central de manuais](Manual/README.md).

## 1. Por que o aviso "Coletor de dados offline" demora alguns segundos?

A detecção de queda do coletor depende da soma de duas janelas de tempo independentes entre o backend e o frontend:

| Camada | Parâmetro | Comportamento |
| --- | --- | --- |
| **Backend (.NET)** `SimulacaoController.cs` | `ToleranciaHeartbeatSegundos` (Padrão: `10s` → Recomendado: `6s`) | Como o Python grava o arquivo `servico.online` a cada 2s em espera (e a cada 5s em coleta), reduzir a tolerância para **6 segundos** evita falsos negativos e acelera o aviso de queda. |
| **Frontend (Angular)** `app.ts` | `timerDados` (`5000ms`) e Signal `statusCarregado` | O navegador consulta `GET /api/simulacao/status` periodicamente. Usar um Signal `statusCarregado` impede que o banner amarelo apareça antes da primeira resposta do servidor concluir. |

```csharp
// Ajuste fino no SimulacaoController.cs:
private const int ToleranciaHeartbeatSegundos = 6;
```

## 2. Preparar o Ambiente Virtual (.venv) no Servidor Linux

Nunca copie a pasta `.venv` do Windows para o Linux. Após clonar o projeto no servidor Ubuntu, entre na pasta `Scripts_ETL` e execute:

```bash
sudo apt update && sudo apt install -y python3-venv
cd /home/ubuntu/DadosEngenharia/Scripts_ETL
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
```

## 3. Serviço do Coletor de Dados (/etc/systemd/system/dados-coletor.service)

Mantém o `coletor_dados.py` em repouso sinalizando `servico.online` e inicia a geração de arquivos `.txt` sob demanda quando o usuário clica na interface web:

```ini
[Unit]
Description=Coletor de Dados Industriais (Simulador)
After=network.target

[Service]
Type=simple
User=ubuntu
WorkingDirectory=/home/ubuntu/DadosEngenharia/Scripts_ETL
ExecStart=/home/ubuntu/DadosEngenharia/Scripts_ETL/.venv/bin/python -u coletor_dados.py
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
```

## 4. Serviço do Processador ETL (/etc/systemd/system/dados-etl.service)

Monitora a pasta `Dados/entrada/`, aplica limpeza e retenção deslizante de 24h com Polars e atualiza o `dados_campo.parquet`:

```ini
[Unit]
Description=Pipeline ETL Polars para Parquet
After=network.target

[Service]
Type=simple
User=ubuntu
WorkingDirectory=/home/ubuntu/DadosEngenharia/Scripts_ETL
ExecStart=/home/ubuntu/DadosEngenharia/Scripts_ETL/.venv/bin/python -u processar_dados_campo.py
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
```

## 5. Comandos de Ativação e Monitoramento no Ubuntu

```bash
# Recarregar systemd, habilitar no boot e iniciar ambos os serviços
sudo systemctl daemon-reload
sudo systemctl enable dados-coletor.service dados-etl.service
sudo systemctl start dados-coletor.service dados-etl.service

# Verificar status e acompanhar logs em tempo real
sudo systemctl status dados-coletor.service dados-etl.service
sudo journalctl -u dados-coletor -u dados-etl -f
```
