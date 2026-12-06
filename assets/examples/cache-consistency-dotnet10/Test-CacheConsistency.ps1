#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('baseline', 'protected')]
    [string]$Mode,
    [string]$BaseUrlA = 'http://127.0.0.1:5143',
    [string]$BaseUrlB = 'http://127.0.0.1:5144',
    [ValidateRange(1, 120)]
    [int]$ReadyTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

class LabFailure : System.Exception {
    LabFailure([string]$Message) : base($Message) {}
}

$nodes = @{ A = $BaseUrlA.TrimEnd('/'); B = $BaseUrlB.TrimEnd('/') }
$productOneViews = 'summary', 'detail'
$burstPerNode = 12
$pending = [System.Collections.Generic.List[object]]::new()
$armedGates = [System.Collections.Generic.List[object]]::new()
$handler = [System.Net.Http.SocketsHttpHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$handler.ConnectTimeout = [TimeSpan]::FromSeconds(3)
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(35)

function Assert-Lab([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw [LabFailure]::new($Message) }
}

function Start-LabRequest([string]$Node, [string]$Method, [string]$Route, [string]$Body, [int]$TimeoutSeconds = 35) {
    $message = [System.Net.Http.HttpRequestMessage]::new(
        [System.Net.Http.HttpMethod]::new($Method), "$($nodes[$Node])$Route")
    $message.Headers.Host = 'products.demo'
    if ($PSBoundParameters.ContainsKey('Body')) {
        $message.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
    }
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds($TimeoutSeconds))
    try {
        $task = $client.SendAsync($message, $timeout.Token)
    }
    catch {
        $message.Dispose()
        $timeout.Dispose()
        throw [LabFailure]::new("Node $Node could not start $Method $Route ($($_.Exception.GetBaseException().GetType().Name)).")
    }

    $operation = [pscustomobject]@{ Node = $Node; Method = $Method; Route = $Route; Request = $message; Timeout = $timeout; Task = $task }
    $pending.Add($operation)
    return $operation
}

