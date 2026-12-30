# Política de Segurança — DadosEngenharia

## Controles de segurança implementados

O projeto adota defesa em profundidade na API ASP.NET Core, nos serviços Python e no stack Docker:

- **Autenticação por cookie seguro (`DadosEngenharia.Sessao`)**: `HttpOnly`, `SameSite=Strict`, expiração fixa configurável e `Secure` obrigatório em `Production`, sem mecanismo de bypass em `Development`.
- **Autorização baseada em perfis no backend**: `Visitante` (somente leitura) e `Operador` (controle e limpeza), aplicada via `[Authorize]` e `[Authorize(Roles = "Operador")]` independentemente do frontend Angular.
- **Armazenamento de credenciais fora do repositório**: senhas protegidas por hash `PBKDF2-HMAC-SHA512` com mínimo de **220.000 iterações** (OWASP), salt aleatório de 16 bytes, comparação em tempo constante (`FixedTimeEquals`) e equalização de tempo para usuários inexistentes/inválidos.
- **Proteção CSRF/XSRF nativa (token em memória):** `IAntiforgery` do ASP.NET Core com cookie `HttpOnly` (`DadosEngenharia.Antiforgery`) protegido por Data Protection e `ProvedorDadosSessaoCsrf` vinculando o token ao usuário, perfil e identificador único da sessão (`sid`). Nenhum cookie legível por JavaScript (`XSRF-TOKEN`) é emitido: o `RequestToken` trafega via JSON e permanece apenas em memória no Angular via `csrfInterceptor`.
- **Proteção contra força bruta**: `LimitadorTentativasLogin` por `(IP, usuário)` e por `IP` (HTTP `429` + `Retry-After`), com expiração de janela e teto de memória configurável (`MaxEntradasLimitadorLogin`).
- **Proteção contra cache compartilhado**: `Vary: Cookie` e `Cache-Control: private, no-store, no-cache, must-revalidate` em rotas de autenticação, controle e erros; `private, no-cache, must-revalidate` nas consultas com ETag.
- **Isolamento em containers Linux**: execução não-root (`UID/GID 1654`), chaves de Data Protection em volume privado separado (`dados_chaves`), `network_mode: none` para `coletor` e `etl`, API sem portas expostas no host e confiança restrita à sub-rede do proxy reverso Caddy (`ProxyReverso:RedesConfiaveis` e `AllowedHosts` *fail-closed*).

## Boas práticas ao configurar o ambiente

- **Nunca** salve senhas em texto puro, hashes reais ou arquivos `.env` / `.env.docker` / `appsettings.Local.json` no Git.
- Em desenvolvimento local, use `dotnet user-secrets` e gere hashes com `dotnet run --project DadosEngenharia.Server -- --gerar-hash`.
- Em Docker/produção, mantenha `.env.docker` fora do repositório (com `chmod 600`) e restrinja `AllowedHosts` ao domínio real.

## Como reportar uma vulnerabilidade

Caso identifique alguma falha de segurança neste repositório:

1. **Não** abra uma *issue* pública com detalhes exploráveis.
2. Utilize o recurso **Report a vulnerability** (GitHub Security Advisories) na aba **Security** deste repositório ou entre em contato diretamente pelo perfil profissional do autor ([GitHub](https://github.com/Weiderson) / [LinkedIn](https://www.linkedin.com/in/weiderson/)).
3. Inclua passos para reprodução, versão/commit afetado e impacto estimado.
