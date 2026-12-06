#Requires -Version 7.0
[CmdletBinding()]
param()

class OrderCheckFailure : System.Exception {
    OrderCheckFailure([string]$message) : base($message) { }
}

$ErrorActionPreference = 'Stop'
$orderAddress = 'http://127.0.0.1:5111'
$managementAddress = 'http://127.0.0.1:15673'

function Stop-Test([string]$Message) {
    throw [OrderCheckFailure]::new($Message)
}

function Invoke-LabRequest {
    param(
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Json,
        [switch]$Management
    )

    $address = if ($Management) { $managementAddress } else { $orderAddress }
    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$address$Path")
    try {
        if ($Management) {
            $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Basic', $managementCredential)
        }
        if ($Json) {
            $request.Content = [System.Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
        }

        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $data = $null
            if ($response.Content.Headers.ContentType.MediaType -match '[/+]json$') {
                $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $data = ConvertFrom-Json -InputObject $text
            }
            return [pscustomobject]@{ Status = [int]$response.StatusCode; Data = $data }
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Invoke-ComposeBroker([string]$Action) {
    $startInfo = [Diagnostics.ProcessStartInfo]::new('docker')
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('compose', $Action, 'rabbitmq')) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $process.BeginOutputReadLine()
        $process.BeginErrorReadLine()
        if (-not $process.WaitForExit(30000)) {
            $process.Kill($true)
            Stop-Test 'Docker Compose did not finish within 30 seconds.'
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

function Wait-OrderApi {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $result = Invoke-LabRequest '/healthz'
            if ($result.Status -eq 200) {
                return
            }
            Confirm-Http $result 503 'Order API readiness'
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # The API can be unreachable during Compose startup.
        }
        Start-Sleep -Milliseconds 400
    } while ($timer.Elapsed.TotalSeconds -lt 60)

    Stop-Test 'Order API did not become ready within 60 seconds.'
}

function New-TestOrder([string]$Scenario) {
    $json = @{ scenario = $Scenario } | ConvertTo-Json -Compress
    $result = Invoke-LabRequest -Path '/orders' -Method POST -Json $json
    Confirm-Http $result 201 'Order creation'
    $orderId = [Guid]::Empty
    $eventId = [Guid]::Empty
    if (-not [Guid]::TryParseExact($result.Data.orderId, 'D', [ref]$orderId) -or
        -not [Guid]::TryParseExact($result.Data.eventId, 'D', [ref]$eventId) -or
        $orderId -eq [Guid]::Empty -or $eventId -eq [Guid]::Empty) {
        Stop-Test 'Order creation did not return the expected identifiers.'
    }
    return $result.Data
}

function Get-OrderProgress($Order) {
    $result = Invoke-LabRequest "/orders/$($Order.orderId)"
    Confirm-Http $result 200 'Order status'
    $progress = $result.Data
    if ($progress.orderId -ne $Order.orderId -or $progress.eventId -ne $Order.eventId -or
        $progress.outboxStatus -cnotin 'Pending', 'Sent') {
        Stop-Test 'Order status did not match the original order and event.'
    }
    foreach ($name in 'publishAttempts', 'publishConfirmations', 'deliveries', 'notifications', 'maxRetryAttempt') {
        if ($null -eq $progress.$name -or $progress.$name -lt 0) {
            Stop-Test 'Order status did not return all expected counters.'
        }
    }
    return $progress
}

function Wait-HandledOrder {
    param(
        $Order,
        [string]$Label,
        [int]$Confirmations,
        [int]$Deliveries,
        [int]$Notifications,
        [int]$RetryIndex = 0,
        [switch]$AllowMoreDeliveries
    )

    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $progress = Get-OrderProgress $Order
        if ($progress.publishConfirmations -gt $Confirmations -or
            ($progress.deliveries -gt $Deliveries -and -not $AllowMoreDeliveries) -or
            $progress.notifications -gt $Notifications -or $progress.maxRetryAttempt -gt $RetryIndex) {
            Stop-Test "$Label exceeded the expected confirmation, delivery, notification, or retry counts."
        }
        if ($progress.outboxStatus -ceq 'Sent' -and $progress.publishConfirmations -eq $Confirmations -and
            $progress.deliveries -ge $Deliveries -and $progress.notifications -eq $Notifications -and
            $progress.maxRetryAttempt -eq $RetryIndex) {
            if ($progress.publishAttempts -lt $Confirmations) {
                Stop-Test "$Label has fewer publish attempts than confirmations."
            }
            return $progress
        }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt 60)

    Stop-Test "$Label did not reach the expected Outbox and consumer counts within 60 seconds."
}

function Confirm-DeadLetter([string]$EventId) {
    $readRequest = '{"count":100,"ackmode":"ack_requeue_true","encoding":"auto","truncate":1}'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $result = Invoke-LabRequest -Path '/api/queues/%2F/orders.notify.dlq/get' -Method POST -Json $readRequest -Management
        Confirm-Http $result 200 'Dead-letter queue inspection'
        foreach ($message in $result.Data) {
            if ($message.properties.message_id -eq $EventId) {
                $deaths = $message.properties.headers.'x-death'
                if ($deaths -and $deaths.reason -cnotcontains 'rejected') {
                    Stop-Test 'The matching dead-letter message had an unexpected rejection reason.'
                }
                return
            }
        }
        Start-Sleep -Milliseconds 300
    } while ($timer.Elapsed.TotalSeconds -lt 20)

    Stop-Test 'The expected event did not appear among the first 100 dead-letter messages within 20 seconds.'
}

