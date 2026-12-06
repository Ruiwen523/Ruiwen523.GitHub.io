#Requires -Version 7.0
[CmdletBinding()]
param()

class CacheCheckFailure : System.Exception {
    CacheCheckFailure([string]$message) : base($message) { }
}

$ErrorActionPreference = 'Stop'
$baseAddresses = @{ A = 'http://127.0.0.1:5133'; B = 'http://127.0.0.1:5134' }

function Stop-Test([string]$Message) {
    throw [CacheCheckFailure]::new($Message)
}

function Invoke-CacheApi {
    param(
        [string]$Node,
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Json
    )

    $httpMethod = [System.Net.Http.HttpMethod]::new($Method)
    $request = [System.Net.Http.HttpRequestMessage]::new($httpMethod, "$($baseAddresses[$Node])$Path")
    try {
        if ($Json) {
            $request.Content = [System.Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
        }

        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $data = $null
            if ($response.Content.Headers.ContentType.MediaType -match '[/+]json$') {
                $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $data = ConvertFrom-Json -InputObject $body
            }
            return [pscustomobject]@{ Status = [int]$response.StatusCode; Data = $data }
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Wait-Ready([string]$Node) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            if ((Invoke-CacheApi $Node '/healthz').Status -eq 200) {
                return
            }
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # A local API may still be starting.
        }
        Start-Sleep -Milliseconds 300
    } while ($timer.Elapsed.TotalSeconds -lt 45)

    Stop-Test "API $Node did not become healthy within 45 seconds."
}

function Confirm-Status($Response, [int]$ExpectedStatus, [string]$Label) {
    if ($Response.Status -ne $ExpectedStatus) {
        Stop-Test "$Label expected HTTP $ExpectedStatus, received HTTP $($Response.Status)."
    }
}

function Confirm-Product {
    param(
        [string]$Node,
        [int]$ProductId,
        [string]$Mode,
        [string]$Name,
        [int]$Version,
        [int]$SourceReads
    )

    $suffix = if ($Mode -eq 'hybrid') { '' } else { "/$Mode" }
    $label = "API $Node $Mode read for product $ProductId"
    $result = Invoke-CacheApi $Node "/products/$ProductId$suffix"
    Confirm-Status $result 200 $label

    $snapshot = $result.Data
    if ($snapshot.node -cne $Node -or $snapshot.readMode -cne $Mode -or
        $snapshot.product.id -ne $ProductId -or $snapshot.product.name -cne $Name -or
        $snapshot.product.version -ne $Version -or $snapshot.sourceReads -ne $SourceReads) {
        Stop-Test "$label did not return the expected node, product version, or source read count."
    }
}

function Wait-Until([Diagnostics.Stopwatch]$Clock, [int]$ElapsedMilliseconds) {
    $remaining = $ElapsedMilliseconds - $Clock.ElapsedMilliseconds
    if ($remaining -gt 0) {
        Start-Sleep -Milliseconds $remaining
    }
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(4)

$keyboardName = 'Mechanical Keyboard'
$updatedName = 'Mechanical Keyboard Rev 2'
$step = 'API readiness'
try {
    Wait-Ready A
    Wait-Ready B
    Write-Host 'PASS Ready: API A and B healthy'

    $step = 'cold and cached reads'
    Confirm-Product A 1 hybrid $keyboardName 1 1
    Confirm-Product A 1 hybrid $keyboardName 1 1
    Confirm-Product B 1 hybrid $keyboardName 1 0
    $localLifetime = [Diagnostics.Stopwatch]::StartNew()
    Write-Host 'PASS Cache layers: A cold source reads 1, A repeat 1, B first 0'

    $step = 'update visibility and SQL bypass'
    $updateJson = @{ name = $updatedName } | ConvertTo-Json -Compress
    $updated = Invoke-CacheApi A '/products/1' PATCH $updateJson
    Confirm-Status $updated 200 'Product update'
    if ($updated.Data.id -ne 1 -or $updated.Data.version -ne 2 -or $updated.Data.name -cne $updatedName) {
        Stop-Test 'Product update did not return version 2 with the updated name.'
    }
    Confirm-Product B 1 hybrid $keyboardName 1 0
    Confirm-Product B 1 fresh $updatedName 2 1
    Confirm-Product A 1 hybrid $updatedName 2 2
    Confirm-Product B 1 hybrid $keyboardName 1 1
    Write-Host 'PASS Update visibility: A v2, B cached v1, B fresh v2'

    $step = 'remote local expiration'
    Wait-Until $localLifetime 9150
    Confirm-Product B 1 hybrid $updatedName 2 1
    Write-Host 'PASS Local expiration: B converged to v2, source reads stayed 1'

    $step = 'absolute expiration'
    Confirm-Product A 2 hybrid 'Wireless Mouse' 1 1
    $absoluteLifetime = [Diagnostics.Stopwatch]::StartNew()
    Wait-Until $absoluteLifetime 4000
    Confirm-Product A 2 hybrid 'Wireless Mouse' 1 1
    Wait-Until $absoluteLifetime 6400
    Confirm-Product A 2 hybrid 'Wireless Mouse' 1 1
    Wait-Until $absoluteLifetime 9500
    Confirm-Product A 2 hybrid 'Wireless Mouse' 1 2
    Write-Host 'PASS Absolute expiration: active reads kept source reads 1, elapsed cap raised to 2'

    $step = 'Redis sliding expiration'
    Confirm-Product A 3 sliding 'USB-C Hub' 1 1
    $slidingLifetime = [Diagnostics.Stopwatch]::StartNew()
    Wait-Until $slidingLifetime 3000
    Confirm-Product B 3 sliding 'USB-C Hub' 1 0
    Wait-Until $slidingLifetime 6250
    Confirm-Product A 3 sliding 'USB-C Hub' 1 1
    Start-Sleep -Milliseconds 6500
    Confirm-Product B 3 sliding 'USB-C Hub' 1 1
    Write-Host 'PASS Redis sliding expiration: B hit refreshed A, idle B source reads 1'

    Write-Host 'PASS HybridCache flow verified'
} catch [CacheCheckFailure] {
    [Console]::Error.WriteLine("FAIL $($_.Exception.Message)")
    exit 1
} catch {
    [Console]::Error.WriteLine("FAIL Unexpected error during $step.")
    exit 1
} finally {
    $client.Dispose()
}