function Complete-LabRequest($Operation) {
    $response = $null
    try {
        $response = $Operation.Task.GetAwaiter().GetResult()
        $headers = @{}
        foreach ($header in $response.Headers) { $headers[$header.Key] = $header.Value -join ',' }
        return @{
            Status = [int]$response.StatusCode
            Headers = $headers
            Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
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

function Read-LabJson($Operation) {
    $response = Complete-LabRequest $Operation
    Assert-Lab ($response.Status -eq 200) "Node $($Operation.Node) $($Operation.Method) $($Operation.Route) returned HTTP $($response.Status), expected 200."
    try { $content = $response.Content | ConvertFrom-Json -AsHashtable }
    catch { throw [LabFailure]::new("Node $($Operation.Node) $($Operation.Route) returned invalid JSON.") }
    Assert-Lab ($content -is [System.Collections.IDictionary]) "Node $($Operation.Node) $($Operation.Route) did not return a JSON object."
    $response['Body'] = $content
    return $response
}

function Wait-Ready([string]$Node) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lastResult = 'no response'
    while ($clock.Elapsed.TotalSeconds -lt $ReadyTimeoutSeconds) {
        $health = $null
        try { $health = Complete-LabRequest (Start-LabRequest $Node 'GET' '/healthz' -TimeoutSeconds 2) }
        catch [LabFailure] { $lastResult = $_.Exception.Message }
        if ($null -ne $health) {
            if ($health.Status -eq 200) { return }
            $lastResult = "HTTP $($health.Status)"
            Assert-Lab ($health.Status -eq 503) "Node $Node readiness returned unexpected $lastResult."
        }
        Start-Sleep -Milliseconds 250
    }
    throw [LabFailure]::new("Node $Node did not become healthy within $ReadyTimeoutSeconds seconds (last result: $lastResult).")
}

function Get-Stats([string]$Node) {
    $stats = (Read-LabJson (Start-LabRequest $Node 'GET' '/lab/stats' -TimeoutSeconds 2)).Body
    Assert-Lab ($stats['node'] -ceq $Node -and $stats['mode'] -ceq $Mode) "Node $Node is not running in $Mode mode."
    foreach ($field in 'received', 'endpointRuns', 'sourceReads', 'versionReads', 'leaseWaits') {
        $number = $stats[$field]
        Assert-Lab (($number -is [int] -or $number -is [long]) -and $number -ge 0) "Node $Node returned an invalid $field counter."
    }
    return $stats
}

function Read-Product($Operation, [int]$Id, [string]$View, [int]$Version) {
    $response = Read-LabJson $Operation
    $product = $response.Body
    $label = "Node $($Operation.Node) product $Id $View"
    Assert-Lab ($product['id'] -eq $Id -and $product['version'] -eq $Version) "$label did not return the expected product at version $Version."
    Assert-Lab (-not [string]::IsNullOrWhiteSpace($product['name'])) "$label did not return a product name."
    if ($View -eq 'detail') {
        Assert-Lab (-not [string]::IsNullOrWhiteSpace($product['description'])) "$label did not return a description."
    }
    else {
        Assert-Lab (-not $product.ContainsKey('description')) "$label unexpectedly returned a description."
    }
    Assert-Lab ($response.Headers['Cache-Control'] -match '(^|,)\s*no-store\s*(,|$)') "$label did not return Cache-Control: no-store."
    $generation = $response.Headers['X-Generation-Id']
    Assert-Lab (-not [string]::IsNullOrWhiteSpace($generation)) "$label did not return an X-Generation-Id."
    return $generation
}

function Rename-ProductOnA([int]$Id, [string]$Name) {
    $body = @{ name = $Name } | ConvertTo-Json -Compress
    $product = (Read-LabJson (Start-LabRequest 'A' 'PATCH' "/products/$Id" $body)).Body
    Assert-Lab ($product['id'] -eq $Id -and $product['version'] -eq 2 -and $product['name'] -ceq $Name) "PATCH on A did not return product $Id at version 2 with the new name."
}

function Arm-Gate([string]$Node, [string]$Point, [int]$Id) {
    $gate = [pscustomobject]@{ Node = $Node; Path = "/lab/gate/$Point/$Id" }
    $armedGates.Add($gate)
    $state = (Read-LabJson (Start-LabRequest $Node 'POST' "$($gate.Path)/arm")).Body
    Assert-Lab ($state['reached'] -eq 0 -and $state['completed'] -eq 0) "The $Point gate for product $Id was not reset on node $Node."
    return $gate
}

function Get-Gate($Gate) {
    return (Read-LabJson (Start-LabRequest $Gate.Node 'GET' $Gate.Path -TimeoutSeconds 2)).Body
}

function Release-Gate($Gate) {
    [void](Read-LabJson (Start-LabRequest $Gate.Node 'POST' "$($Gate.Path)/release" -TimeoutSeconds 3))
    [void]$armedGates.Remove($Gate)
}

function Wait-Condition([string]$Message, [scriptblock]$Condition, [int]$TimeoutSeconds = 15) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw [LabFailure]::new($Message)
}

function Start-Burst {
    for ($index = 0; $index -lt $burstPerNode; $index++) {
        Start-LabRequest 'A' 'GET' '/products/2?view=summary'
        Start-LabRequest 'B' 'GET' '/products/2?view=summary'
    }
}

$failed = $false
try {
    foreach ($node in 'A', 'B') {
        $uri = $null
        Assert-Lab ([Uri]::TryCreate($nodes[$node], [UriKind]::Absolute, [ref]$uri)) "Base URL for $node must be absolute."
        Assert-Lab ($uri.Scheme -in 'http', 'https' -and -not ($uri.UserInfo -or $uri.Query -or $uri.Fragment)) "Base URL for $node must use HTTP or HTTPS without credentials, a query or a fragment."
        Wait-Ready $node
        $stats = Get-Stats $node
        Assert-Lab ($stats.received -eq 0 -and $stats.endpointRuns -eq 0 -and $stats.sourceReads -eq 0) "Node $node is not clean. Start a fresh Compose deployment."
    }
    $bystanderGeneration = Read-Product (Start-LabRequest 'A' 'GET' '/products/3?view=summary') 3 'summary' 1

    $raceGate = Arm-Gate 'B' 'after-snapshot' 1
    $held = @{}
    foreach ($view in $productOneViews) {
        $held[$view] = Start-LabRequest 'B' 'GET' "/products/1?view=$view"
    }
    Wait-Condition 'Both product 1 reads did not reach the after-snapshot gate on B.' { (Get-Gate $raceGate).reached -eq 2 }
    Rename-ProductOnA 1 'Mechanical Keyboard Pro'
    Release-Gate $raceGate
    Wait-Condition 'Both product 1 responses did not complete the cache pipeline on B.' { (Get-Gate $raceGate).completed -eq 2 }

    foreach ($view in $productOneViews) {
        $heldGeneration = Read-Product $held[$view] 1 $view 1
        $expectedVersion = if ($Mode -eq 'baseline') { 1 } else { 2 }
        $nextGeneration = Read-Product (Start-LabRequest 'A' 'GET' "/products/1?view=$view") 1 $view $expectedVersion
        $secondNodeGeneration = Read-Product (Start-LabRequest 'B' 'GET' "/products/1?view=$view") 1 $view $expectedVersion
        if ($Mode -eq 'baseline') {
            Assert-Lab ($nextGeneration -ceq $heldGeneration -and $secondNodeGeneration -ceq $heldGeneration) "Baseline did not reproduce the late fill on both nodes for product 1 $view."
            Write-Host "RACE mode=$Mode view=$view held=1 fresh=1 generation=reused"
        }
        else {
            Assert-Lab ($nextGeneration -cne $heldGeneration -and $secondNodeGeneration -cne $heldGeneration) "Protected mode reused an old generation for product 1 $view."
            Write-Host "RACE mode=$Mode view=$view held=1 fresh=2 generation=changed"
        }
    }

    foreach ($node in 'A', 'B') {
        [void](Read-Product (Start-LabRequest $node 'GET' '/products/2?view=summary') 2 'summary' 1)
    }
    $beforeWarmA = Get-Stats 'A'
    $beforeWarmB = Get-Stats 'B'
    $warmRequests = @(Start-Burst)
    foreach ($operation in $warmRequests) { [void](Read-Product $operation 2 'summary' 1) }
    $afterWarmA = Get-Stats 'A'
    $afterWarmB = Get-Stats 'B'
    $warmReads = $afterWarmA.sourceReads + $afterWarmB.sourceReads - $beforeWarmA.sourceReads - $beforeWarmB.sourceReads
    Assert-Lab ($warmReads -eq 0) "The warm burst made $warmReads full SQL reads, expected 0."
    Write-Host "BURST mode=$Mode phase=warm requests=$($warmRequests.Count) sqlReads=$warmReads version=1"

    Rename-ProductOnA 2 'Wireless Mouse Pro'
    $gateA = Arm-Gate 'A' 'before-source' 2
    $gateB = Arm-Gate 'B' 'before-source' 2
    $beforeColdA = Get-Stats 'A'
    $beforeColdB = Get-Stats 'B'
    $coldRequests = @(Start-Burst)
    Wait-Condition 'The cold burst did not reach both nodes and the expected before-source gates.' {
        $a = Get-Gate $gateA
        $b = Get-Gate $gateB
        $statsA = Get-Stats 'A'
        $statsB = Get-Stats 'B'
        $allReceived = $statsA.received - $beforeColdA.received -ge $burstPerNode `
            -and $statsB.received - $beforeColdB.received -ge $burstPerNode
        if ($Mode -eq 'baseline') {
            $allReceived -and $a.reached -ge 1 -and $b.reached -ge 1
        }
        else {
            $waits = $statsA.leaseWaits + $statsB.leaseWaits - $beforeColdA.leaseWaits - $beforeColdB.leaseWaits
            $allReceived -and ($a.reached + $b.reached -eq 1) -and $waits -ge 1
        }
    } -TimeoutSeconds 8
    Release-Gate $gateA
    Release-Gate $gateB

    foreach ($operation in $coldRequests) { [void](Read-Product $operation 2 'summary' 2) }
    $afterColdA = Get-Stats 'A'
    $afterColdB = Get-Stats 'B'
    $coldReads = $afterColdA.sourceReads + $afterColdB.sourceReads - $beforeColdA.sourceReads - $beforeColdB.sourceReads
    if ($Mode -eq 'baseline') {
        Assert-Lab ($coldReads -ge 2) "The baseline cold burst made $coldReads full SQL reads, expected at least 2."
    }
    else {
        Assert-Lab ($coldReads -eq 1) "The protected cold burst made $coldReads full SQL reads, expected exactly 1."
    }
    Write-Host "BURST mode=$Mode phase=cold requests=$($coldRequests.Count) sqlReads=$coldReads version=2"

    $generationOnB = Read-Product (Start-LabRequest 'B' 'GET' '/products/3?view=summary') 3 'summary' 1
    $bystanderReads = (Get-Stats 'A').sourceReads + (Get-Stats 'B').sourceReads - $afterColdA.sourceReads - $afterColdB.sourceReads
    Assert-Lab ($generationOnB -ceq $bystanderGeneration -and $bystanderReads -eq 0) 'Updating products 1 and 2 affected the cached summary for product 3.'
    Write-Host "BYSTANDER mode=$Mode product=3 version=1 generation=reused sqlReads=$bystanderReads"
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
    foreach ($gate in $armedGates.ToArray()) {
        try { Release-Gate $gate }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("FAIL Could not release a test gate on node $($gate.Node).")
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
Write-Host "PASS mode=$Mode"
