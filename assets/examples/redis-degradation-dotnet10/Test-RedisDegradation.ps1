#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$ProjectName,
    [ValidateRange(5, 120)]
    [int]$ReadyTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

class LabFailure : System.Exception {
    LabFailure([string]$Message) : base($Message) {}
}

$nodes = @{ A = 'http://127.0.0.1:5145'; B = 'http://127.0.0.1:5146' }
$pending = [System.Collections.Generic.List[object]]::new()
$armed = [System.Collections.Generic.List[string]]::new()
$handler = [System.Net.Http.SocketsHttpHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$handler.ConnectTimeout = [TimeSpan]::FromSeconds(3)
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(30)

function Assert-Lab([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw [LabFailure]::new($Message) }
}

function Start-LabRequest([string]$Node, [string]$Method, [string]$Route, [string]$Body, [int]$TimeoutSeconds = 20) {
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::new($Method), "$($nodes[$Node])$Route")
    $request.Headers.Host = 'products.demo'
    if ($PSBoundParameters.ContainsKey('Body')) {
        $request.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
    }
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds($TimeoutSeconds))
    try { $task = $client.SendAsync($request, $timeout.Token) }
    catch {
        $request.Dispose()
        $timeout.Dispose()
        throw [LabFailure]::new("Node $Node could not start $Method $Route ($($_.Exception.GetBaseException().GetType().Name)).")
    }
    $operation = [pscustomobject]@{ Node = $Node; Method = $Method; Route = $Route; Request = $request; Timeout = $timeout; Task = $task }
    $pending.Add($operation)
    return $operation
}

function Receive-LabRequest($Operation) {
    $response = $null
    try {
        $response = $Operation.Task.GetAwaiter().GetResult()
        $headers = @{}
        foreach ($header in $response.Headers) { $headers[$header.Key] = $header.Value -join ',' }
        return @{ Status = [int]$response.StatusCode; Headers = $headers; Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() }
    }
    catch {
        throw [LabFailure]::new("Node $($Operation.Node) $($Operation.Method) $($Operation.Route) failed ($($_.Exception.GetBaseException().GetType().Name)).")
    }
    finally {
        if ($null -ne $response) { $response.Dispose() }
        $Operation.Request.Dispose()
        $Operation.Timeout.Dispose()
        [void]$pending.Remove($Operation)
    }
}

function ConvertTo-LabObject($Response, [string]$Label) {
    try { $body = $Response.Content | ConvertFrom-Json -AsHashtable }
    catch { throw [LabFailure]::new("$Label did not return valid JSON.") }
    Assert-Lab ($body -is [System.Collections.IDictionary]) "$Label did not return a JSON object."
    return $body
}

function Assert-NoStore($Response, [string]$Label) {
    Assert-Lab ($Response.Headers['Cache-Control'] -match '(^|,)\s*no-store\s*(,|$)') "$Label did not return Cache-Control: no-store."
}

function Get-Stats([string]$Node) {
    $response = Receive-LabRequest (Start-LabRequest $Node 'GET' '/lab/stats' -TimeoutSeconds 3)
    Assert-Lab ($response.Status -eq 200) "Stats for node $Node returned HTTP $($response.Status)."
    $stats = ConvertTo-LabObject $response "Stats for node $Node"
    Assert-Lab ($stats.node -ceq $Node -and $stats.redisState -cin @('ready', 'open', 'recovering')) "Node $Node returned an unexpected stats identity or state."
    foreach ($field in 'redisTimeouts', 'redisErrors', 'staleHits', 'fallbackReads', 'rejected', 'activeSql', 'peakSql', 'sourceReads', 'endpointRuns', 'revalidations') {
        $number = $stats[$field]
        Assert-Lab (($number -is [int] -or $number -is [long]) -and $number -ge 0) "Node $Node returned an invalid $field counter."
    }
    return $stats
}

