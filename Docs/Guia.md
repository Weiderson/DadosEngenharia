[← Central de manuais](Manual/README.md) · [README principal](../README.md)

# Guia de Execução de Scripts no Windows

Soluções para políticas de execução do PowerShell (`ExecutionPolicy`) ao rodar os scripts locais em `Scripts_ETL/` e na raiz do repositório.

## Por que o Windows bloqueia arquivos `.ps1`?

O Windows possui duas camadas de proteção padrão contra scripts PowerShell:

- **Bloqueio no Terminal (`ExecutionPolicy`):** por padrão, o PowerShell impede a execução de arquivos `.ps1` localmente.
- **Bloqueio no Windows Explorer:** dar dois cliques em um `.ps1` abre o arquivo no editor em vez de executá-lo.

## 1. Execução padrão no Windows

A partir da raiz do repositório, os scripts locais iniciam os serviços em dois terminais:

```powershell
# Terminal 1 — API .NET e Painel Angular em loopback local
.\iniciar-app.ps1

# Terminal 2 — Coletor e processador ETL Python
.\Scripts_ETL\iniciar.ps1
```

## 2. Solução de problemas com `ExecutionPolicy`

Antes de liberar a execução de scripts `.ps1`, verifique sempre a procedência dos arquivos do repositório.

- **Em máquina pessoal:** para permitir scripts locais apenas para o seu usuário sem repetir parâmetros a cada execução, rode uma única vez:

```powershell
Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope CurrentUser
```

- **Em ambiente corporativo (GPO):** não tente contornar políticas administradas pela empresa. Caso a política corporativa impeça scripts PowerShell locais, utilize a execução via Docker Compose descrita no [Guia 04 · Docker e Deploy](Manual/04-Deploy.md).
- **Alternativa pontual sem alteração permanente (apenas em ambiente confiável):** se precisar testar uma única sessão sem alterar a política do usuário, informe `-Scope Process`:

```powershell
Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope Process
.\iniciar-app.ps1
```

## Comparativo de políticas do PowerShell

| Política | Comportamento | Uso indicado |
| --- | --- | --- |
| `RemoteSigned` | Libera scripts criados localmente; exige assinatura digital apenas para scripts baixados da internet. | **Ideal para desenvolvimento local** |
| `Unrestricted` | Libera todos os scripts locais e remotos sem restrição. | Apenas ambientes isolados de teste |
| `Restricted` | Bloqueia qualquer script `.ps1` (padrão de fábrica do Windows). | Para reverter a configuração |
