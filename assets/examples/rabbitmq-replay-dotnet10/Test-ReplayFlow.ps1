#Requires -Version 7.0
[CmdletBinding()]
param()

class ReplayCheckFailure : System.Exception {
    ReplayCheckFailure([string]$message) : base($message) { }
}

$ErrorActionPreference = 'Stop'
$addressA = 'http://127.0.0.1:5121'
$addressB = 'http://127.0.0.1:5122'

function Stop-Test([string]$Message) {
    throw [ReplayCheckFailure]::new($Message)
}

function New-ApiRequest {
    param(
        [string]$Path,
        [string]$Address = $addressA,
        [string]$Method = 'GET',
        [string]$Json,
        [string]$IdempotencyKey
    )

    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$Address$Path")
    if ($Json) {
        $request.Content = [System.Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
    }
    if ($IdempotencyKey) {
        [void]$request.Headers.TryAddWithoutValidation('Idempotency-Key', $IdempotencyKey)
    }
    return $request
}

function Read-ApiResponse($Response) {
    $data = $null
    if ($Response.Content.Headers.ContentType.MediaType -match '[/+]json$') {
        $text = $Response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $data = ConvertFrom-Json -InputObject $text
    }
    return [pscustomobject]@{ Status = [int]$Response.StatusCode; Data = $data }
}

function Invoke-ReplayApi {
    param(
        [string]$Path,
        [string]$Address = $addressA,
        [string]$Method = 'GET',
        [string]$Json,
        [string]$IdempotencyKey
    )

    $request = New-ApiRequest @PSBoundParameters
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            return Read-ApiResponse $response
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Invoke-ConcurrentApi($RequestA, $RequestB) {
    $taskA = $null
    $taskB = $null
    try {
        # Start both requests before waiting for either response.
        $taskA = $client.SendAsync($RequestA)
        $taskB = $client.SendAsync($RequestB)
        $tasks = [System.Threading.Tasks.Task[]]@($taskA, $taskB)
        [void][System.Threading.Tasks.Task]::WhenAll($tasks).GetAwaiter().GetResult()
        return [pscustomobject]@{ A = Read-ApiResponse $taskA.Result; B = Read-ApiResponse $taskB.Result }
    } finally {
        foreach ($task in @($taskA, $taskB)) {
            if ($task -and $task.Status -eq 'RanToCompletion') {
                $task.Result.Dispose()
            }
        }
        $RequestA.Dispose()
        $RequestB.Dispose()
    }
}

function Invoke-Compose([string[]]$Arguments, [int]$TimeoutSeconds = 30) {
    $startInfo = [Diagnostics.ProcessStartInfo]::new('docker')
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('compose', '--profile', 'multi') + $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $process.BeginOutputReadLine()
        $process.BeginErrorReadLine()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            Stop-Test "Docker Compose did not finish within $TimeoutSeconds seconds."
        }
        if ($process.ExitCode -ne 0) {
            Stop-Test "Docker Compose exited with code $($process.ExitCode)."
        }
    } finally {
        $process.Dispose()
    }
}

function Confirm-Http($Result, [int]$Status, [string]$Label) {
    if ($Result.Status -ne $Status) {
        Stop-Test "$Label expected HTTP $Status, received HTTP $($Result.Status)."
    }
}

function Wait-OrderApi([string]$Address, [string]$Instance) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $result = Invoke-ReplayApi -Address $Address -Path '/healthz'
            if ($result.Status -eq 200) {
                return
            }
            Confirm-Http $result 503 "API $Instance readiness"
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # The API can be unreachable during Compose startup.
        }
        Start-Sleep -Milliseconds 350
    } while ($timer.Elapsed.TotalSeconds -lt 60)

    Stop-Test "API $Instance did not become ready within 60 seconds."
}

function Confirm-OrderIds($Order) {
    $orderId = [Guid]::Empty
    $eventId = [Guid]::Empty
    if (-not [Guid]::TryParseExact($Order.orderId, 'D', [ref]$orderId) -or
        -not [Guid]::TryParseExact($Order.eventId, 'D', [ref]$eventId) -or
        $orderId -eq [Guid]::Empty -or $eventId -eq [Guid]::Empty) {
        Stop-Test 'Order response did not return the expected identifiers.'
    }
}