function Wait-Ready([string]$Node) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $ReadyTimeoutSeconds) {
        $response = $null
        try { $response = Receive-LabRequest (Start-LabRequest $Node 'GET' '/healthz' -TimeoutSeconds 2) }
        catch [LabFailure] { }
        if ($null -ne $response) {
            if ($response.Status -eq 200) {
                $health = ConvertTo-LabObject $response "Health for node $Node"
                Assert-Lab ($health.status -ceq 'ready') "Health for node $Node did not report ready."
                return
            }
            Assert-Lab ($response.Status -eq 503) "Health for node $Node returned unexpected HTTP $($response.Status)."
        }
        Start-Sleep -Milliseconds 250
    }
    throw [LabFailure]::new("Node $Node did not become healthy within $ReadyTimeoutSeconds seconds.")
}

function Read-Product($Operation, [int]$Id) {
    $response = Receive-LabRequest $Operation
    $label = "Node $($Operation.Node) product $Id"
    Assert-Lab ($response.Status -eq 200) "$label returned HTTP $($response.Status), expected 200."
    Assert-NoStore $response $label
    $body = ConvertTo-LabObject $response $label
    $path = $response.Headers['X-Cache-Path']
    Assert-Lab ($body['id'] -eq $Id -and -not [string]::IsNullOrWhiteSpace($body['name'])) "$label returned unexpected product data."
    Assert-Lab (($body['version'] -is [int] -or $body['version'] -is [long]) -and $body['version'] -gt 0) "$label returned an invalid version."
    Assert-Lab ($path -cin @('normal', 'stale', 'sql-fallback')) "$label did not return a recognized X-Cache-Path."
    $generation = $response.Headers['X-Generation-Id']
    if ($path -ceq 'normal') { Assert-Lab (-not [string]::IsNullOrWhiteSpace($generation)) "$label did not return an X-Generation-Id." }
    return [pscustomobject]@{ Version = $body['version']; Path = $path; Generation = $generation }
}

function Test-ProductState($Product, [int]$Version, [string]$Path) {
    return $Product.Version -eq $Version -and $Product.Path -ceq $Path
}

function Get-ProductPair([int]$AId, [string]$AView, [int]$BId, [string]$BView) {
    $a = Start-LabRequest 'A' 'GET' "/products/${AId}?view=$AView"
    $b = Start-LabRequest 'B' 'GET' "/products/${BId}?view=$BView"
    return @{ A = (Read-Product $a $AId); B = (Read-Product $b $BId) }
}

function Get-ComposeArguments {
    'compose', '--project-directory', $PSScriptRoot
    if ($ProjectName) { '--project-name', $ProjectName }
}

function Invoke-RedisAction([string]$Action) {
    $arguments = @(Get-ComposeArguments)
    try { & docker @arguments $Action redis *> $null }
    catch { throw [LabFailure]::new("Could not execute Docker Compose $Action for Redis.") }
    Assert-Lab ($LASTEXITCODE -eq 0) "Docker Compose $Action for Redis failed (exit $LASTEXITCODE)."
}

function Assert-RetainedRedisVersion {
    $arguments = @(Get-ComposeArguments)
    try { $value = & docker @arguments exec -T redis redis-cli --raw GET 'redis-degradation:product:1:version' 2>$null }
    catch { throw [LabFailure]::new('Could not read the retained Redis version marker.') }
    Assert-Lab ($LASTEXITCODE -eq 0 -and @($value).Count -eq 1 -and ([string]$value).Trim() -ceq '1') 'Redis did not retain the original version marker before recovery.'
    Write-Host 'RETAINED phase=unpause version=1'
}

