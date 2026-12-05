#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$orderAddress = 'http://127.0.0.1:5091'
$inventoryAddress = 'http://127.0.0.1:5092'

function Stop-Test([string]$Message) {
    [Console]::Error.WriteLine("FAIL $Message")
    exit 1
}

function New-RunId {
    return [Guid]::NewGuid().ToString('D')
}

function New-LabRequest {
    param(
        [string]$Address,
        [string]$Path,
        [string]$RunId,
        [string]$Method = 'GET',
        [string]$Json
    )

    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$Address$Path")
    if ($RunId) {
        [void]$request.Headers.TryAddWithoutValidation('X-Lab-Run', $RunId)
    }
    if ($Json) {
        $request.Content = [System.Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
    }
    return $request
}

function Invoke-LabRequest {
    param(
        [string]$Address,
        [string]$Path,
        [string]$RunId,
        [string]$Method = 'GET',
        [string]$Json
    )

    $request = New-LabRequest @PSBoundParameters
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $data = $null
            if ($response.Content.Headers.ContentType.MediaType -match '[/+]json$') {
                $jsonText = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $data = ConvertFrom-Json -InputObject $jsonText
            }
            return [pscustomobject]@{ Status = [int]$response.StatusCode; Data = $data }
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Wait-Healthy([string]$Address, [string]$Service) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $result = Invoke-LabRequest -Address $Address -Path '/healthz'
            if ($result.Status -eq 200) {
                return
            }
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # An API can be unreachable while Compose is starting.
        }
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt 25)

    Stop-Test "$Service did not become healthy within 25 seconds. Start the Compose lab first."
}

function Confirm-Response($Result, [int]$Status, [string]$Label, [string]$Code) {
    if ($Result.Status -ne $Status) {
        Stop-Test "$Label expected HTTP $Status, received HTTP $($Result.Status)."
    }
    if ($Code -and $Result.Data.code -cne $Code) {
        Stop-Test "$Label did not return the expected error code $Code."
    }
}

function Invoke-Stock([string]$Sku, [string]$RunId) {
    return Invoke-LabRequest -Address $orderAddress -Path "/orders/stock/$Sku" -RunId $RunId
}

function Get-Counters([string]$RunId) {
    $result = Invoke-LabRequest -Address $inventoryAddress -Path "/lab/attempts/$RunId"
    Confirm-Response $result 200 'Inventory counters'
    foreach ($name in 'attempts', 'aborted', 'reservations') {
        if ($null -eq $result.Data.$name) {
            Stop-Test 'Inventory did not return all expected counters.'
        }
    }
    return $result.Data
}

function Confirm-Counters($Counters, [string]$Label, [int]$Attempts, [int]$Aborted = 0, [int]$Reservations = 0) {
    if ($Counters.attempts -ne $Attempts -or $Counters.aborted -ne $Aborted -or $Counters.reservations -ne $Reservations) {
        Stop-Test "$Label did not match the expected inventory counts (attempts $Attempts, aborted $Aborted, reservations $Reservations)."
    }
}

