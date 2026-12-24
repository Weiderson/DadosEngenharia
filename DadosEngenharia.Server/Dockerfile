# syntax=docker/dockerfile:1

# Estágio 1: Compilação do frontend Angular em produção
FROM node:24-alpine AS angular-build
WORKDIR /src/client

COPY DadosEngenharia.client/package.json DadosEngenharia.client/package-lock.json ./
RUN npm ci --ignore-scripts --no-audit --no-fund

COPY DadosEngenharia.client/ ./
RUN ./node_modules/.bin/ng build --configuration production

# Estágio 2: Publicação da API .NET 10 com o bundle Angular em wwwroot
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet-build
WORKDIR /src

COPY DadosEngenharia.Server/DadosEngenharia.Server.csproj DadosEngenharia.Server/
RUN dotnet restore DadosEngenharia.Server/DadosEngenharia.Server.csproj -p:ApiOnly=true

COPY DadosEngenharia.Server/ DadosEngenharia.Server/
COPY --from=angular-build /src/client/dist/dadosengenharia.client/browser/ DadosEngenharia.Server/wwwroot/

RUN dotnet publish DadosEngenharia.Server/DadosEngenharia.Server.csproj \
    -c Release \
    -p:ApiOnly=true \
    --no-restore \
    -o /app/publish

# Estágio 3: Imagem final Linux enxuta (sem Node.js, sem SDK .NET, sem curl/wget)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/dados_engenharia /var/dados_engenharia_chaves \
    && chown -R 1654:1654 /var/dados_engenharia /var/dados_engenharia_chaves \
    && chmod 770 /var/dados_engenharia \
    && chmod 700 /var/dados_engenharia_chaves

ENV TZ=America/Sao_Paulo \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    Dados__PastaBase=/var/dados_engenharia \
    Seguranca__PastaChavesDataProtection=/var/dados_engenharia_chaves

COPY --from=dotnet-build --chown=root:root /app/publish/ ./
RUN chmod -R u=rwX,go=rX /app

USER 1654:1654
EXPOSE 8080
STOPSIGNAL SIGTERM

HEALTHCHECK --interval=10s --timeout=4s --start-period=15s --retries=3 \
    CMD ["dotnet", "/app/DadosEngenharia.Server.dll", "--healthcheck", "http://127.0.0.1:8080/healthz"]

ENTRYPOINT ["dotnet", "/app/DadosEngenharia.Server.dll"]
