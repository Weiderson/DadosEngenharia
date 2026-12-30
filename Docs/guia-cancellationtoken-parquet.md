[← Central de manuais](Manual/README.md)

# CancellationToken e Leitura Segura de Parquet

*Como o Kestrel monitora o socket TCP e por que o token atua na desserialização e não na abertura do `FileStream`.*

> **Documento histórico (nota técnica inicial):** o conceito de `CancellationToken` continua válido, mas a leitura atual na API evoluiu para leitura colunar com snapshot em memória e cache por versão em `RepositorioParquet`, servindo `GET /api/registrosparquet/painel` (e `GET /api/registrosparquet` para compatibilidade), com alvo planejado em Docker na EC2 em vez de Lightsail. Consulte [Guia 01 · Arquitetura](Manual/01-Arquitetura.md) e [Central de manuais](Manual/README.md).

## 1. O Fluxo do Socket TCP até o Código C#

Quando você declara `CancellationToken ct` em uma Action do Controller, o ASP.NET Core injeta automaticamente o `HttpContext.RequestAborted` ligado à conexão de rede do cliente:

```mermaid
flowchart TD
    A["1. Navegador (Cliente)<br/>Fecha a aba ou cancela a requisição HTTP"] --> B["2. Socket TCP (SO)<br/>Recebe pacote FIN / RST"]
    B --> C["3. Servidor Kestrel<br/>Dispara ct.IsCancellationRequested = true"]
    C --> D["4. ParquetSerializer<br/>Interrompe leitura do disco e libera CPU/RAM"]
```

## 2. Por que o Token vai no ParquetSerializer e não no FileStream?

| Etapa no Código | O que realmente faz | Recebe CancellationToken? |
| --- | --- | --- |
| `new FileStream(...)` | Apenas abre o ponteiro (*handle*) do arquivo no Windows/Linux. Leva microssegundos e não lê nenhum byte ainda. | **Não.** É apenas a abertura do descritor de arquivo. |
| `ParquetSerializer.DeserializeAsync(..., ct)` | Executa várias chamadas internas de `str.ReadAsync(..., ct)`, descompacta colunas e instancia os objetos na RAM. | **Sim.** É onde ocorre todo o trabalho pesado de I/O e CPU. |

## 3. Implementação Inicial (Referência Histórica · Lightsail)

Combina abertura compartilhada (`FileShare.ReadWrite | FileShare.Delete`) para não conflitar com o `os.replace()` do Python e cancelamento cooperativo via `CancellationToken`:

```csharp
[HttpGet]
public async Task<IActionResult> GetRegistros(CancellationToken ct)
{
    var origemArquivo = Path.Combine(_webHostEnvironment.ContentRootPath, "Dados", "dados_campo.parquet");

    if (!System.IO.File.Exists(origemArquivo))
    {
        return NotFound("Arquivo Parquet não encontrado.");
    }

    // Abre apenas o ponteiro permitindo que o Python substitua o arquivo simultaneamente
    await using var str = new FileStream(
        origemArquivo,
        FileMode.Open,
        FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete,
        bufferSize: 4096,
        useAsync: true
    );

    // Lê os blocos do disco e descompacta; interrompe imediatamente se o socket TCP cair
    var resultado = await ParquetSerializer.DeserializeAsync<RegistrosParquet>(str, cancellationToken: ct);
    return Ok(resultado.Data);
}
```