function Test-CallerCancellation {
    $runId = New-RunId
    $request = New-LabRequest -Address $orderAddress -Path '/orders/stock/cancel' -RunId $runId
    $cancellation = [System.Threading.CancellationTokenSource]::new()
    try {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $operation = $client.SendAsync($request, $cancellation.Token)
        do {
            $counters = Get-Counters $runId
            if ($counters.attempts -ne 0 -or $operation.IsCompleted) {
                break
            }
            Start-Sleep -Milliseconds 40
        } while ($timer.ElapsedMilliseconds -lt 1600)

        if ($counters.attempts -ne 1 -or $operation.IsCompleted -or $timer.ElapsedMilliseconds -ge 1600) {
            Stop-Test 'Caller cancellation could not observe exactly one active Inventory request before the attempt timeout.'
        }

        $cancellation.Cancel()
        try {
            $response = $operation.GetAwaiter().GetResult()
            $response.Dispose()
            Stop-Test 'Caller cancellation unexpectedly produced an HTTP response.'
        } catch [System.OperationCanceledException] {
            if (-not $operation.IsCanceled) {
                Stop-Test 'The caller request did not finish in the canceled state.'
            }
        }

        $timer.Restart()
        do {
            $counters = Get-Counters $runId
            if ($counters.aborted -ne 0) {
                break
            }
            Start-Sleep -Milliseconds 50
        } while ($timer.Elapsed.TotalSeconds -lt 3)

        Confirm-Counters $counters 'Caller cancellation' 1 -Aborted 1
        Write-Host 'PASS Caller cancellation: no HTTP response, inventory attempts 1, aborted 1'
    } finally {
        $cancellation.Cancel()
        $cancellation.Dispose()
        $request.Dispose()
    }
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(8)

$step = 'service readiness'
try {
    Wait-Healthy $orderAddress 'Order API'
    Wait-Healthy $inventoryAddress 'Inventory API'

    $step = 'available stock'
    $runId = New-RunId
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $result = Invoke-Stock 'available' $runId
        # A previous smoke run may have left the circuit open.
        if ($result.Status -ne 503 -or $result.Data.code -cne 'circuit_open') {
            break
        }
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt 8)
    Confirm-Response $result 200 'Available stock'
    if ($result.Data.sku -cne 'available' -or $result.Data.available -ne $true -or $result.Data.quantity -ne 8) {
        Stop-Test 'Available stock returned an unexpected stock record.'
    }
    Confirm-Counters (Get-Counters $runId) 'Available stock' 1
    Write-Host 'PASS Available stock: HTTP 200, inventory attempts 1'

    $step = 'missing stock'
    $runId = New-RunId
    Confirm-Response (Invoke-Stock 'missing' $runId) 404 'Missing stock' 'stock_not_found'
    Confirm-Counters (Get-Counters $runId) 'Missing stock' 1
    Write-Host 'PASS Missing stock: HTTP 404, inventory attempts 1'

    $step = 'transient stock failure'
    $runId = New-RunId
    Confirm-Response (Invoke-Stock 'recover' $runId) 200 'Recovering stock'
    Confirm-Counters (Get-Counters $runId) 'Recovering stock' 2
    Write-Host 'PASS Transient stock failure recovered: HTTP 200, inventory attempts 2'

    $step = 'reservation after an upstream error'
    $runId = New-RunId
    $reservation = Invoke-LabRequest -Address $orderAddress -Path '/orders/reservations' -RunId $runId -Method POST -Json '{"sku":"available","quantity":1}'
    Confirm-Response $reservation 503 'Reservation' 'upstream_unavailable'
    Confirm-Counters (Get-Counters $runId) 'Reservation' 1 -Reservations 1
    Write-Host 'PASS Reservation failure: HTTP 503, inventory attempts 1, side effects 1'

    $step = 'attempt timeout'
    $runId = New-RunId
    Confirm-Response (Invoke-Stock 'slow' $runId) 504 'Slow stock' 'upstream_timeout'
    $counters = Get-Counters $runId
    if ($counters.attempts -ne 2) {
        Stop-Test 'Slow stock did not produce the expected two inventory attempts.'
    }
    Write-Host 'PASS Attempt timeout: HTTP 504, inventory attempts 2'

    $step = 'caller cancellation'
    Test-CallerCancellation

    $step = 'open circuit'
    # Let the six-second sample window elapse before tracking persistent failures.
    Start-Sleep -Seconds 7
    $runId = New-RunId
    Confirm-Response (Invoke-Stock 'down' $runId) 503 'First unavailable stock request' 'upstream_unavailable'
    Confirm-Counters (Get-Counters $runId) 'First unavailable stock request' 2
    Confirm-Response (Invoke-Stock 'down' $runId) 503 'Second unavailable stock request' 'upstream_unavailable'
    Confirm-Counters (Get-Counters $runId) 'Second unavailable stock request' 4
    Write-Host 'PASS Persistent upstream failure: HTTP 503 / 503, inventory attempts 4'

    Confirm-Response (Invoke-Stock 'down' $runId) 503 'Open circuit' 'circuit_open'
    Confirm-Counters (Get-Counters $runId) 'Open circuit' 4
    Write-Host 'PASS Open circuit: HTTP 503 (circuit_open), inventory attempts unchanged at 4'
    Write-Host 'PASS HttpClient flow verified'
} catch {
    Stop-Test "Unexpected error during $step."
} finally {
    $client.Dispose()
}
