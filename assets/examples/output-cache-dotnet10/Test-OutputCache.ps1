#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5137'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$apiBase = $BaseUrl.TrimEnd('/')
$updatedName = 'Mechanical Keyboard Pro'
$tableRow = '{0,-28} {1,7} {2,9} {3,14} {4,13}'

function Stop-Lab([string]$Message) {
    [Console]::Error.WriteLine("FAIL $Message")
    exit 1
}

function Assert-Test([bool]$Condition, [string]$Message) {
    if (-not $Condition) { Stop-Lab $Message }
}

function Invoke-LabJson([string]$Method, [string]$Route, [string]$Body) {
    $parameters = @{
        Uri = "$apiBase$Route"
        Method = $Method
        SkipHttpErrorCheck = $true
        TimeoutSec = 5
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
        Stop-Lab "$Method $Route could not reach the lab. Ensure the app is running."
    }
    Assert-Test ($response.StatusCode -eq 200) "$Method $Route returned HTTP $($response.StatusCode), expected 200."

    try {
        $json = $response.Content | ConvertFrom-Json -AsHashtable
    }
    catch {
        Stop-Lab "$Method $Route did not return valid JSON."
    }
    return @{ Headers = $response.Headers; Body = $json }
}

function Test-ProductGet([string]$Step, [int]$Id, [string]$View, [int]$Version, [int[]]$Expected) {
    $response = Invoke-LabJson 'GET' "/products/${Id}?view=$View"
    $product = $response.Body
    Assert-Test ($product['id'] -eq $Id -and $product['version'] -eq $Version) "$Step returned an unexpected product ID or version."
    Assert-Test (-not [string]::IsNullOrWhiteSpace($product['name'])) "$Step did not return a product name."
    if ($Id -eq 1 -and $Version -eq 2) {
        Assert-Test ($product['name'] -ceq $updatedName) "$Step did not return the updated product name."
    }
    if ($View -eq 'detail') {
        Assert-Test (-not [string]::IsNullOrWhiteSpace($product['description'])) "$Step did not return a description."
    }
    else {
        Assert-Test (-not $product.ContainsKey('description')) "$Step unexpectedly returned a description."
    }

    $policy = $response.Headers['Cache-Control'] -join ', '
    Assert-Test ($policy -eq 'no-store') "$Step did not return Cache-Control: no-store."
    $execution = $response.Headers['X-Endpoint-Execution'] -join ', '
    Assert-Test (-not [string]::IsNullOrWhiteSpace($execution)) "$Step did not return X-Endpoint-Execution."

    $stats = (Invoke-LabJson 'GET' "/lab/stats/$Id").Body
    foreach ($index in 0..2) {
        $field = @('received', 'endpointRuns', 'sourceReads')[$index]
        $actual = $stats[$field]
        Assert-Test ($actual -eq $Expected[$index]) "$Step expected $field=$($Expected[$index]), received $actual. Use a freshly restarted app."
    }
    Write-Host ($tableRow -f $Step, $Version, $stats['received'], $stats['endpointRuns'], $stats['sourceReads'])
    return $execution
}

$uri = $null
Assert-Test ([Uri]::TryCreate($apiBase, [UriKind]::Absolute, [ref]$uri)) 'BaseUrl must be an absolute HTTP or HTTPS address.'
Assert-Test ($uri.Scheme -in @('http', 'https')) 'BaseUrl must use HTTP or HTTPS.'
Assert-Test (-not ($uri.UserInfo -or $uri.Query -or $uri.Fragment)) 'BaseUrl must not contain credentials, a query or a fragment.'

Write-Host ($tableRow -f 'Step', 'Version', 'Received', 'Endpoint runs', 'Source reads')
$summary = Test-ProductGet 'P1 summary initial' 1 'summary' 1 @(1, 1, 1)
$repeat = Test-ProductGet 'P1 summary repeat' 1 'summary' 1 @(2, 1, 1)
Assert-Test ($repeat -ceq $summary) 'The summary cache hit changed X-Endpoint-Execution.'
$detail = Test-ProductGet 'P1 detail initial' 1 'detail' 1 @(3, 2, 1)
Assert-Test ($detail -cne $summary) 'Summary and detail shared the same endpoint execution.'
$repeat = Test-ProductGet 'P1 detail repeat' 1 'detail' 1 @(4, 2, 1)
Assert-Test ($repeat -ceq $detail) 'The detail cache hit changed X-Endpoint-Execution.'

$otherProduct = Test-ProductGet 'P2 summary initial' 2 'summary' 1 @(1, 1, 1)
$shortLived = Test-ProductGet 'P3 summary initial' 3 'summary' 1 @(1, 1, 1)
$repeat = Test-ProductGet 'P3 summary repeat' 3 'summary' 1 @(2, 1, 1)
Assert-Test ($repeat -ceq $shortLived) 'The short-lived response did not hit before its TTL.'
Start-Sleep -Milliseconds 4700
$afterExpiry = Test-ProductGet 'P3 after output expiry' 3 'summary' 1 @(3, 2, 1)
Assert-Test ($afterExpiry -cne $shortLived) 'Output expiration did not create a new endpoint execution.'

$renameBody = @{ name = $updatedName } | ConvertTo-Json -Compress
$renamed = (Invoke-LabJson 'PATCH' '/products/1' $renameBody).Body
Assert-Test ($renamed['id'] -eq 1 -and $renamed['version'] -eq 2 -and $renamed['name'] -ceq $updatedName) 'PATCH did not return product 1 with the updated name and version.'
Write-Host 'PATCH P1 -> HTTP 200, version 2'

$newSummary = Test-ProductGet 'P1 summary after PATCH' 1 'summary' 2 @(5, 3, 2)
$newDetail = Test-ProductGet 'P1 detail after PATCH' 1 'detail' 2 @(6, 4, 2)
Assert-Test ($newSummary -cne $summary -and $newDetail -cne $detail) 'PATCH did not replace both response variants.'
$repeat = Test-ProductGet 'P1 new summary repeat' 1 'summary' 2 @(7, 4, 2)
Assert-Test ($repeat -ceq $newSummary) 'The new summary was not reused.'
$repeat = Test-ProductGet 'P1 new detail repeat' 1 'detail' 2 @(8, 4, 2)
Assert-Test ($repeat -ceq $newDetail) 'The new detail was not reused.'
$repeat = Test-ProductGet 'P2 summary after P1 PATCH' 2 'summary' 1 @(2, 1, 1)
Assert-Test ($repeat -ceq $otherProduct) 'Product 1 eviction also removed product 2.'

Write-Host 'PASS Output Cache verification.'
