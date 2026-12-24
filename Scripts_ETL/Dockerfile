# syntax=docker/dockerfile:1

# Estágio 1: Instalação das dependências Python (Polars e NumPy) em virtualenv isolado
FROM python:3.13-slim AS builder
WORKDIR /build

RUN python -m venv /opt/venv
ENV PATH="/opt/venv/bin:$PATH"

COPY requirements.txt ./
RUN pip install --no-cache-dir --require-hashes --only-binary :all: -r requirements.txt

# Estágio 2: Imagem final Linux enxuta compartilhando o UID/GID 1654 com a API .NET
FROM python:3.13-slim AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd -g 1654 app \
    && useradd -u 1654 -g 1654 -m -s /usr/sbin/nologin app \
    && mkdir -p /var/dados_engenharia \
    && chown -R 1654:1654 /var/dados_engenharia \
    && chmod 770 /var/dados_engenharia

COPY --from=builder --chown=root:root /opt/venv /opt/venv
COPY --chown=root:root --chmod=0444 heartbeat.py coletor_dados.py processar_dados_campo.py sensores.json ./

ENV PATH="/opt/venv/bin:$PATH" \
    PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    TZ=America/Sao_Paulo \
    DADOS_FUSO_HORARIO=America/Sao_Paulo \
    DADOS_PASTA_BASE=/var/dados_engenharia

USER 1654:1654
STOPSIGNAL SIGTERM

CMD ["python", "-u", "processar_dados_campo.py"]
