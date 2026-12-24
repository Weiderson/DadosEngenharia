param(
    [Parameter(Mandatory, Position=0)]
    [ValidateSet('coletor','etl')][string]$Servico,
    [Parameter(Mandatory, Position=1)]
    [ValidateSet('parar','iniciar')][string]$Acao
)
$ErrorActionPreference = 'Stop'
$controle = Join-Path $PSScriptRoot '.controle'
$gerente = Join-Path $controle 'gerenciador'
if (!(Test-Path -LiteralPath $gerente) -or
    (([datetime]::UtcNow - (Get-Item -LiteralPath $gerente).LastWriteTimeUtc).TotalSeconds -gt 5)) {
    throw 'Gerenciador ausente. Reinicie Scripts_ETL\iniciar.ps1 antes do teste.'
}
$nome = $Servico.ToLowerInvariant()
$pausa = Join-Path $controle "$nome.parar"
$estado = Join-Path $controle "$nome.ativo"
if ($Acao -eq 'parar') {
    [IO.File]::WriteAllText($pausa, '')
} elseif (Test-Path -LiteralPath $pausa) {
    Remove-Item -LiteralPath $pausa
}
for ($i=0; $i -lt 60; $i++) {
    Start-Sleep -Milliseconds 250
    $confirmado = if ($Acao -eq 'iniciar') {
        (Test-Path -LiteralPath $estado) -and !(Test-Path -LiteralPath $pausa)
    } else {
        (Test-Path -LiteralPath (Join-Path $controle "$nome.parado")) -and (Test-Path -LiteralPath $pausa)
    }
    if ($confirmado) {
        Write-Host "$nome - $Acao confirmado. Confira o painel no proximo ciclo."
        return
    }
}
throw 'Sem confirmacao em 15 segundos. Confira o terminal dos servicos Python.'
