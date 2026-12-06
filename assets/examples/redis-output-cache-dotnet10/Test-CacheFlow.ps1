#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$BaseUrlA = 'http://127.0.0.1:5141',
    [string]$BaseUrlB = 'http://127.0.0.1:5142',
    [ValidateRange(1, 120)]
    [int]$ReadyTimeoutSeconds = 45
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$apiServers = @{ A = $BaseUrlA.TrimEnd('/'); B = $BaseUrlB.TrimEnd('/') }
$apiHeaders = @{ Host = 'products.demo' }
$updatedName = 'Mechanical Keyboard Pro'

function Stop-Lab([string]$Message) {
    [Console]::Error.WriteLine("FAIL $Message")
    exit 1
}

function Assert-Lab([bool]$Condition, [string]$Message) {
    if (-not $Condition) { Stop-Lab $Message }
}

function Wait-LabReady([string]$Node) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lastResult = 'no response'
    while ($clock.Elapsed.TotalSeconds -lt $ReadyTimeoutSeconds) {
        $health = $null
        try {
            $health = Invoke-WebRequest -Uri "$($apiServers[$Node])/healthz" -Headers $apiHeaders `
                -TimeoutSec 2 -SkipHttpErrorCheck -MaximumRedirection 0
        }
        catch {
            $lastResult = "transport error $($_.Exception.GetType().Name)"
        }
        if ($null -ne $health) {
            if ($health.StatusCode -eq 200) {
                Write-Host "READY node=$Node"
                return
            }
            $lastResult = "HTTP $($health.StatusCode)"
            Assert-Lab ($health.StatusCode -eq 503) "Node $Node readiness returned unexpected $lastResult."
        }
        Start-Sleep -Milliseconds 250
    }
    Stop-Lab "Node $Node did not become healthy within $ReadyTimeoutSeconds seconds (last result: $lastResult)."
}

function Invoke-LabJson([string]$Node, [string]$Method, [string]$Route, [string]$Body) {
    $parameters = @{
        Uri = "$($apiServers[$Node])$Route"
        Headers = $apiHeaders
        Method = $Method
        TimeoutSec = 10
        SkipHttpErrorCheck = $true
        MaximumRedirection = 0
        Verbose = $false
        Debug = $false
    }
    if ($PSBoundParameters.ContainsKey('Body')) {
        $parameters.ContentType = 'application/json'
        $parameters.Body = $Body
    }

    try {
        $response = Invoke-WebRequest @parameters
    }
    catch {
        Stop-Lab "Node $Node $Method $Route failed ($($_.Exception.GetType().Name))."
    }
    Assert-Lab ($response.StatusCode -eq 200) "Node $Node $Method $Route returned HTTP $($response.StatusCode), expected 200."

    try {
        $json = $response.Content | ConvertFrom-Json -AsHashtable
    }
    catch {
        Stop-Lab "Node $Node $Method $Route returned invalid JSON."
    }
    Assert-Lab ($json -is [System.Collections.IDictionary]) "Node $Node $Method $Route did not return a JSON object."
    return @{ Headers = $response.Headers; Body = $json }
}

function Test-Counters([string]$Phase, [string]$Node, [int]$Received, [int]$EndpointRuns, [int]$SourceReads) {
    $stats = (Invoke-LabJson $Node 'GET' '/lab/stats').Body
    Assert-Lab ($stats['node'] -ceq $Node) "Stats endpoint returned the wrong node for $Phase on $Node."
    $expected = [ordered]@{ received = $Received; endpointRuns = $EndpointRuns; sourceReads = $SourceReads }
    foreach ($field in $expected.Keys) {
        $actual = $stats[$field]
        $number = $actual -is [int] -or $actual -is [long]
        if (-not $number) { Stop-Lab "Phase $Phase node $Node returned an invalid $field counter." }
        Assert-Lab ($actual -eq $expected[$field]) "Phase $Phase node $Node expected $field=$($expected[$field]), received $actual. Start with a clean Compose deployment."
    }
    Write-Host "STATS phase=$Phase node=$Node received=$Received endpointRuns=$EndpointRuns sourceReads=$SourceReads"
}

function Test-Variant([string]$Phase, [string]$Node, [int]$Id, [string]$View, [int]$Version, [string]$GeneratedBy) {
    $response = Invoke-LabJson $Node 'GET' "/products/${Id}?view=$View"
    $product = $response.Body
    $label = "Phase $Phase node $Node product $Id $View"
    Assert-Lab ($product['id'] -eq $Id -and $product['version'] -eq $Version) "$label returned an unexpected product ID or version."
    Assert-Lab (-not [string]::IsNullOrWhiteSpace($product['name'])) "$label did not return a product name."
    if ($Id -eq 1 -and $Version -eq 2) {
        Assert-Lab ($product['name'] -ceq $updatedName) "$label did not return the updated name."
    }
    if ($View -eq 'detail') {
        Assert-Lab (-not [string]::IsNullOrWhiteSpace($product['description'])) "$label did not return a description."
    }
    else {
        Assert-Lab (-not $product.ContainsKey('description')) "$label unexpectedly returned a description."
    }

    $cacheControl = $response.Headers['Cache-Control'] -join ','
    Assert-Lab ($cacheControl -match '(^|,)\s*no-store\s*(,|$)') "$label did not return Cache-Control: no-store."
    $sourceNode = $response.Headers['X-Generated-By'] -join ','
    Assert-Lab ($sourceNode -ceq $GeneratedBy) "$label was not generated by node $GeneratedBy."
    $generation = $response.Headers['X-Generation-Id'] -join ','
    Assert-Lab (-not [string]::IsNullOrWhiteSpace($generation)) "$label did not return X-Generation-Id."

    Write-Host "CHECK phase=$Phase serve=$Node product=$Id view=$View version=$Version generatedBy=$GeneratedBy"
    return $generation
}

foreach ($node in 'A', 'B') {
    $uri = $null
    Assert-Lab ([Uri]::TryCreate($apiServers[$node], [UriKind]::Absolute, [ref]$uri)) "Base URL for $node must be an absolute address."
    Assert-Lab ($uri.Scheme -in 'http', 'https' -and -not ($uri.UserInfo -or $uri.Query -or $uri.Fragment)) "Base URL for $node must use HTTP or HTTPS without credentials, a query or a fragment."
    Wait-LabReady $node
    Test-Counters 'clean' $node 0 0 0
}

$views = 'summary', 'detail'
$initial = @{}
foreach ($id in 1, 2) {
    foreach ($view in $views) {
        $initial["$id/$view"] = Test-Variant 'warm' 'A' $id $view 1 'A'
    }
}
Assert-Lab (@($initial.Values | Sort-Object -Unique -CaseSensitive).Count -eq 4) 'Initial responses did not have four distinct generation IDs.'
Test-Counters 'warm' 'A' 4 4 4

foreach ($id in 1, 2) {
    foreach ($view in $views) {
        $generation = Test-Variant 'shared' 'B' $id $view 1 'A'
        Assert-Lab ($generation -ceq $initial["$id/$view"]) "B did not reuse the original generation for product $id $view."
    }
}
Test-Counters 'shared' 'B' 4 0 0

$patchBody = @{ name = $updatedName } | ConvertTo-Json -Compress
$updated = (Invoke-LabJson 'A' 'PATCH' '/products/1' $patchBody).Body
Assert-Lab ($updated['id'] -eq 1 -and $updated['version'] -eq 2 -and $updated['name'] -ceq $updatedName) 'PATCH on A did not return the updated product at version 2.'
Write-Host 'UPDATE node=A product=1 version=2'
Test-Counters 'after-patch' 'A' 4 4 4

$rebuilt = @{}
foreach ($view in $views) {
    $generation = Test-Variant 'rebuilt' 'B' 1 $view 2 'B'
    Assert-Lab ($generation -cnotin $initial.Values) "B did not generate a new response for product 1 $view."
    $rebuilt[$view] = $generation
}
Assert-Lab ($rebuilt['summary'] -cne $rebuilt['detail']) 'The two rebuilt variants shared a generation ID.'
Test-Counters 'rebuilt' 'B' 6 2 2

foreach ($view in $views) {
    $generation = Test-Variant 'untouched' 'B' 2 $view 1 'A'
    Assert-Lab ($generation -ceq $initial["2/$view"]) "Updating product 1 evicted product 2 $view."
}
Test-Counters 'untouched' 'B' 8 2 2

foreach ($view in $views) {
    $generation = Test-Variant 'backflow' 'A' 1 $view 2 'B'
    Assert-Lab ($generation -ceq $rebuilt[$view]) "A did not reuse the generation rebuilt on B for product 1 $view."
}
Test-Counters 'backflow' 'A' 6 4 4

Write-Host 'PASS Redis Output Cache verification.'