function New-TestOrder([string]$Scenario) {
    $json = @{ scenario = $Scenario } | ConvertTo-Json -Compress
    $key = [Guid]::NewGuid().ToString('N')
    $result = Invoke-ReplayApi -Path '/orders' -Method POST -Json $json -IdempotencyKey $key
    Confirm-Http $result 201 'Order creation'
    Confirm-OrderIds $result.Data
    return $result.Data
}

function Get-OrderSnapshot($Order) {
    $result = Invoke-ReplayApi "/orders/$($Order.orderId)"
    Confirm-Http $result 200 'Order status'
    $state = $result.Data
    if ($state.orderId -ne $Order.orderId -or $state.eventId -ne $Order.eventId -or
        $state.outboxStatus -cnotin 'Pending', 'Sent' -or $state.templateReady -isnot [bool]) {
        Stop-Test 'Order status did not match the original order and event or return the expected state.'
    }
    foreach ($name in 'publishClaims', 'deliveries', 'notifications', 'deadLetters', 'replayDispatches') {
        if ($null -eq $state.$name -or $state.$name -lt 0) {
            Stop-Test 'Order status did not return all expected counters.'
        }
    }
    return $state
}

function Wait-OrderState {
    param(
        $Order,
        [string]$Label,
        [scriptblock]$Match,
        [int]$NotificationLimit = 1,
        [int]$StableMilliseconds = 0
    )

    $timer = [Diagnostics.Stopwatch]::StartNew()
    $stableSince = $null
    do {
        $state = Get-OrderSnapshot $Order
        if ($state.notifications -gt $NotificationLimit) {
            Stop-Test "$Label exceeded the expected notification count."
        }
        if (& $Match $state) {
            if ($null -eq $stableSince) {
                $stableSince = $timer.ElapsedMilliseconds
            }
            if ($timer.ElapsedMilliseconds - $stableSince -ge $StableMilliseconds) {
                return $state
            }
        } else {
            $stableSince = $null
        }
        Start-Sleep -Milliseconds 175
    } while ($timer.Elapsed.TotalSeconds -lt 45)

    Stop-Test "$Label did not reach the expected state within 45 seconds."
}

function New-ArchivedOrder {
    $order = New-TestOrder 'missing-template'
    $archived = Wait-OrderState $order 'Archive' -NotificationLimit 0 -Match {
        param($state)
        $state.deadLetters -ge 1 -and $state.outboxStatus -ceq 'Sent'
    }
    if ($archived.templateReady -or $archived.deadLetters -ne 1 -or $archived.deliveries -ne 1 -or
        $archived.failureReason -cne 'template_missing' -or $archived.replayDispatches -ne 0) {
        Stop-Test 'Missing-template order did not produce exactly one expected archive entry.'
    }
    return $order
}

function Repair-Order($Order) {
    $result = Invoke-ReplayApi -Path "/ops/orders/$($Order.orderId)/repair" -Method POST
    Confirm-Http $result 204 'Repair'
}

function Confirm-ReplayAcceptance($Result, [string]$ReplayId) {
    Confirm-Http $Result 202 'Replay acceptance'
    $acceptedId = [Guid]::Empty
    if (-not [Guid]::TryParseExact($Result.Data.replayId, 'D', [ref]$acceptedId) -or
        $acceptedId -eq [Guid]::Empty -or ($ReplayId -and $Result.Data.replayId -ne $ReplayId) -or
        $Result.Data.created -isnot [bool]) {
        Stop-Test 'Replay acceptance did not return the expected identifier and creation flag.'
    }
}

function Confirm-ReplayOutcome($Order) {
    $state = Wait-OrderState $Order 'Replay' -Match {
        param($state)
        $state.replayStatus -ceq 'Sent' -and $state.notifications -eq 1 -and $state.deliveries -ge 2
    }
    if (-not $state.templateReady -or $state.replayDispatches -ne 1 -or $state.deliveries -ne 2 -or $state.deadLetters -ne 1) {
        Stop-Test 'Replay did not retain one archive entry, one replay dispatch, and two total deliveries.'
    }
}

