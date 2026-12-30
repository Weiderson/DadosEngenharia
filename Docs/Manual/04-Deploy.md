[← Central de manuais](README.md) · [Guia 02 · Capacidade da EC2](02-Capacidade-EC2.md) · [Guia 05 · Simulação](05-Simulacao-Sensores.md)

> *Guia 04 / 07 · Atualizado em 29 dez 2026*

# Docker Compose, validação Linux e deploy

Arquitetura de containers multi-stage, volumes isolados, proxy Caddy HTTPS, consumo real medido no Linux e roteiro para a futura publicação na EC2 sem interferir em outras aplicações hospedadas no mesmo servidor.

## 1. Arquitetura Docker (Etapa 6 · I-01 e B-06)

O stack Linux em `compose.yaml` executa quatro containers independentes com builds multi-stage (`DadosEngenharia.Server/Dockerfile` e `Scripts_ETL/Dockerfile`), fuso horário `America/Sao_Paulo` (`UTC-03:00`), usuário não-root unificado (`UID/GID 1654`) e encerramento seguro por `SIGTERM`.

**Fluxograma da arquitetura Docker · mesma origem via Caddy e isolamento de volumes/redes**

![Arquitetura Docker do DadosEngenharia](assets/diagramas/04-arquitetura-docker.svg)

### Responsabilidade de cada container

| Serviço | Imagem / Estágios | Rede e Exposição | Volumes | Healthcheck e Encerramento |
| --- | --- | --- | --- | --- |
| `web` | `dadosengenharia-web:local` (`node:24-alpine` → `dotnet/sdk:10.0` → `dotnet/aspnet:10.0`) | `rede_proxy` apenas (porta interna `8080`, zero `ports` no host) | `dados_telemetria` + `dados_chaves` (privado, `chmod 700`) | `dotnet DadosEngenharia.Server.dll --healthcheck http://127.0.0.1:8080/healthz` · `SIGTERM` (15 s) · `unless-stopped` |
| `coletor` | `dadosengenharia-etl:local` (`python:3.13-slim` · `coletor_dados.py`) | `network_mode: none` (isolamento total de rede) | `dados_telemetria` apenas | `hb.online(hb.coletor, 15)` · `SIGTERM` (10 s) · `unless-stopped` |
| `etl` | `dadosengenharia-etl:local` (`python:3.13-slim` · `processar_dados_campo.py`) | `network_mode: none` (isolamento total de rede) | `dados_telemetria` apenas | `hb.online(hb.processador, 15)` · `SIGTERM` (15 s) · `unless-stopped` |
| `caddy` | `caddy:2-alpine` | `rede_proxy` + publicação local `127.0.0.1:8480→80` e `127.0.0.1:8443→443` | `./deploy/caddy/Caddyfile:ro`, `caddy_data`, `caddy_config` | `wget --no-check-certificate https://127.0.0.1/healthz` · `SIGTERM` (10 s) |

> **Segurança de credenciais em `env_file`:** `compose.yaml` carrega `.env.docker` (fora do Git) com `format: raw`, evitando que cifrões `$` nos hashes `pbkdf2-sha512$220000$...` sejam interpretados como variáveis pelo Docker Compose.

### Hardening dos Dockerfiles (Etapa 10.1 · SonarQube Cloud)

- **Angular:** instala dependências com `npm ci --ignore-scripts --no-audit --no-fund` e compila via CLI local (`./node_modules/.bin/ng build --configuration production`), sem execuções sob demanda com `npx`.
- **Python:** instala apenas wheels binários verificados por hash SHA-256 (`pip install --no-cache-dir --require-hashes --only-binary :all: -r requirements.txt`), com dependências diretas e transitivas travadas (`numpy==2.5.5`, `polars==2.2.0`, `polars-runtime-32==2.2.0`).
- **Permissões no runtime:** `/app` e `/opt/venv` pertencem a `root:root` sem escrita para o usuário não-root `1654` (scripts Python em `0444`, binários .NET em `u=rwX,go=rX`); a escrita fica restrita aos volumes `/var/dados_engenharia` (`770`) e `/var/dados_engenharia_chaves` (`700`).

## 2. Comandos de build, execução, parada e monitoramento

Prepare primeiro o arquivo de credenciais fora do Git copiando `.env.docker.example` para `.env.docker` e preenchendo os hashes PBKDF2-HMAC-SHA512 (≥ 220.000 iterações):

