[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$secretDirectory = Join-Path $projectRoot '.local-secrets'
$secretFile = Join-Path $secretDirectory 'db-password.txt'
New-Item -ItemType Directory -Path $secretDirectory -Force | Out-Null
if (-not (Test-Path -LiteralPath $secretFile)) {
    $bytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($secretFile, ('Aa9!' + [Convert]::ToBase64String($bytes)), $encoding)
    Write-Host 'Created ignored local database secret; value is not printed.'
} else {
    Write-Host 'Existing local database secret preserved.'
}
$environmentFile = Join-Path $projectRoot '.env'
if (-not (Test-Path -LiteralPath $environmentFile)) {
    Copy-Item -LiteralPath (Join-Path $projectRoot '.env.example') -Destination $environmentFile
    Write-Host 'Created ignored .env from .env.example.'
}
Write-Host 'Next: docker compose up -d --build'
Write-Host 'SQL Server uses the initial password only when it creates the database volume.'
