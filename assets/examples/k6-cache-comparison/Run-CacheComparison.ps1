#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$ApiProject = (Join-Path $PSScriptRoot '../redis-degradation-dotnet10'),
    [ValidateRange(1024, 65535)][int]$ApAPort = 5149,
    [ValidateRange(1024, 65535)][int]$ApBPort = 5150,
    [ValidateSet('warm', 'cold', 'outage')][string[]]$Cases = @('warm', 'cold', 'outage')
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
if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'cache-comparison.js') -PathType Leaf)) {
    throw 'The k6 cache-comparison.js script is missing.'
}

$image = 'grafana/k6:2.4.0'
$origins = @{ A = "http://127.0.0.1:$ApAPort"; B = "http://127.0.0.1:$ApBPort" }

function Wait-ApiReady([string]$Node) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $health = Invoke-RestMethod "$($origins[$Node])/healthz" -NoProxy -TimeoutSec 2
            if ($health.status -eq 'ready') { return }
        } catch {
            # Containers can report ready after Compose has started them.
        }
        Start-Sleep -Milliseconds 500
    } while ($clock.Elapsed.TotalSeconds -lt 45)
    throw "AP $Node did not become ready."
}

function Get-ProductStats([string]$Node) {
    try {
        $stats = Invoke-RestMethod "$($origins[$Node])/lab/stats" -NoProxy -TimeoutSec 5
    } catch {
        throw "Could not read AP $Node counters."
    }
    if ($stats.node -cne $Node -or $stats.redisState -cnotin @('ready', 'open', 'recovering') -or
        $null -in @($stats.endpointRuns, $stats.sourceReads)) {
        throw "AP $Node counters did not match the expected schema."
    }
    $stats
}

function Get-LabProduct([string]$Node, [int]$Id, [string]$View) {
    $request = [Net.Http.HttpRequestMessage]::new('GET', "$($origins[$Node])/products/${Id}?view=$View")
    $request.Headers.Host = 'products.demo'
    $response = $null
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        if ([int]$response.StatusCode -ne 200) { throw 'Unexpected product status.' }
        $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json -AsHashtable
        if ($body.id -ne $Id -or $body.version -ne 1) { throw 'Expected the original product version.' }
        $path = $response.Headers.GetValues('X-Cache-Path') -join ','
        $generation = if ($response.Headers.Contains('X-Generation-Id')) {
            $response.Headers.GetValues('X-Generation-Id') -join ','
        }
        @{ path = $path; generation = $generation }
    } catch {
        throw "AP $Node product $Id failed cache preparation or verification."
    } finally {
        if ($null -ne $response) { $response.Dispose() }
        $request.Dispose()
    }
}

function Initialize-WarmCase {
    $generations = @{}
    foreach ($id in 1..10) {
        $initial = Get-LabProduct 'A' $id 'summary'
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do {
            $repeat = Get-LabProduct 'A' $id 'summary'
            if ($repeat.path -ceq 'normal' -and $repeat.generation -and $repeat.generation -ceq $initial.generation) {
                $generations[$id] = $repeat.generation
                break
            }
            $initial = $repeat
            Start-Sleep -Milliseconds 50
        } while ($clock.Elapsed.TotalSeconds -lt 3)
        if (-not $generations.ContainsKey($id)) { throw 'AP A did not publish a stable warm response.' }
    }

    $before = Get-ProductStats 'B'
    foreach ($id in 1..10) {
        $hit = Get-LabProduct 'B' $id 'summary'
        if ($hit.path -cne 'normal' -or $hit.generation -cne $generations[$id]) {
            throw 'AP B did not reuse a warm response published by AP A.'
        }
    }
    $after = Get-ProductStats 'B'
    if ($after.sourceReads -ne $before.sourceReads -or $after.endpointRuns -ne $before.endpointRuns) {
        throw 'AP B performed origin work while verifying the warm responses.'
    }
}

