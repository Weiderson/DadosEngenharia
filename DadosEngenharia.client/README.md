# DadosEngenharia — Frontend Angular

Frontend em **Angular 22** (Signals, Chart.js tree-shaken, ícones Lucide e autenticação por cookie `HttpOnly` com token CSRF em memória via `csrfInterceptor`) que consome a API .NET 10 na mesma origem.

Para visão geral, arquitetura completa, execução via Docker Compose e configuração de credenciais, consulte o [README principal](../README.md) e a [Central de Manuais](../Docs/Manual/README.md).

## Comandos úteis

Execute a partir desta pasta (`DadosEngenharia.client/`):

```bash
# Instalar dependências reproduzíveis sem scripts de ciclo de vida
npm ci --ignore-scripts --no-audit --no-fund

# Executar os 38 testes unitários (Vitest) usando o CLI local
./node_modules/.bin/ng test --watch=false

# Compilar build de produção
./node_modules/.bin/ng build --configuration production

# Auditar vulnerabilidades npm
npm audit
```

Para executar o painel conectado à API local no Windows com proxy configurado (`src/proxy.conf.js`), utilize `.\iniciar-app.ps1` na raiz do repositório (`http://127.0.0.1:63905/#/entrar`) e inicie os serviços Python em um segundo terminal com `.\Scripts_ETL\iniciar.ps1`.