```bash
# 1. Build multi-stage das imagens Linux
docker compose -p dadosengenharia build

# 2. Gerar hashes PBKDF2-HMAC-SHA512 (>= 220.000 iterações) sem salvar senhas no Git
docker run --rm -i dadosengenharia-web:local --gerar-hash

# 3. Iniciar os 4 serviços em segundo plano e acompanhar a saúde
docker compose -p dadosengenharia up -d
docker compose -p dadosengenharia ps

# 4. Consultar logs e verificar o consumo atual dos containers
docker compose -p dadosengenharia logs -f --tail 60
docker stats --no-stream $(docker compose -p dadosengenharia ps -q)

# 5. Encerrar com segurança (preservando volumes dados_telemetria e dados_chaves)
docker compose -p dadosengenharia stop

# 6. Executar a suíte oficial isolada no Docker Linux (projeto exclusivo dadosengenharia_teste)
python tests/teste_docker_linux.py
```

Acesse localmente via `https://localhost:8443/` (certificado interno do Caddy). Nunca execute `docker system prune` ou comandos globais no host quando houver outros projetos em execução na mesma máquina.

### Validação TLS, build preventivo do ETL e sub-rede dinâmica (Etapas 16.3 a 18.2)

- **Validação TLS estrita:** com `tls internal`, o Caddy gera uma CA local e grava o certificado público raiz em `/data/caddy/pki/authorities/local/root.crt`. A suíte `tests/teste_docker_linux.py` extrai apenas esse certificado público para uma pasta temporária (removida ao final, sem tocar na chave privada nem na confiança global do host) e valida cadeia e hostname com `ssl.CERT_REQUIRED` e `check_hostname = True`. Um servidor TLS efêmero isolado comprova diretamente no cliente Python a aceitação de `localhost`, a rejeição de CA não confiável e a rejeição por hostname incompatível (`ssl.SSLCertVerificationError`, `verify_code=62`).
- **Build preventivo de `dadosengenharia-etl:local` (commit `87029e0`):** comprovado na Etapa 18.2 em daemon Docker Linux limpo (`docker:29-dind`, zero imagens prévias). Com imagem ausente, o build preventivo rodou automaticamente em 25 s antes do teste TLS e concluiu a sessão de `300,0 s` (450 registros, 150 TXT, 0 erros); com imagem presente, o ID foi reutilizado sem rebuild (`55 s`); com falha simulada via mock, a suíte falhou explicitamente antes do teste TLS.
- **Sub-rede dinâmica:** a suíte escolhe uma sub-rede privada `/24` livre via IPAM do Docker (com sufixo único de sonda, retentativa em conflito, limpeza em `finally` e suporte a `DADOS_PROXY_SUBNET`), restringindo `ProxyReverso:RedesConfiaveis` ao bloco da homologação.

## 3. Consumo de recursos e resultados reais no Docker Linux