function Wait-Recovery([string]$Phase) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt 35) {
        $seed = Get-ProductPair 1 'summary' 1 'detail'
        $beforeA = Get-Stats 'A'
        $beforeB = Get-Stats 'B'
        if ($beforeA.redisState -ceq 'ready' -and $beforeB.redisState -ceq 'ready' `
            -and (Test-ProductState $seed.A 2 'normal') -and (Test-ProductState $seed.B 2 'normal')) {
            $summary = Get-ProductPair 1 'summary' 1 'summary'
            $detail = Get-ProductPair 1 'detail' 1 'detail'
            $afterA = Get-Stats 'A'
            $afterB = Get-Stats 'B'
            $sameGenerations = $seed.A.Generation -ceq $summary.A.Generation -and $summary.A.Generation -ceq $summary.B.Generation `
                -and $seed.B.Generation -ceq $detail.A.Generation -and $detail.A.Generation -ceq $detail.B.Generation
            $stableCounters = $afterA.endpointRuns -eq $beforeA.endpointRuns -and $afterB.endpointRuns -eq $beforeB.endpointRuns `
                -and $afterA.sourceReads -eq $beforeA.sourceReads -and $afterB.sourceReads -eq $beforeB.sourceReads
            if ($sameGenerations -and $stableCounters -and $afterA.redisState -ceq 'ready' -and $afterB.redisState -ceq 'ready' `
                -and (Test-ProductState $summary.A 2 'normal') -and (Test-ProductState $summary.B 2 'normal') `
                -and (Test-ProductState $detail.A 2 'normal') -and (Test-ProductState $detail.B 2 'normal')) {
                Write-Host "RECOVERY phase=$Phase aState=ready bState=ready summaryVersion=2 detailVersion=2 sharedGeneration=true endpointRuns=0 sourceReads=0"
                return
            }
        }
        Start-Sleep -Milliseconds 250
    }
    throw [LabFailure]::new("Both nodes did not recover stable version 2 cache hits after Redis $Phase.")
}

function Set-SqlGate([string]$Node, [string]$Action) {
    $response = Receive-LabRequest (Start-LabRequest $Node 'POST' "/lab/sql-gate/$Action" -TimeoutSeconds 3)
    Assert-Lab ($response.Status -in 200, 204) "Node $Node SQL gate $Action returned HTTP $($response.Status)."
    if ($Action -eq 'release') { [void]$armed.Remove($Node) }
}

function Get-Gate([string]$Node) {
    $response = Receive-LabRequest (Start-LabRequest $Node 'GET' '/lab/sql-gate' -TimeoutSeconds 3)
    Assert-Lab ($response.Status -eq 200) "Node $Node SQL gate state returned HTTP $($response.Status)."
    return ConvertTo-LabObject $response "SQL gate on node $Node"
}

function Test-SqlOverload {
    $beforeA = Get-Stats 'A'
    $beforeB = Get-Stats 'B'
    foreach ($node in 'A', 'B') {
        $armed.Add($node)
        Set-SqlGate $node 'arm'
    }

    $held = @(
        Start-LabRequest 'A' 'GET' '/products/3?view=summary'
        Start-LabRequest 'A' 'GET' '/products/4?view=summary'
        Start-LabRequest 'B' 'GET' '/products/5?view=summary'
        Start-LabRequest 'B' 'GET' '/products/6?view=summary'
    )
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $gatesReady = (Get-Gate 'A').reached -eq 2 -and (Get-Gate 'B').reached -eq 2
        if ($gatesReady) { break }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt 10)
    Assert-Lab $gatesReady 'Both SQL gates did not hold two reads.'
    $heldA = Get-Stats 'A'
    $heldB = Get-Stats 'B'
    Assert-Lab ($heldA.activeSql -eq 2 -and $heldB.activeSql -eq 2) 'Both nodes must show two active SQL fallbacks while their gates are armed.'

    $followers = @(
        Start-LabRequest 'A' 'GET' '/products/3?view=summary'
        Start-LabRequest 'B' 'GET' '/products/5?view=summary'
    )
    $rejected = @(
        Start-LabRequest 'A' 'GET' '/products/7?view=summary'
        Start-LabRequest 'A' 'GET' '/products/8?view=summary'
        Start-LabRequest 'B' 'GET' '/products/9?view=summary'
        Start-LabRequest 'B' 'GET' '/products/10?view=summary'
    )
    foreach ($operation in $rejected) {
        $response = Receive-LabRequest $operation
        Assert-NoStore $response 'Overload response'
        Assert-Lab ($response.Status -eq 503 -and $response.Headers['X-Cache-Path'] -ceq 'rejected') 'An excess request did not return rejected HTTP 503.'
        Assert-Lab (-not [string]::IsNullOrWhiteSpace($response.Headers['Retry-After'])) 'A rejected request did not return Retry-After.'
    }
    $afterRejectA = Get-Stats 'A'
    $afterRejectB = Get-Stats 'B'
    Assert-Lab ($afterRejectA.rejected - $heldA.rejected -eq 2 -and $afterRejectB.rejected - $heldB.rejected -eq 2) 'Both nodes must record two rejected requests.'
    Assert-Lab ($afterRejectA.sourceReads -eq $heldA.sourceReads -and $afterRejectB.sourceReads -eq $heldB.sourceReads `
        -and $afterRejectA.activeSql -eq 2 -and $afterRejectB.activeSql -eq 2) 'Rejected requests added SQL work.'
    Assert-Lab (-not $followers[0].Task.IsCompleted -and -not $followers[1].Task.IsCompleted) 'Same-key requests must remain pending beside their held SQL reads.'

    foreach ($node in 'A', 'B') { Set-SqlGate $node 'release' }
    for ($index = 0; $index -lt $held.Count; $index++) {
        $product = Read-Product $held[$index] ($index + 3)
        Assert-Lab (Test-ProductState $product 1 'sql-fallback') 'An admitted request did not finish with SQL fallback.'
    }
    $followerA = Read-Product $followers[0] 3
    $followerB = Read-Product $followers[1] 5
    Assert-Lab ((Test-ProductState $followerA 1 'sql-fallback') -and (Test-ProductState $followerB 1 'sql-fallback')) 'Same-key requests did not complete their shared SQL reads.'
    $afterA = Get-Stats 'A'
    $afterB = Get-Stats 'B'
    Assert-Lab ($afterA.sourceReads - $beforeA.sourceReads -eq 2 -and $afterB.sourceReads - $beforeB.sourceReads -eq 2) 'Each node must add exactly two source reads for admitted requests.'
    Assert-Lab ($afterA.peakSql -eq 2 -and $afterB.peakSql -eq 2 -and $afterA.activeSql -eq 0 -and $afterB.activeSql -eq 0) 'SQL fallbacks did not stay within the two-per-node limit.'
    Write-Host 'OVERLOAD held=4 rejected=4 status=503 retryAfter=true activeSqlA=2 activeSqlB=2 peakSqlA=2 peakSqlB=2 rejectedSqlReads=0 admittedSqlReads=4'
    Write-Host 'COALESCE followers=2 status=200 additionalSqlReads=0'
}

