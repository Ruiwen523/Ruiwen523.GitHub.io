#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$ApiProject = (Join-Path $PSScriptRoot '../redis-output-cache-dotnet10'),
    [ValidateRange(1024, 65535)][int]$ApAPort = 5147,
    [ValidateRange(1024, 65535)][int]$ApBPort = 5148,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$K6Version = '2.4.0'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($ApAPort -eq $ApBPort) { throw 'AP A and AP B must use different ports.' }
if (-not (Test-Path -LiteralPath $ApiProject -PathType Container)) {
    throw 'The product API directory is missing. Pass -ApiProject with the extracted sample directory.'
}
$apiDirectory = (Resolve-Path -LiteralPath $ApiProject).Path
$composeFile = Join-Path $apiDirectory 'compose.yaml'
if (-not (Test-Path -LiteralPath $composeFile -PathType Leaf)) { throw 'The product API compose.yaml is missing.' }
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'product-load.js') -PathType Leaf)) {
    throw 'The k6 product-load.js script is missing.'
}

$project = "k6-product-$([Guid]::NewGuid().ToString('N').Substring(0, 10))"
$composeArguments = @('--project-name', $project, '--project-directory', $apiDirectory, '--file', $composeFile)
$apA = "http://127.0.0.1:$ApAPort"
$apB = "http://127.0.0.1:$ApBPort"

function Wait-ApiReady([string]$Origin, [string]$Node) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $health = Invoke-RestMethod "$Origin/healthz" -NoProxy -TimeoutSec 2
            if ($health.status -eq 'ready') { return }
        } catch {
            # Retry while the containers initialize.
        }
        Start-Sleep -Milliseconds 500
    } while ($clock.Elapsed.TotalSeconds -lt 45)
    throw "AP $Node did not become ready."
}

function Get-ProductStats {
    try {
        $stats = Invoke-RestMethod "$apA/lab/stats" -NoProxy -TimeoutSec 5
    } catch {
        throw 'Could not read AP A counters.'
    }
    if ($stats.node -ne 'A' -or $null -in @($stats.received, $stats.endpointRuns, $stats.sourceReads)) {
        throw 'AP A counters did not match the expected schema.'
    }
    $stats
}

