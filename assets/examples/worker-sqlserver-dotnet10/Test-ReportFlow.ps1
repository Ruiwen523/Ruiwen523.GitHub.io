#Requires -Version 7.0
[CmdletBinding()]
param()

class ReportCheckFailure : System.Exception {
    ReportCheckFailure([string]$message) : base($message) { }
}

$ErrorActionPreference = 'Stop'
$reportAddress = 'http://127.0.0.1:5101'

function Stop-Test([string]$Message) {
    throw [ReportCheckFailure]::new($Message)
}

function Invoke-ReportApi {
    param(
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Json
    )

    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$reportAddress$Path")
    try {
        if ($Json) {
            $request.Content = [System.Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
        }

        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $mediaType = $response.Content.Headers.ContentType.MediaType
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $data = $null
            if ($mediaType -match '[/+]json$') {
                $data = ConvertFrom-Json -InputObject $text
            }
            return [pscustomobject]@{ Status = [int]$response.StatusCode; MediaType = $mediaType; Text = $text; Data = $data }
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Invoke-Compose([string[]]$Arguments) {
    $startInfo = [Diagnostics.ProcessStartInfo]::new('docker')
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.ArgumentList.Add('compose')
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $process.BeginOutputReadLine()
        $process.BeginErrorReadLine()
        if (-not $process.WaitForExit(35000)) {
            $process.Kill($true)
            Stop-Test 'Docker Compose did not finish within 35 seconds.'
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

function Wait-ApiReady {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $result = Invoke-ReportApi '/healthz'
            if ($result.Status -eq 200) {
                return
            }
            Confirm-Http $result 503 'Report API readiness'
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # The API can be unreachable before Compose is ready.
        }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt 75)

    Stop-Test 'Report API did not become ready within 75 seconds.'
}

function New-ReportJob([int]$WorkSeconds) {
    $body = @{ workSeconds = $WorkSeconds } | ConvertTo-Json -Compress
    $result = Invoke-ReportApi -Path '/reports' -Method POST -Json $body
    Confirm-Http $result 202 'Report request'
    $parsedId = [Guid]::Empty
    if (-not [Guid]::TryParseExact($result.Data.jobId, 'D', [ref]$parsedId) -or $parsedId -eq [Guid]::Empty) {
        Stop-Test 'Report request did not return a job identifier.'
    }
    return $parsedId.ToString('D')
}

function Get-ReportJob([string]$JobId) {
    $result = Invoke-ReportApi "/reports/$JobId"
    Confirm-Http $result 200 'Report status'
    $job = $result.Data
    if ($job.jobId -ne $JobId -or $job.status -cnotin 'Queued', 'Running', 'Succeeded', 'Failed' -or
        $null -eq $job.attempts -or $null -eq $job.reportCount -or $null -eq $job.events) {
        Stop-Test 'Report status did not return the expected job record.'
    }
    return $job
}

function Wait-ReportJob([string]$JobId, [string]$Status, [int]$TimeoutSeconds) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $job = Get-ReportJob $JobId
        if ($job.status -ceq $Status) {
            return $job
        }
        if ($job.status -cin 'Succeeded', 'Failed') {
            Stop-Test "Report reached $($job.status) before the expected $Status state."
        }
        Start-Sleep -Milliseconds 100
    } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)

    Stop-Test "Report did not reach $Status within $TimeoutSeconds seconds."
}

function Confirm-ReportJob($Job, [string]$Label, [string]$Status, [int]$Attempts, [int]$Reports, [string]$Worker) {
    if ($Job.status -cne $Status -or $Job.attempts -ne $Attempts -or $Job.reportCount -ne $Reports) {
        Stop-Test "$Label expected $Status, attempts $Attempts, reports $Reports."
    }
    if ($Worker -and $Job.workerId -cne $Worker) {
        Stop-Test "$Label expected worker $Worker."
    }
}

function Confirm-ReportEvents($Job, [string]$Label, [string[]]$Expected) {
    $actual = $Job.events | ForEach-Object { "$($_.type):$($_.workerId)" }
    if (($actual -join ',') -cne ($Expected -join ',')) {
        Stop-Test "$Label did not record the expected worker events."
    }
}

function Get-LatestSchedule {
    $result = Invoke-ReportApi '/lab/schedule/latest'
    if ($result.Status -eq 404 -and $result.Data.code -ceq 'schedule_not_ready') {
        return $null
    }
    Confirm-Http $result 200 'Schedule audit'
    $slot = $result.Data
    if (-not $slot.slotUtc -or -not $slot.jobId -or $null -eq $slot.jobCount -or
        $null -eq $slot.reportCount -or $null -eq $slot.attemptedBy) {
        Stop-Test 'Schedule audit did not return the expected slot record.'
    }
    return $slot
}

function Wait-SharedSchedule {
    $baselineSlot = (Get-LatestSchedule).slotUtc
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $slot = Get-LatestSchedule
        if ($slot -and $slot.slotUtc -ne $baselineSlot) {
            if ($slot.jobCount -ne 1 -or $slot.reportCount -gt 1) {
                Stop-Test 'A shared schedule slot did not deduplicate its jobs or reports.'
            }
            $workers = @($slot.attemptedBy | Sort-Object -Unique -CaseSensitive)
            if ($slot.reportCount -eq 1 -and ($workers -join ',') -ceq 'A,B') {
                return
            }
        }
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt 45)

    Stop-Test 'Both workers did not publish one report for a fresh shared schedule slot within 45 seconds.'
}

