# DadosEngenharia — Frontend Angular

Frontend em **Angular 22** (Signals, Chart.js tree-shaken, ícones Lucide e autenticação por cookie + XSRF) que consome a API .NET 10 na mesma origem.

Para visão geral, arquitetura completa, execução via Docker Compose e configuração de credenciais, consulte o [README principal](../README.md).

## Comandos úteis

Execute a partir desta pasta (`DadosEngenharia.client/`):

```bash
# Instalar dependências reproduzíveis
npm ci

# Executar os 26 testes unitários (Vitest)
npx ng test --watch=false

# Compilar build de produção
npx ng build --configuration production

# Auditar vulnerabilidades npm
npm audit
```

Para executar o painel conectado à API local no Windows com proxy configurado (`src/proxy.conf.js`), utilize `.\iniciar-app.ps1` na raiz do repositório (`http://127.0.0.1:63905`).