function Initialize-OutageCase([string[]]$ComposeArguments) {
    foreach ($id in 1..4) {
        # A summary and B detail are different Redis response keys, warming both APs' local copies.
        $a = Get-LabProduct 'A' $id 'summary'
        $b = Get-LabProduct 'B' $id 'detail'
        if ($a.path -cne 'normal' -or $b.path -cne 'normal') { throw 'Could not prime both local caches.' }
    }
    $beforeA = Get-ProductStats 'A'
    $beforeB = Get-ProductStats 'B'
    if ($beforeA.sourceReads -ne 4 -or $beforeB.sourceReads -ne 4) {
        throw 'The outage preparation did not fill four local products on each AP.'
    }

    & docker compose @ComposeArguments stop redis *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Could not stop Redis in the test-only Compose project.' }

    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $a = Get-LabProduct 'A' 1 'summary'
        $b = Get-LabProduct 'B' 1 'summary'
        $afterA = Get-ProductStats 'A'
        $afterB = Get-ProductStats 'B'
        if ($afterA.sourceReads -ne $beforeA.sourceReads -or $afterB.sourceReads -ne $beforeB.sourceReads) {
            throw 'The outage probes unexpectedly queried SQL Server.'
        }
        if ($a.path -ceq 'stale' -and $b.path -ceq 'stale' -and
            $afterA.redisState -ceq 'open' -and $afterB.redisState -ceq 'open') { return }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt 8)
    throw 'The outage probes did not verify both open circuits and local responses.'
}

function Convert-K6Window($Window, [int]$Seconds) {
    if ($Window.seconds -ne $Seconds -or $Window.telemetryCaptured -isnot [bool]) {
        throw 'k6 emitted an unexpected measurement window.'
    }
    [ordered]@{
        seconds = $Seconds
        requests = [long]$Window.requests
        rps = [double]$Window.rps
        p95Ms = if ($null -ne $Window.p95Ms) { [double]$Window.p95Ms }
        errorRate = if ($null -ne $Window.errorRate) { [double]$Window.errorRate }
        successRps = [double]$Window.successRps
        successP95Ms = if ($null -ne $Window.successP95Ms) { [double]$Window.successP95Ms }
        sqlA = if ($null -ne $Window.sqlA) { [long]$Window.sqlA }
        sqlB = if ($null -ne $Window.sqlB) { [long]$Window.sqlB }
        telemetryCaptured = $Window.telemetryCaptured
    }
}

function Invoke-K6Case([string]$Name, [string]$Project) {
    $arguments = @(
        'run', '--rm', '--network', "${Project}_default",
        '--mount', "type=bind,source=$PSScriptRoot,target=/scripts,readonly",
        '--env', 'LAB_AP_A=http://ap-a:8080', '--env', 'LAB_AP_B=http://ap-b:8080',
        '--env', "LAB_CASE=$Name",
        $image, 'run', '--quiet', '--no-color', '--no-usage-report', '/scripts/cache-comparison.js'
    )

    # Emit only the fixed fields below. Docker and k6 diagnostics may contain local paths.
    $output = @(& docker @arguments 2>&1)
    $exitCode = $LASTEXITCODE
    $results = @($output | Where-Object { $_ -is [string] -and $_.StartsWith('K6_RESULT ') })
    if ($results.Count -ne 1) { throw "k6 case $Name did not emit one summary line (exit $exitCode)." }
    try {
        $summary = $results[0].Substring('K6_RESULT '.Length) | ConvertFrom-Json -AsHashtable
    } catch {
        throw "k6 case $Name emitted invalid summary JSON."
    }
    if ($summary.case -cne $Name -or $summary.thresholdsPassed -isnot [bool]) {
        throw "k6 case $Name emitted an unexpected summary."
    }

    $thresholds = [ordered]@{}
    foreach ($key in 'p95', 'httpErrors', 'domainChecks', 'noDrops', 'statsFirst', 'statsTotal') {
        $verdict = $summary.thresholdResults[$key]
        if ($verdict -isnot [bool]) { throw "k6 case $Name emitted an invalid threshold verdict." }
        $thresholds[$key] = $verdict
    }

    $measured = [ordered]@{
        case = $Name
        exitCode = $exitCode
        first = Convert-K6Window $summary.first 5
        total = Convert-K6Window $summary.total 30
        droppedIterations = [long]$summary.droppedIterations
        thresholdsPassed = $summary.thresholdsPassed
        thresholdResults = $thresholds
        paths = [ordered]@{
            normal = [long]$summary.paths.normal
            stale = [long]$summary.paths.stale
            sqlFallback = [long]$summary.paths.sqlFallback
            rejected503 = [long]$summary.paths.rejected503
            other = [long]$summary.paths.other
        }
        requestsA = [long]$summary.requestsA
        requestsB = [long]$summary.requestsB
    }

    'K6_CASE ' + ($measured | ConvertTo-Json -Depth 5 -Compress)

    $expectedExit = if ($measured.thresholdsPassed) { 0 } else { 99 }
    $anyFailed = $thresholds.Values -contains $false
    if ($exitCode -ne $expectedExit -or $measured.thresholdsPassed -eq $anyFailed) {
        throw "k6 case $Name did not return the expected threshold status."
    }
    if ($measured.requestsA -ne 600 -or $measured.requestsB -ne 600 -or
        $measured.total.requests -ne 1200 -or
        $measured.first.requests -le 0 -or $measured.droppedIterations -ne 0) {
        throw "k6 case $Name did not deliver balanced traffic without drops."
    }
    foreach ($window in $measured.first, $measured.total) {
        if (-not $window.telemetryCaptured -or $null -in @($window.sqlA, $window.sqlB) -or
            $window.sqlA -lt 0 -or $window.sqlB -lt 0) {
            throw "k6 case $Name did not capture SQL counters for both windows."
        }
    }

    $sqlReads = $measured.total.sqlA + $measured.total.sqlB
    if ($Name -ceq 'warm' -and ($sqlReads -ne 0 -or $measured.paths.normal -le 0)) {
        throw 'Warm shared responses did not keep SQL reads at zero.'
    }
    if ($Name -ceq 'cold' -and ($sqlReads -le 0 -or $measured.paths.normal -le 0)) {
        throw 'The cold-start case did not observe initial SQL reads.'
    }
    if ($Name -ceq 'outage' -and ($sqlReads -le 0 -or $measured.paths.stale -le 0 -or $measured.paths.sqlFallback -le 0)) {
        throw 'The outage case did not observe both local service and SQL fallback.'
    }
}

