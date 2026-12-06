[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5098',
    [ValidatePattern('^[a-z0-9][a-z0-9_-]*$')][string]$ProjectName = 'docker-dotnet10-workshop',
    [string]$OutputFile = '',
    [ValidateRange(5, 300)][int]$ReadyTimeoutSeconds = 90
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputFile) { $OutputFile = Join-Path $projectRoot '.local-results/persistence-verification.json' }
$OutputFile = [IO.Path]::GetFullPath($OutputFile)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputFile)) | Out-Null
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(5)
$responses = New-Object 'System.Collections.Generic.List[object]'
$operations = New-Object 'System.Collections.Generic.List[object]'
$ownedId = $null
$passed = $false
$failure = $null

function Request-Api([string]$Name, [string]$Method, [string]$Path, [int]$Expected, [string]$Body = '') {
    $request = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Method)), ($BaseUrl.TrimEnd('/') + $Path))
    if ($Body) { $request.Content = New-Object System.Net.Http.StringContent($Body, [Text.Encoding]::UTF8, 'application/json') }
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $responses.Add([pscustomobject]@{ name = $Name; method = $Method; path = $Path; expected = $Expected; status = [int]$response.StatusCode; body = $text })
            if ([int]$response.StatusCode -ne $Expected) { throw "$Name returned $([int]$response.StatusCode), expected $Expected" }
            return $text
        } finally { $response.Dispose() }
    } finally { $request.Dispose() }
}
function Wait-Ready {
    $deadline = [DateTime]::UtcNow.AddSeconds($ReadyTimeoutSeconds)
    do {
        try { $null = Request-Api 'readiness' GET '/health/ready' 200; return } catch { }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Readiness deadline exceeded.'
}
function Run-Compose([string[]]$Arguments) {
    Push-Location $projectRoot
    try {
        & docker compose --project-name $ProjectName --file compose.yaml @Arguments
        $code = $LASTEXITCODE
        $operations.Add([pscustomobject]@{ arguments = $Arguments; exitCode = $code })
        if ($code -ne 0) { throw "docker compose failed with exit code $code" }
    } finally { Pop-Location }
}
try {
    Wait-Ready
    $marker = 'Persistence ' + [Guid]::NewGuid().ToString('N')
    $body = @{ title = $marker; isCompleted = $false } | ConvertTo-Json -Compress
    $created = (Request-Api 'create-sentinel' POST '/todos' 201 $body) | ConvertFrom-Json
    $ownedId = [int]$created.id
    Run-Compose -Arguments @('up', '-d', '--force-recreate', 'db', 'migrator', 'api')
    Wait-Ready
    $afterRecreate = (Request-Api 'after-force-recreate' GET "/todos/$ownedId" 200) | ConvertFrom-Json
    if ($afterRecreate.title -ne $marker) { throw 'Sentinel differs after container recreation.' }
    # No -v/--volumes: explicitly preserve the named database volume.
    Run-Compose -Arguments @('down')
    Run-Compose -Arguments @('up', '-d')
    Wait-Ready
    $afterDownUp = (Request-Api 'after-down-up' GET "/todos/$ownedId" 200) | ConvertFrom-Json
    if ($afterDownUp.title -ne $marker) { throw 'Sentinel differs after down/up.' }
    $null = Request-Api 'delete-own-sentinel' DELETE "/todos/$ownedId" 204
    $ownedId = $null
    $passed = $true
} catch { $failure = $_.Exception.Message; throw }
finally {
    if ($null -ne $ownedId) { try { $null = Request-Api 'cleanup-own-sentinel' DELETE "/todos/$ownedId" 204 } catch { } }
    $report = [ordered]@{
        checkedAtUtc = [DateTime]::UtcNow.ToString('o'); passed = $passed; error = $failure
        project = $ProjectName; namedVolumeDeleted = $false
        operations = @($operations.ToArray()); responses = @($responses.ToArray())
        note = 'Recreated only the selected Compose project; down was run without -v. Only own sentinel is deleted.'
    }
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($OutputFile, ($report | ConvertTo-Json -Depth 8), $encoding)
    $client.Dispose()
    Write-Host "Persistence verification passed: $passed; report: $OutputFile"
}