function Test-OrderIdempotency {
    $key = [Guid]::NewGuid().ToString('N')
    $body = '{"scenario":"normal"}'
    $requestA = New-ApiRequest -Address $addressA -Path '/orders' -Method POST -Json $body -IdempotencyKey $key
    $requestB = New-ApiRequest -Address $addressB -Path '/orders' -Method POST -Json $body -IdempotencyKey $key
    $pair = Invoke-ConcurrentApi $requestA $requestB
    $statuses = @($pair.A.Status, $pair.B.Status | Sort-Object)
    if (($statuses -join ',') -ne '200,201') {
        Stop-Test 'Concurrent order requests did not return one HTTP 201 and one HTTP 200.'
    }
    Confirm-OrderIds $pair.A.Data
    Confirm-OrderIds $pair.B.Data
    if ($pair.A.Data.orderId -ne $pair.B.Data.orderId -or $pair.A.Data.eventId -ne $pair.B.Data.eventId) {
        Stop-Test 'Concurrent requests for the same order did not return the same order and event.'
    }
    $conflict = Invoke-ReplayApi -Address $addressB -Path '/orders' -Method POST -Json '{"scenario":"missing-template"}' -IdempotencyKey $key
    Confirm-Http $conflict 409 'Order key with changed payload'
    $state = Wait-OrderState $pair.A.Data 'Idempotent order' -StableMilliseconds 750 -Match {
        param($state)
        $state.outboxStatus -ceq 'Sent' -and $state.notifications -eq 1
    }
    if ($state.deliveries -ne 1) {
        Stop-Test 'Idempotent order did not produce exactly one delivery.'
    }
    Write-Host 'PASS Cross-AP order idempotency: HTTP 201 / 200, one order and event, changed payload HTTP 409'
}