$prior = @{}
foreach ($variable in 'MSSQL_SA_PASSWORD', 'AP_A_PORT', 'AP_B_PORT') {
    $prior[$variable] = [Environment]::GetEnvironmentVariable($variable, 'Process')
}
$handler = [Net.Http.SocketsHttpHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(5)

try {
    & docker image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) {
        & docker pull $image *> $null
        if ($LASTEXITCODE -ne 0) { throw 'Could not obtain the pinned k6 Docker image.' }
    }

    $env:AP_A_PORT = [string]$ApAPort
    $env:AP_B_PORT = [string]$ApBPort
    foreach ($name in $Cases) {
        $project = "k6-compare-$name-$([Guid]::NewGuid().ToString('N').Substring(0, 10))"
        $composeArguments = @('--project-name', $project, '--project-directory', $apiDirectory, '--file', $composeFile)
        $env:MSSQL_SA_PASSWORD = 'Lab!' + [Guid]::NewGuid().ToString('N')

        & docker compose @composeArguments config --quiet *> $null
        if ($LASTEXITCODE -ne 0) { throw 'Could not validate the test-only Compose project.' }

        $caseCompleted = $false
        try {
            & docker compose @composeArguments up -d --build --wait --wait-timeout 150 *> $null
            if ($LASTEXITCODE -ne 0) { throw 'Could not start the test-only Compose project.' }

            foreach ($node in 'A', 'B') {
                Wait-ApiReady $node
                $initial = Get-ProductStats $node
                if ($initial.sourceReads -ne 0 -or $initial.endpointRuns -ne 0 -or $initial.redisState -cne 'ready') {
                    throw "AP $node did not start in a clean Redis-ready state."
                }
            }

            switch ($name) {
                'warm' { Initialize-WarmCase }
                'outage' { Initialize-OutageCase $composeArguments }
            }
            Invoke-K6Case $name $project
            $caseCompleted = $true
        } finally {
            & docker compose @composeArguments down --volumes *> $null
            if ($LASTEXITCODE -ne 0) {
                if ($caseCompleted) { throw 'Could not remove the test-only Compose project.' }
                Write-Warning 'Could not remove the test-only Compose project after the case failed.'
            }
        }
    }
} finally {
    $client.Dispose()
    foreach ($variable in $prior.Keys) {
        if ($null -eq $prior[$variable]) {
            Remove-Item -LiteralPath "Env:$variable" -ErrorAction SilentlyContinue
        } else {
            [Environment]::SetEnvironmentVariable($variable, $prior[$variable], 'Process')
        }
    }
}

'PASS k6 cache comparison verification.'
