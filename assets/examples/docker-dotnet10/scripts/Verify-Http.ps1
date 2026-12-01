[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5098',
    [string]$OutputFile = '',
    [switch]$RequireEmpty,
    [switch]$RecreateServices
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputFile) { $OutputFile = Join-Path $projectRoot '.local-results/http-verification.json' }
$OutputFile = [IO.Path]::GetFullPath($OutputFile)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputFile)) | Out-Null
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(15)
$responses = New-Object 'System.Collections.Generic.List[object]'
$ownedId = $null
$failure = $null
$passed = $false

function Request-Api([string]$Name, [string]$Method, [string]$Path, [int]$Expected, [string]$Body = '') {
    $request = New-Object System.Net.Http.HttpRequestMessage
    $request.Method = New-Object System.Net.Http.HttpMethod($Method)
    $request.RequestUri = [Uri]($BaseUrl.TrimEnd('/') + $Path)
    if ($Body) {
        $request.Content = New-Object System.Net.Http.StringContent($Body, [Text.Encoding]::UTF8, 'application/json')
    }
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $location = if ($response.Headers.Location) { $response.Headers.Location.ToString() } else { $null }
            $record = [pscustomobject]@{ name = $Name; method = $Method; path = $Path; status = [int]$response.StatusCode; expected = $Expected; location = $location; body = $text }
            $responses.Add($record)
            if ([int]$response.StatusCode -ne $Expected) { throw "$Name expected HTTP $Expected, received $([int]$response.StatusCode)." }
            return $record
        } finally { $response.Dispose() }
    } finally { $request.Dispose() }
}

function Wait-Ready {
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    do {
        try {
            $response = $client.GetAsync($BaseUrl.TrimEnd('/') + '/health/ready').GetAwaiter().GetResult()
            try { if ([int]$response.StatusCode -eq 200) { return } } finally { $response.Dispose() }
        } catch { }
        Start-Sleep -Milliseconds 500
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'API did not become ready within 90 seconds.'
}

try {
    Wait-Ready
    $null = Request-Api 'live' GET '/health/live' 200
    $null = Request-Api 'ready' GET '/health/ready' 200
    $initial = Request-Api 'list-before' GET '/todos' 200
    $parsedRows = ConvertFrom-Json -InputObject $initial.body
    $initialRows = @($parsedRows)
    if ($RequireEmpty -and $initialRows.Count -ne 0) { throw 'Expected an empty, newly initialized database.' }
    $null = Request-Api 'production-openapi-disabled' GET '/openapi/v1.json' 404
    $marker = 'Docker Todo ' + [Guid]::NewGuid().ToString('N') + ' ' + [char]0x6E2C + [char]0x8A66
    $body = @{ title = "  $marker  "; isCompleted = $false } | ConvertTo-Json -Compress
    $created = Request-Api 'create' POST '/todos' 201 $body
    $todo = $created.body | ConvertFrom-Json
    $ownedId = [int]$todo.id
    if ($todo.title -ne $marker -or $todo.isCompleted -ne $false -or $created.location -ne "/todos/$ownedId") {
        throw 'Created response failed trim, state or Location contract.'
    }
    $null = Request-Api 'get-created' GET "/todos/$ownedId" 200
    $updatedTitle = $marker + ' updated'
    $updatedBody = @{ title = $updatedTitle; isCompleted = $true } | ConvertTo-Json -Compress
    $null = Request-Api 'update' PUT "/todos/$ownedId" 204 $updatedBody
    $updated = (Request-Api 'get-updated' GET "/todos/$ownedId" 200).body | ConvertFrom-Json
    if ($updated.title -ne $updatedTitle -or $updated.isCompleted -ne $true) { throw 'Update was not persisted.' }
    $null = Request-Api 'empty-title' POST '/todos' 400 '{"title":"   ","isCompleted":false}'
    $longBody = @{ title = ('x' * 121); isCompleted = $false } | ConvertTo-Json -Compress
    $null = Request-Api 'long-title' POST '/todos' 400 $longBody
    $null = Request-Api 'malformed-json' POST '/todos' 400 '{"title":'
    if ($RecreateServices) {
        Push-Location $projectRoot
        try {
            & docker compose --project-name docker-dotnet10-workshop --file compose.yaml up -d --force-recreate db migrator api
            if ($LASTEXITCODE -ne 0) { throw 'Compose service recreation failed.' }
        } finally { Pop-Location }
        Wait-Ready
        $persisted = (Request-Api 'get-after-db-container-recreation' GET "/todos/$ownedId" 200).body | ConvertFrom-Json
        if ($persisted.title -ne $updatedTitle -or $persisted.isCompleted -ne $true) { throw 'Data was lost during recreation.' }
    }
    $null = Request-Api 'delete-own-todo' DELETE "/todos/$ownedId" 204
    $null = Request-Api 'get-deleted' GET "/todos/$ownedId" 404
    $null = Request-Api 'update-deleted' PUT "/todos/$ownedId" 404 $updatedBody
    $null = Request-Api 'delete-deleted' DELETE "/todos/$ownedId" 404
    $ownedId = $null
    $passed = $true
} catch {
    $failure = $_.Exception.Message
    throw
} finally {
    if ($null -ne $ownedId) {
        try { $null = Request-Api 'cleanup-own-todo' DELETE "/todos/$ownedId" 204 } catch { }
    }
    $report = [ordered]@{
        checkedAtUtc = [DateTime]::UtcNow.ToString('o'); baseUrl = $BaseUrl
        passed = $passed; error = $failure; initialRowCount = $initialRows.Count
        recreatedServices = [bool]$RecreateServices; responses = @($responses.ToArray())
        httpChecksPassed = @($responses | Where-Object { $_.status -eq $_.expected }).Count
        httpChecksTotal = $responses.Count
        note = 'Only the todo created by this script is updated/deleted. Existing rows are preserved.'
    }
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($OutputFile, ($report | ConvertTo-Json -Depth 8), $encoding)
    $client.Dispose()
    Write-Host ("HTTP checks passed {0}/{1}; overall passed: {2}" -f $report.httpChecksPassed, $report.httpChecksTotal, $passed)
    Write-Host "HTTP verification saved to $OutputFile"
}
