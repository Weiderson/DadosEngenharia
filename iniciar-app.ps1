# Execute na raiz: .\iniciar-app.ps1
param(
    [ValidateRange(1024,65535)][int]$PortaApi = 5002,
    [ValidateRange(1024,65535)][int]$PortaApp = 63905,
    [switch]$SemRestaurar
)
$ErrorActionPreference = 'Stop'
$server = Join-Path $PSScriptRoot 'DadosEngenharia.Server'
$client = Join-Path $PSScriptRoot 'DadosEngenharia.client'
foreach ($cmd in 'dotnet.exe','node.exe','npm.cmd') {
    if (-not (Get-Command $cmd -ErrorAction SilentlyContinue)) {
        throw "Falta $cmd. Instale o SDK .NET 10 e o Node.js com npm."
    }
}
if ($PortaApi -eq $PortaApp) { throw 'Use portas diferentes para API e painel.' }
$ports = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port
foreach ($port in $PortaApi,$PortaApp) {
    if ($ports -contains $port) { throw "Porta $port ocupada. Verifique se o projeto ja esta aberto." }
}
$cli = 'node_modules/@angular/cli/bin/ng.js'
if (-not (Test-Path (Join-Path $client $cli))) {
    Push-Location $client
    try {
        npm.cmd ci
        if ($LASTEXITCODE -ne 0) { throw 'Falha no npm ci.' }
    } finally { Pop-Location }
}
$build = @('build',"$server\DadosEngenharia.Server.csproj",'-p:ApiOnly=true','-o',"$server\bin\LocalPS")
if ($SemRestaurar) { $build += '--no-restore' }
dotnet.exe @build
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar a API.' }

# Os processos filhos herdam a configuracao. O terminal recupera os valores originais ao sair.
$settings = @{
    ASPNETCORE_URLS = "http://127.0.0.1:$PortaApi"
    ASPNETCORE_ENVIRONMENT = 'Development'
    DOTNET_ENVIRONMENT = 'Development'
    # Somente nesta sessao HTTP de loopback. Nao herdar portas de outro perfil.
    ASPNETCORE_HTTPS_PORT = $null
    ASPNETCORE_HTTPS_PORTS = $null
    DOTNET_HTTPS_PORT = $null
    DOTNET_HTTPS_PORTS = $null
    HTTPS_PORT = $null
    HTTPS_PORTS = $null
    ANCM_HTTPS_PORT = $null
    ASPNETCORE_HOSTINGSTARTUPASSEMBLIES = $null
    Dados__PastaBase = if ($env:DADOS_PASTA_BASE) { [IO.Path]::GetFullPath($env:DADOS_PASTA_BASE) } else { "$server\Dados" }
}
$old = @{}
$children = @()
try {
    foreach ($key in $settings.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    $children += Start-Process dotnet.exe -WorkingDirectory $server -ArgumentList 'bin/LocalPS/DadosEngenharia.Server.dll --Logging:EventLog:LogLevel:Default=None' -NoNewWindow -PassThru
    $children += Start-Process node.exe -WorkingDirectory $client -ArgumentList "$cli serve --host 127.0.0.1 --port $PortaApp --ssl=false" -NoNewWindow -PassThru
    Write-Host "API: $env:ASPNETCORE_URLS | Painel: http://127.0.0.1:$PortaApp"
    Write-Host 'Aguarde o Angular compilar. Ctrl+C encerra o painel e a API.'
    while ($true) {
        foreach ($child in $children) {
            if ($child.HasExited) { throw "Um dos servicos encerrou (codigo $($child.ExitCode)). Consulte as mensagens acima." }
        }
        Start-Sleep -Seconds 1
    }
} finally {
    foreach ($child in $children) {
        if (-not $child.HasExited) { $child.Kill() }
    }
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}