**Homologação mais recente (29/12/2026 · PR #21 `e0233fe` · CI #48):** confirmada na [execução pós-merge GitHub Actions #48](https://github.com/Weiderson/DadosEngenharia/actions/runs/52564197525) (**7 min 35 s** no total, incluindo sessão completa de 300 s em Linux, testes .NET/Angular/Python e SonarQube Cloud). Na medição local equivalente de `python tests/teste_docker_linux.py` com validação TLS estrita (CA do Caddy + teste isolado no cliente comprovando `verify_code=62` em hostname incompatível) e sub-rede dinâmica (`172.21.62.0/24`), a sessão real de `304,6 s` registrou **450 registros**, **150 arquivos TXT**, **49 HTTP 200** + **1 HTTP 304**, **0 erros HTTP**, trava HTTP `409`, timeout em `1,14 s`, SIGTERM em `0,59 s` (coletor) e `0,63 s` (ETL), retomada automática, persistência pós-restart, zero redes órfãs e consumo local de **167,57 MiB** em repouso e **205,84 MiB** em carga (volumes `dados_telemetria = 640 KiB` e `dados_chaves = 8 KiB`).

**Referência da Etapa 11.5 (28/12/2026 · `develop` / `782e5a0`):** após o hardening dos Dockerfiles (Etapa 10.1), acessibilidade (Etapa 10.2) e correções de CI/HTTPS (Etapas 11 a 11.3), a execução completa de `python tests/teste_docker_linux.py` confirmou sessão real de `303,8 s`, **450 registros**, **150 arquivos TXT**, **49 respostas HTTP 200** + **1 resposta HTTP 304**, **0 erros nas 50 leituras**, quatro containers saudáveis, retomada automática, persistência pós-reinicialização e amostras locais de **166,91 MiB** em repouso e **212,40 MiB** em carga (`web` 73,87 / 106,70 MiB, `coletor` 31,48 / 20,35 MiB, `etl` 41,27 / 59,98 MiB, `caddy` 20,29 / 25,37 MiB; volumes `dados_telemetria = 640 KiB` e `dados_chaves = 8 KiB`). Esses valores são amostras pontuais em Docker local; a capacidade da EC2 compartilhada segue pendente de medição. [Abrir relatório detalhado de 28/12/2026 →](2026-12-28-Homologacao-Docker-Linux.md)

**Referência histórica da Etapa 6 (24/12/2026):** medições iniciais coletadas com `python tests/teste_docker_linux.py` no projeto isolado `dadosengenharia_teste` (Docker Engine `29.9.3 / linux`, Compose `v5.7.1`, fuso `America/Sao_Paulo` / `UTC-0300`).

| Container | Imagem (MB) | RAM Repouso | CPU Repouso | PIDs Repouso | RAM Carga (300 s) | CPU Carga | PIDs Carga |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `web` (.NET 10 + Angular) | 334,3 MB | 35,78 MiB | 1,58% | 36 | 67,80 MiB | 0,29% | 34 |
| `coletor` (Python) | 496,9 MB* | 19,87 MiB | 0,08% | 16 | 20,60 MiB | 0,12% | 16 |
| `etl` (Python Polars/NumPy) | (compartilhada*) | 39,99 MiB | 0,08% | 19 | 60,00 MiB | 22,31% | 71 |
| `caddy` (proxy HTTPS) | 87,4 MB | 15,45 MiB | 6,65% | 16 | 17,45 MiB | 0,00% | 39 |
| **Total dos 4 containers** | **918,6 MB** | **111,09 MiB** | — | **87** | **165,85 MiB** | — | **160** |

*`coletor` e `etl` reutilizam a mesma imagem `dadosengenharia-etl:local` (496,9 MB no disco, sem duplicação). Disco após a sessão completa de 300 s (450 leituras / 150 TXT): `dados_telemetria = 640 KB`; `dados_chaves = 8,0 KB`.

- **Travas Linux cross-container (B-06 validado):** `fcntl.lockf(LOCK_EX | LOCK_NB, 1, 0, SEEK_SET)` no container `etl` bloqueou efetivamente `FileStream.Lock(0, 1)` no container `web` (retornando HTTP `409` na limpeza); timeout cross-container de 0,6 s disparou `TimeoutError` em `1,01 s`.
- **Encerramento seguro (`SIGTERM`) e retomada:** `stop coletor` em `0,36 s` e `stop etl` em `0,51 s` removeram imediatamente os heartbeats; falha isolada e falha simultânea preservaram o tempo restante (`298 s`, `296 s`, `294 s`) com retomada automática apenas quando ambos retornaram.
- **Sessão completa de 300 segundos reais:** duração medida `304,6 s`, **450 registros** (150 TXT processados), `49` leituras `200 OK` (gzip) + `1` `304 Not Modified`, **0 erros HTTP**, transição automática para `concluida` sem reinício indevido.
- **Persistência pós-restart:** após `docker compose restart web coletor etl caddy`, o mesmo cookie de sessão permaneceu autenticado (`dados_chaves` preservou `key-*.xml`) e todos os 450 registros/150 TXT permaneceram intactos.

## 4. Orientações para futura implantação na EC2 (ambiente compartilhado)

1. **Medição prévia na EC2:** antes de subir em produção, siga o [Guia 02](02-Capacidade-EC2.md) para medir RAM livre e swap na instância de destino. Em testes Linux locais, o stack completo registrou amostras entre ~111–167 MiB em repouso e ~166–212 MiB em carga de 5 min (valores locais pontuais que precisam ser revalidados sob carga real na EC2 compartilhada).
2. **Reaproveitar o Caddy existente na EC2:** se a EC2 já possuir um Caddy ocupando as portas públicas 80 e 443 para outras aplicações, não inicie o serviço `caddy` local deste Compose — conecte apenas o serviço `web` à rede externa do Caddy existente, configure `ProxyReverso__RedesConfiaveis__0` com a sub-rede real dessa rede e defina `AllowedHosts` com o domínio dedicado ao DadosEngenharia.
3. **CI, homologação Docker e proteções de branches ativos:** os workflows `.github/workflows/ci.yml` (homologação rápida `--pular-300s` em PRs e sessão completa de 300 s em `push` para `main`) e `.github/workflows/homologacao-completa.yml` (execução manual de 300 s reais) validam o stack Linux com limpeza automática (`if: always()`). As regras `Protecao-develop` e `Protecao-main` estão ativas no GitHub exigindo Pull Request, branch atualizada e `CI · Portão de Qualidade` ([Guia 03](03-GitHub-Actions.md)).
4. **Imagens via GHCR (etapa futura):** quando a publicação no GHCR for habilitada na próxima etapa, substitua o build local na EC2 por `docker compose -p dadosengenharia pull` + `docker compose -p dadosengenharia up -d --no-build`, registrando o digest da imagem anterior para reversão rápida.
5. **Reversão isolada:** em qualquer anomalia de recursos, execute apenas `docker compose -p dadosengenharia stop` (preservando os volumes `dados_telemetria` e `dados_chaves`) sem afetar os demais serviços da instância.