if ([string]::IsNullOrWhiteSpace($env:MSSQL_SA_PASSWORD) -or [string]::IsNullOrWhiteSpace($env:RABBITMQ_PASSWORD)) {
    [Console]::Error.WriteLine('FAIL Set MSSQL_SA_PASSWORD and RABBITMQ_PASSWORD in the Compose test shell.')
    exit 1
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(8)

$step = 'API A readiness'
$restoreOutbox = $false
$restoreConsumers = $false
$restorationFailed = $false
$failure = $null
try {
    Wait-OrderApi $addressA A

    $step = 'archive missing template'
    $order = New-ArchivedOrder
    Write-Host 'PASS Missing template: dead letters 1, notifications 0'

    $step = 'repair and replay'
    $replayId = [Guid]::NewGuid().ToString('D')
    $json = @{ replayId = $replayId } | ConvertTo-Json -Compress
    $path = "/ops/dead-letters/$($order.eventId)/replays"
    $blocked = Invoke-ReplayApi -Path $path -Method POST -Json $json
    Confirm-Http $blocked 409 'Replay before repair'
    if ($blocked.Data.code -cne 'template_missing') {
        Stop-Test 'Replay before repair did not identify the missing template.'
    }
    Repair-Order $order
    $accepted = Invoke-ReplayApi -Path $path -Method POST -Json $json
    Confirm-ReplayAcceptance $accepted $replayId
    if (-not $accepted.Data.created) {
        Stop-Test 'The single replay request did not create a replay dispatch.'
    }
    Confirm-ReplayOutcome $order
    Write-Host 'PASS Repair and replay: dispatches 1, deliveries 2, notifications 1'

    $step = 'start multi-instance profile'
    Invoke-Compose @('up', '-d', '--build', '--wait', '--wait-timeout', '90') -TimeoutSeconds 120
    Wait-OrderApi $addressA A
    Wait-OrderApi $addressB B

    $step = 'cross-AP order idempotency'
    Test-OrderIdempotency

    $step = 'concurrent replay requests'
    $order = New-ArchivedOrder
    Repair-Order $order
    $replayIdA = [Guid]::NewGuid().ToString('D')
    $replayIdB = [Guid]::NewGuid().ToString('D')
    $jsonA = @{ replayId = $replayIdA } | ConvertTo-Json -Compress
    $jsonB = @{ replayId = $replayIdB } | ConvertTo-Json -Compress
    $path = "/ops/dead-letters/$($order.eventId)/replays"
    $requestA = New-ApiRequest -Address $addressA -Path $path -Method POST -Json $jsonA
    $requestB = New-ApiRequest -Address $addressB -Path $path -Method POST -Json $jsonB
    $pair = Invoke-ConcurrentApi $requestA $requestB
    Confirm-ReplayAcceptance $pair.A
    Confirm-ReplayAcceptance $pair.B
    if ($pair.A.Data.created -eq $pair.B.Data.created) {
        Stop-Test 'Concurrent replay requests did not create exactly one replay dispatch.'
    }
    $canonicalId = if ($pair.A.Data.created) { $replayIdA } else { $replayIdB }
    if ($pair.A.Data.replayId -ne $canonicalId -or $pair.B.Data.replayId -ne $canonicalId) {
        Stop-Test 'Both replay requests did not identify the same winning dispatch.'
    }
    $repeatJson = @{ replayId = $canonicalId } | ConvertTo-Json -Compress
    $repeat = Invoke-ReplayApi -Address $addressB -Path $path -Method POST -Json $repeatJson
    Confirm-ReplayAcceptance $repeat $canonicalId
    if ($repeat.Data.created) {
        Stop-Test 'The repeated replay identifier created another dispatch.'
    }
    Write-Host 'PASS Cross-AP replay acceptance: HTTP 202 / 202, created 1'
    Confirm-ReplayOutcome $order
    Write-Host 'PASS Cross-AP replay result: dispatches 1, deliveries 2, notifications 1'

    $step = 'publisher confirmation gap'
    $restoreOutbox = $true
    Invoke-Compose @('stop', 'outbox-b')
    $order = New-TestOrder 'publisher-gap'
    $paused = Wait-OrderState $order 'Publisher confirmation gap' -Match {
        param($state)
        $state.publisherPausedWorker -ceq 'A' -and $state.outboxStatus -ceq 'Pending' -and
            $state.deliveries -eq 1 -and $state.notifications -eq 1
    }
    Invoke-Compose @('kill', '-s', 'SIGKILL', 'outbox-a')
    $afterKill = Get-OrderSnapshot $order
    if ($afterKill.outboxStatus -cne 'Pending' -or $afterKill.publishClaims -ne $paused.publishClaims) {
        Stop-Test 'Publisher test did not leave the original Outbox record pending after hard kill.'
    }
    Write-Host 'PASS Publisher hard kill: worker A confirmed publication, Outbox Pending, notifications 1'

    $step = 'publisher lease recovery'
    Invoke-Compose @('start', 'outbox-b')
    $recovered = Wait-OrderState $order 'Publisher lease recovery' -StableMilliseconds 750 -Match {
        param($state)
        $state.lastPublisher -ceq 'B' -and $state.outboxStatus -ceq 'Sent' -and
            $state.publishClaims -gt $paused.publishClaims -and $state.publishClaims -ge 2 -and
            $state.deliveries -ge 2 -and $state.notifications -eq 1
    }
    Write-Host "PASS Publisher lease recovery: worker B, Outbox Sent, claims $($recovered.publishClaims), deliveries $($recovered.deliveries), notifications 1"
    Invoke-Compose @('start', 'outbox-a')

    $step = 'consumer acknowledgement gap'
    $restoreConsumers = $true
    Invoke-Compose @('stop', 'consumer-b')
    $order = New-TestOrder 'consumer-gap'
    $null = Wait-OrderState $order 'Consumer acknowledgement gap' -Match {
        param($state)
        $state.consumerPausedWorker -ceq 'A' -and $state.deliveries -eq 1 -and $state.notifications -eq 1
    }
    Invoke-Compose @('kill', '-s', 'SIGKILL', 'consumer-a')
    Write-Host 'PASS Consumer hard kill: worker A committed before ACK, deliveries 1, notifications 1'

    $step = 'consumer redelivery'
    Invoke-Compose @('start', 'consumer-b')
    $recovered = Wait-OrderState $order 'Consumer redelivery' -StableMilliseconds 750 -Match {
        param($state)
        $state.lastConsumer -ceq 'B' -and $state.deliveries -ge 2 -and $state.notifications -eq 1
    }
    Write-Host "PASS Consumer redelivery: worker B, deliveries $($recovered.deliveries), notifications 1"
} catch [ReplayCheckFailure] {
    $failure = $_.Exception.Message
} catch {
    $failure = "Unexpected error during $step."
} finally {
    if ($restoreOutbox) {
        try {
            Invoke-Compose @('start', 'outbox-a', 'outbox-b')
        } catch {
            $restorationFailed = $true
        }
    }
    if ($restoreConsumers) {
        try {
            Invoke-Compose @('start', 'consumer-a', 'consumer-b')
        } catch {
            $restorationFailed = $true
        }
    }
    $client.Dispose()
}

if ($failure) {
    [Console]::Error.WriteLine("FAIL $failure")
}
if ($restorationFailed) {
    [Console]::Error.WriteLine('FAIL Docker Compose could not restore all affected workers.')
}
if ($failure -or $restorationFailed) {
    exit 1
}
Write-Host 'PASS RabbitMQ replay flow verified'
