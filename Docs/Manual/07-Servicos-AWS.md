[← Central de manuais](README.md) · [Guia 02 · Capacidade da EC2](02-Capacidade-EC2.md) · [Guia 06 · Decisões Arquiteturais](06-Decisoes-Arquiteturais.md)

> *Guia 07 / 07 · Infraestrutura local e roadmap AWS · 28 dez 2026*

# Infraestrutura e serviços AWS

Separação entre o que já está implementado e testado localmente (Docker Compose e Caddy), o que depende de validação na nuvem e os serviços AWS planejados para evolução futura. A aplicação ainda não está implantada na AWS.

## 1. Situação atual por componente

| Recurso / Serviço | Finalidade prevista no projeto | Estado atual |
| --- | --- | --- |
| **Docker Compose + Caddy** | Orquestração dos quatro containers (`web`, `coletor`, `etl`, `caddy`), HTTPS na mesma origem, volumes isolados e encerramento por `SIGTERM`. | Implementado · testado localmente |
| **GitHub Container Registry (GHCR)** | Armazenar imagens Linux imutáveis (`@sha256:...`) geradas na CI para promover a mesma imagem da homologação para a produção. | Planejado |
| **Amazon EC2** | Servidor virtual Linux para hospedar os containers `web`, `coletor` e `etl` com volume EBS compartilhado e proxy Caddy. | Pendente de avaliação e deploy |
| **AWS Budgets** | Alertas preventivos de custo antes de provisionar novos recursos em nuvem e encerramento de laboratórios temporários. | Pré-requisito de governança |
| **Amazon S3** | Armazenar privadamente o Parquet de cada simulação concluída (`processados/`) e os relatórios JSON resultantes (`relatorios/`). | Planejado |
| **AWS Lambda** | Processar sob demanda cada Parquet salvo no S3 para calcular média, mínimo, máximo, desvio padrão e contagem sem manter servidor ativo. | Planejado |
| **Amazon DynamoDB** | Alternativa gerenciada em nuvem para o histórico persistente de eventos por meio de `IRepositorioEventos` (no lugar do SQLite local). | Planejado |

> **Alerta de custos e capacidade:** o projeto atual executa integralmente sem dependências nem cobranças na AWS. Antes de provisionar recursos na nuvem, configure alertas no **AWS Budgets**, aplique menor privilégio no IAM e valide a folga de memória e swap da EC2 seguindo o [Guia 02 · Capacidade da EC2](02-Capacidade-EC2.md).

## 2. Comparativo de hospedagem: Lightsail, EC2 e Amplify

A escolha do serviço AWS depende do nível de controle desejado sobre containers, volumes compartilhados e proxy reverso.

| Serviço | Responsabilidade da equipe | Aderência ao DadosEngenharia |
| --- | --- | --- |
| **Amazon Lightsail** | Servidor virtual pré-configurado com preço fixo mensal; a equipe administra SO, Docker e atualizações. | Opção simples para demonstração dedicada em instância isolada. |
| **Amazon EC2** | Controle completo de máquina virtual, rede, EBS, Docker Compose e HTTPS via Caddy. | Alvo planejado para executar os containers `web`, `coletor` e `etl` com volume EBS compartilhado e proxy reverso Caddy. |
| **AWS Amplify Hosting** | Hospedagem gerenciada para aplicações frontend SPA/SSR com CDN e TLS automáticos. | Alternativa futura para publicar apenas o Angular em hospedagem estática, mantendo a API .NET e os serviços Python em containers na EC2. |

## 3. Próximos serviços planejados para evolução em nuvem

Os serviços abaixo fazem parte do roadmap evolutivo e **ainda não estão integrados** ao fluxo em execução (que roda integralmente sem dependências AWS):

1. **Amazon S3** — armazenamento privado de arquivos Parquet por simulação concluída e dos relatórios JSON gerados.
2. **AWS Lambda** — processamento sob demanda disparado ao salvar um Parquet em `processados/`, calculando estatísticas (média, mínimo, máximo, desvio padrão e contagem) e gravando em `relatorios/` (evitando loops).
3. **Amazon DynamoDB** — opção gerenciada para o histórico persistente de eventos via interface `IRepositorioEventos` (alternativa em nuvem ao SQLite local).
4. **Amazon SNS** — distribuição de alertas em caso de falha prolongada de coleta ou processamento.
5. **AWS Glue Data Catalog & Amazon Athena** — catalogação do schema Parquet no S3 e consultas SQL ad-hoc sobre múltiplas simulações.

[Ver a proposta detalhada de S3, Lambda e DynamoDB](06-Decisoes-Arquiteturais.md) · [Consultar etapas do projeto](../Etapas-Desenvolvimento.md)
