param([switch]$UsarPythonLocal)
$ErrorActionPreference = 'Stop'
if ($UsarPythonLocal) {
    python.exe -c "import numpy, polars"
    if ($LASTEXITCODE -ne 0) { throw 'Use o modo padrao para instalar numpy e polars.' }
    python.exe -u "$PSScriptRoot\rodar_teste_local.py"
    if ($LASTEXITCODE -ne 0) { throw 'O gerenciador Python terminou com erro.' }
    return
}
$python = Join-Path $PSScriptRoot '.venv\Scripts\python.exe'
if (-not (Test-Path -LiteralPath $python)) {
    if (Get-Command py.exe -ErrorAction SilentlyContinue) {
        py.exe -3 -m venv "$PSScriptRoot\.venv"
    } elseif (Get-Command python.exe -ErrorAction SilentlyContinue) {
        python.exe -m venv "$PSScriptRoot\.venv"
    } else {
        throw 'Instale o Python 3 com pip e abra um novo PowerShell.'
    }
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar o ambiente Python .venv.' }
}
& $python -m pip install --disable-pip-version-check -r "$PSScriptRoot\requirements.txt"
if ($LASTEXITCODE -ne 0) { throw 'Falha ao preparar as dependencias Python. Confira a conexao e a versao do Python.' }
& $python -u "$PSScriptRoot\rodar_teste_local.py"
if ($LASTEXITCODE -ne 0) { throw 'O gerenciador dos servicos Python terminou com erro.' }