function Test-ConcurrentClaims {
    $jobIds = foreach ($requestNumber in 1..4) {
        New-ReportJob 2
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $sawParallelClaims = $false
    do {
        $jobs = foreach ($jobId in $jobIds) { Get-ReportJob $jobId }
        $runningWorkers = @($jobs | Where-Object status -CEQ Running | ForEach-Object workerId)
        $sawParallelClaims = $sawParallelClaims -or ($runningWorkers -ccontains 'A' -and $runningWorkers -ccontains 'B')
        if (@($jobs | Where-Object status -CEQ Failed).Count -gt 0) {
            Stop-Test 'A report failed during the parallel worker check.'
        }
        if (@($jobs | Where-Object status -CEQ Succeeded).Count -eq $jobIds.Count) {
            break
        }
        Start-Sleep -Milliseconds 100
    } while ($timer.Elapsed.TotalSeconds -lt 25)

    if (-not $sawParallelClaims) {
        Stop-Test 'The job batch did not show active claims on both workers.'
    }
    foreach ($job in $jobs) {
        Confirm-ReportJob $job 'Parallel job' Succeeded 1 1
        if ($job.workerId -cnotin 'A', 'B') {
            Stop-Test 'Parallel job did not identify a lab worker.'
        }
        Confirm-ReportEvents $job 'Parallel job' @("claimed:$($job.workerId)", "published:$($job.workerId)")
    }
    Write-Host 'PASS Concurrent claims: 4 jobs on workers A and B, one claim and one report per job'
}

if ([string]::IsNullOrWhiteSpace($env:MSSQL_SA_PASSWORD)) {
    [Console]::Error.WriteLine('FAIL Set MSSQL_SA_PASSWORD in the Compose test shell.')
    exit 1
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(4)

$step = 'Report API readiness'
$restoreWorkers = $false
$restorationFailed = $false
$failure = $null
try {
    Wait-ApiReady

    $step = 'manual CSV report'
    $manualId = New-ReportJob 1
    $manual = Wait-ReportJob $manualId Succeeded 25
    Confirm-ReportJob $manual 'Manual report' Succeeded 1 1
    $download = Invoke-ReportApi "/reports/$manualId/download"
    Confirm-Http $download 200 'CSV download'
    $expectedCsv = "department,total`nEngineering,12`nSales,7"
    $actualCsv = ($download.Text -replace "`r`n", "`n").TrimEnd([char]"`n")
    if ($download.MediaType -ne 'text/csv' -or $actualCsv -cne $expectedCsv) {
        Stop-Test 'CSV download did not match the expected report.'
    }
    Write-Host 'PASS Manual report: HTTP 202, CSV HTTP 200 with 2 rows, attempts 1, reports 1'

    $step = 'shared schedule slot'
    Wait-SharedSchedule
    Write-Host 'PASS Shared schedule slot: workers A and B, jobs 1, reports 1'

    $step = 'parallel worker claims'
    Test-ConcurrentClaims

    $step = 'graceful stop'
    $restoreWorkers = $true
    Invoke-Compose @('stop', '--timeout', '12', 'worker-b')
    $gracefulId = New-ReportJob 5
    $graceful = Wait-ReportJob $gracefulId Running 25
    Confirm-ReportJob $graceful 'Job before graceful stop' Running 1 0 A
    Confirm-ReportEvents $graceful 'Job before graceful stop' @('claimed:A')
    Invoke-Compose @('stop', '--timeout', '12', 'worker-a')
    $released = Get-ReportJob $gracefulId
    Confirm-ReportJob $released 'Released job' Queued 1 0
    Confirm-ReportEvents $released 'Released job' @('claimed:A', 'released:A')
    Write-Host 'PASS Graceful stop: worker A released the job, reports 0'

    $step = 'graceful stop recovery'
    Invoke-Compose @('start', 'worker-b')
    $graceful = Wait-ReportJob $gracefulId Succeeded 30
    Confirm-ReportJob $graceful 'Job after graceful recovery' Succeeded 2 1 B
    Confirm-ReportEvents $graceful 'Job after graceful recovery' @('claimed:A', 'released:A', 'claimed:B', 'published:B')
    Write-Host 'PASS Graceful recovery: worker B succeeded, attempts 2, reports 1'

    $step = 'hard kill'
    Invoke-Compose @('stop', '--timeout', '12', 'worker-b')
    Invoke-Compose @('start', 'worker-a')
    $hardId = New-ReportJob 5
    $hard = Wait-ReportJob $hardId Running 25
    Confirm-ReportJob $hard 'Job before hard kill' Running 1 0 A
    Confirm-ReportEvents $hard 'Job before hard kill' @('claimed:A')
    Invoke-Compose @('kill', '-s', 'SIGKILL', 'worker-a')
    $orphaned = Get-ReportJob $hardId
    Confirm-ReportJob $orphaned 'Job after hard kill' Running 1 0 A
    Confirm-ReportEvents $orphaned 'Job after hard kill' @('claimed:A')
    Write-Host 'PASS Hard kill: worker A lease retained, release events 0, reports 0'

    $step = 'expired lease recovery'
    Invoke-Compose @('start', 'worker-b')
    $hard = Wait-ReportJob $hardId Succeeded 35
    Confirm-ReportJob $hard 'Job after lease recovery' Succeeded 2 1 B
    Confirm-ReportEvents $hard 'Job after lease recovery' @('claimed:A', 'reclaimed:B', 'published:B')
    Write-Host 'PASS Lease recovery: worker B reclaimed the job, attempts 2, reports 1'
} catch [ReportCheckFailure] {
    $failure = $_.Exception.Message
} catch {
    $failure = "Unexpected error during $step."
} finally {
    if ($restoreWorkers) {
        try {
            Invoke-Compose @('start', 'worker-a', 'worker-b')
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
    [Console]::Error.WriteLine('FAIL Docker Compose could not restore both workers.')
}
if ($failure -or $restorationFailed) {
    exit 1
}
Write-Host 'PASS Worker report flow verified'