function Invoke-K6Phase([string]$Name, [string]$Profile, [int]$ExpectedVersion) {
    $before = Get-ProductStats
    $arguments = @(
        'run', '--rm', '--network', "${project}_default",
        '--mount', "type=bind,source=$PSScriptRoot,target=/scripts,readonly",
        '--env', 'LAB_BASE_URL=http://ap-a:8080',
        '--env', "LAB_PROFILE=$Profile",
        '--env', "LAB_EXPECTED_VERSION=$ExpectedVersion",
        "grafana/k6:$K6Version", 'run', '--quiet', '--no-color', '--no-usage-report', '/scripts/product-load.js'
    )

    # Only surface the allowlisted fields below. Docker and k6 diagnostics can contain local paths.
    $output = @(& docker @arguments 2>&1)
    $exitCode = $LASTEXITCODE
    $after = Get-ProductStats
    $results = @($output | Where-Object { $_ -is [string] -and $_.StartsWith('K6_RESULT ') })
    if ($results.Count -ne 1) { throw "k6 profile $Name did not emit one summary line (exit $exitCode)." }
    try {
        $summary = $results[0].Substring('K6_RESULT '.Length) | ConvertFrom-Json -AsHashtable
    } catch {
        throw "k6 profile $Name emitted invalid summary JSON."
    }

    if ($summary.profile -cne $Profile -or $summary.thresholdsPassed -isnot [bool] -or
        $summary.thresholdResults.http_req_duration -isnot [bool] -or
        $summary.thresholdResults.http_req_failed -isnot [bool] -or
        $summary.thresholdResults.checks -isnot [bool]) {
        throw "k6 profile $Name emitted an unexpected summary."
    }

    $measured = [ordered]@{
        profile = $Name
        exitCode = $exitCode
        requests = [long]$summary.requests
        rps = [double]$summary.rps
        p95Ms = [double]$summary.p95Ms
        errorRate = [double]$summary.errorRate
        checkRate = [double]$summary.checkRate
        droppedIterations = [long]$summary.droppedIterations
        thresholdsPassed = $summary.thresholdsPassed
        thresholdResults = [ordered]@{
            http_req_duration = $summary.thresholdResults.http_req_duration
            http_req_failed = $summary.thresholdResults.http_req_failed
            checks = $summary.thresholdResults.checks
            dropped_iterations = $summary.thresholdResults.dropped_iterations
        }
        received = [long]$after.received - [long]$before.received
        endpointRuns = [long]$after.endpointRuns - [long]$before.endpointRuns
        sourceReads = [long]$after.sourceReads - [long]$before.sourceReads
    }

    if ($measured.requests -le 0 -or $measured.received -ne $measured.requests -or $measured.droppedIterations -ne 0) {
        throw "k6 profile $Name did not deliver the expected requests to AP A."
    }
    if ($Profile -eq 'smoke' -and $measured.requests -ne 1) {
        throw "k6 profile $Name should send exactly one request."
    }
    if ($Name -eq 'negative') {
        if ($exitCode -ne 99 -or $measured.thresholdsPassed -or $measured.thresholdResults.checks -or
            -not $measured.thresholdResults.http_req_duration -or -not $measured.thresholdResults.http_req_failed -or
            $measured.errorRate -ne 0 -or $measured.checkRate -ne 0.5) {
            throw 'The negative control did not isolate the expected response-check threshold failure.'
        }
    } elseif ($exitCode -ne 0 -or -not $measured.thresholdsPassed -or
        -not $measured.thresholdResults.checks -or -not $measured.thresholdResults.http_req_duration -or
        -not $measured.thresholdResults.http_req_failed -or
        ($Profile -ne 'smoke' -and $measured.thresholdResults.dropped_iterations -ne $true)) {
        throw "k6 profile $Name failed its thresholds (exit $exitCode)."
    }

    $expectedSourceReads = if ($Name -eq 'smoke') { 1 } else { 0 }
    if ($measured.sourceReads -ne $expectedSourceReads -or $measured.endpointRuns -ne $expectedSourceReads) {
        throw "AP A counters did not match the expected SQL and endpoint work for $Name."
    }

    'K6_PHASE ' + ($measured | ConvertTo-Json -Depth 4 -Compress)
}

$prior = @{}
foreach ($variable in 'MSSQL_SA_PASSWORD', 'AP_A_PORT', 'AP_B_PORT') {
    $prior[$variable] = [Environment]::GetEnvironmentVariable($variable, 'Process')
}

$cleanupRequired = $false
$runCompleted = $false
try {
    $env:AP_A_PORT = [string]$ApAPort
    $env:AP_B_PORT = [string]$ApBPort
    $env:MSSQL_SA_PASSWORD = 'Lab!' + [Guid]::NewGuid().ToString('N')

    & docker compose @composeArguments config --quiet *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Could not validate the test-only Compose project.' }

    $cleanupRequired = $true
    & docker compose @composeArguments up -d --build --wait --wait-timeout 150 *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Could not start the test-only Compose project.' }

    Wait-ApiReady $apA 'A'
    Wait-ApiReady $apB 'B'
    $initial = Get-ProductStats
    if ($initial.received -ne 0 -or $initial.endpointRuns -ne 0 -or $initial.sourceReads -ne 0) {
        throw 'AP A counters were not clean at the start of the test.'
    }

    Invoke-K6Phase 'smoke' 'smoke' 1
    Invoke-K6Phase 'fixed' 'fixed' 1
    Invoke-K6Phase 'ramp' 'ramp' 1
    Invoke-K6Phase 'negative' 'smoke' 999
    $runCompleted = $true
} finally {
    try {
        if ($cleanupRequired) {
            & docker compose @composeArguments down --volumes *> $null
            if ($LASTEXITCODE -ne 0) {
                if ($runCompleted) { throw 'Could not remove the test-only Compose project.' }
                Write-Warning 'Could not remove the test-only Compose project after the test failed.'
            }
        }
    } finally {
        foreach ($variable in $prior.Keys) {
            if ($null -eq $prior[$variable]) {
                Remove-Item -LiteralPath "Env:$variable" -ErrorAction SilentlyContinue
            } else {
                [Environment]::SetEnvironmentVariable($variable, $prior[$variable], 'Process')
            }
        }
    }
}

'PASS k6 profiles verification.'