$failed = $false
$restoreAction = $null
try {
    foreach ($node in 'A', 'B') { Wait-Ready $node }
    $warm = Get-ProductPair 1 'summary' 1 'detail'
    Assert-Lab ((Test-ProductState $warm.A 1 'normal') -and (Test-ProductState $warm.B 1 'normal')) 'Warmup did not return normal version 1 responses on both nodes. Start a fresh Compose deployment.'
    $beforePauseA = Get-Stats 'A'
    $beforePauseB = Get-Stats 'B'
    Assert-Lab ($beforePauseA.redisState -ceq 'ready' -and $beforePauseB.redisState -ceq 'ready') 'Redis must be ready before pausing.'

    $restoreAction = 'unpause'
    Invoke-RedisAction 'pause'
    $paused = Get-ProductPair 1 'summary' 1 'detail'
    Assert-Lab ((Test-ProductState $paused.A 1 'stale') -and (Test-ProductState $paused.B 1 'stale')) 'Both paused Redis requests must serve a local version 1 copy.'
    $afterPauseA = Get-Stats 'A'
    $afterPauseB = Get-Stats 'B'
    $aTimeouts = $afterPauseA.redisTimeouts - $beforePauseA.redisTimeouts
    $bTimeouts = $afterPauseB.redisTimeouts - $beforePauseB.redisTimeouts
    Assert-Lab ($aTimeouts -ge 1 -and $bTimeouts -ge 1) 'Both nodes must observe a Redis timeout while Redis is paused.'
    Assert-Lab ($afterPauseA.staleHits - $beforePauseA.staleHits -eq 1 -and $afterPauseB.staleHits - $beforePauseB.staleHits -eq 1) 'Both nodes must record their stale response.'
    Assert-Lab ($afterPauseA.sourceReads -eq $beforePauseA.sourceReads -and $afterPauseB.sourceReads -eq $beforePauseB.sourceReads) 'Serving stale copies added unexpected SQL reads.'

    $newName = 'Mechanical Keyboard Pro'
    $patchBody = @{ name = $newName } | ConvertTo-Json -Compress
    $patch = Receive-LabRequest (Start-LabRequest 'A' 'PATCH' '/products/1' $patchBody)
    Assert-Lab ($patch.Status -eq 202) "PATCH while paused returned HTTP $($patch.Status), expected 202."
    Assert-NoStore $patch 'PATCH while Redis is paused'
    $committed = ConvertTo-LabObject $patch 'PATCH while Redis is paused'
    Assert-Lab ($committed['id'] -eq 1 -and $committed['name'] -ceq $newName -and $committed['version'] -eq 2 `
        -and $committed['cacheSync'] -ceq 'pending') 'PATCH while paused did not report committed version 2 and pending cache sync.'
    Write-Host "TIMEOUT aVersion=1 bVersion=1 aTimeouts=$aTimeouts bTimeouts=$bTimeouts patchStatus=202 committedVersion=2 cacheSync=pending"

    Invoke-RedisAction 'unpause'
    $restoreAction = $null
    Assert-RetainedRedisVersion
    Wait-Recovery 'unpause'

    $beforeStopA = Get-Stats 'A'
    $beforeStopB = Get-Stats 'B'
    $restoreAction = 'start'
    Invoke-RedisAction 'stop'
    $stopClock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $stopped = Get-ProductPair 1 'summary' 1 'detail'
        Assert-Lab ((Test-ProductState $stopped.A 2 'stale') -and (Test-ProductState $stopped.B 2 'stale')) 'Both nodes must still serve their local version 2 copies when Redis stops.'
        $aErrors = (Get-Stats 'A').redisErrors - $beforeStopA.redisErrors
        $bErrors = (Get-Stats 'B').redisErrors - $beforeStopB.redisErrors
        if ($aErrors -ge 1 -and $bErrors -ge 1) { break }
        Start-Sleep -Milliseconds 250
    } while ($stopClock.Elapsed.TotalSeconds -lt 8)
    Assert-Lab ($aErrors -ge 1 -and $bErrors -ge 1) 'Both nodes must record a Redis connection error after the service stops.'
    Write-Host "DISCONNECT aVersion=2 bVersion=2 aErrors=$aErrors bErrors=$bErrors"

    $beforeFallback = Get-Stats 'A'
    $fallback = Read-Product (Start-LabRequest 'A' 'GET' '/products/2?view=summary') 2
    $afterFallback = Get-Stats 'A'
    Assert-Lab ((Test-ProductState $fallback 1 'sql-fallback') -and $afterFallback.sourceReads - $beforeFallback.sourceReads -eq 1 `
        -and $afterFallback.fallbackReads - $beforeFallback.fallbackReads -eq 1) 'The cold product must return SQL fallback and one complete source read.'
    Write-Host 'FALLBACK node=A product=2 status=200 version=1 sourceReads=1'

    Test-SqlOverload
    Invoke-RedisAction 'start'
    $restoreAction = $null
    Wait-Recovery 'restart'
}
catch [LabFailure] {
    $failed = $true
    [Console]::Error.WriteLine("FAIL $($_.Exception.Message)")
}
catch {
    $failed = $true
    [Console]::Error.WriteLine("FAIL Unexpected verification error ($($_.Exception.GetType().Name)).")
}
finally {
    foreach ($node in $armed.ToArray()) {
        try { Set-SqlGate $node 'release' }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("FAIL Could not release the SQL gate on node $node.")
        }
    }
    if ($restoreAction) {
        try { Invoke-RedisAction $restoreAction }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("FAIL Could not restore Redis with Docker Compose $restoreAction.")
        }
    }
    $client.CancelPendingRequests()
    foreach ($operation in $pending) {
        if ($operation.Task.IsCompletedSuccessfully) { $operation.Task.Result.Dispose() }
        $operation.Request.Dispose()
        $operation.Timeout.Dispose()
    }
    $client.Dispose()
}

if ($failed) { exit 1 }
Write-Host 'PASS Redis degradation verification.'