if ([string]::IsNullOrWhiteSpace($env:MSSQL_SA_PASSWORD) -or [string]::IsNullOrWhiteSpace($env:RABBITMQ_PASSWORD)) {
    [Console]::Error.WriteLine('FAIL Set MSSQL_SA_PASSWORD and RABBITMQ_PASSWORD in the Compose test shell.')
    exit 1
}

$managementCredential = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("lab:$($env:RABBITMQ_PASSWORD)"))
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(5)

$step = 'Order API readiness'
$restoreBroker = $false
$restorationFailed = $false
$failure = $null
try {
    Wait-OrderApi

    $step = 'normal order'
    $order = New-TestOrder 'normal'
    $null = Wait-HandledOrder $order 'Normal order' -Confirmations 1 -Deliveries 1 -Notifications 1
    Write-Host 'PASS Normal order: HTTP 201, confirmations 1, deliveries 1, notifications 1'

    $step = 'order while RabbitMQ is stopped'
    $restoreBroker = $true
    Invoke-ComposeBroker 'stop'
    Confirm-Http (Invoke-LabRequest '/healthz') 200 'Order API during broker outage'
    $offline = New-TestOrder 'normal'
    $pending = Get-OrderProgress $offline
    if ($pending.outboxStatus -cne 'Pending' -or $pending.publishConfirmations -ne 0 -or
        $pending.deliveries -ne 0 -or $pending.notifications -ne 0) {
        Stop-Test 'Order created during the outage did not remain pending with zero confirmations, deliveries, and notifications.'
    }
    Write-Host 'PASS Broker stopped: HTTP 201, Outbox Pending, notifications 0'

    $step = 'recovery after RabbitMQ starts'
    Invoke-ComposeBroker 'start'
    $null = Wait-HandledOrder $offline 'Recovered order' -Confirmations 1 -Deliveries 1 -Notifications 1
    Write-Host 'PASS Broker restarted: Outbox Sent, confirmations 1, deliveries 1, notifications 1'

    $step = 'duplicate publication'
    $order = New-TestOrder 'duplicate'
    $duplicate = Wait-HandledOrder $order 'Duplicate publication' -Confirmations 2 -Deliveries 2 -Notifications 1 -AllowMoreDeliveries
    Write-Host "PASS Duplicate publication: confirmations 2, deliveries $($duplicate.deliveries), notifications 1"

    $step = 'transient failure and delayed retry'
    $order = New-TestOrder 'transient'
    $null = Wait-HandledOrder $order 'Transient failure' -Confirmations 1 -Deliveries 2 -Notifications 1 -RetryIndex 1
    Write-Host 'PASS Transient failure: deliveries 2, retry index 1, notifications 1'

    $step = 'permanent failure and dead-letter queue'
    $order = New-TestOrder 'permanent'
    $null = Wait-HandledOrder $order 'Permanent failure' -Confirmations 1 -Deliveries 1 -Notifications 0
    Confirm-DeadLetter $order.eventId
    $null = Wait-HandledOrder $order 'Dead-lettered order' -Confirmations 1 -Deliveries 1 -Notifications 0
    Write-Host 'PASS Permanent failure: deliveries 1, notifications 0, matching event in DLQ'
} catch [OrderCheckFailure] {
    $failure = $_.Exception.Message
} catch {
    $failure = "Unexpected error during $step."
} finally {
    if ($restoreBroker) {
        try {
            Invoke-ComposeBroker 'start'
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
    [Console]::Error.WriteLine('FAIL Docker Compose could not restore RabbitMQ.')
}
if ($failure -or $restorationFailed) {
    exit 1
}
Write-Host 'PASS RabbitMQ Outbox flow verified'
