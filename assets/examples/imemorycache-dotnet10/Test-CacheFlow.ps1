#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5131',
    [int]$ReadyTimeoutSeconds = 20
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$script:FailureText = 'Unexpected verification failure.'

function Stop-Test([string]$Message) {
    # Keep failure output controlled: never echo request URLs, response bodies or native exception details.
    $script:FailureText = $Message
    throw [InvalidOperationException]::new('Cache verification failed.')
}

function Assert-Test([bool]$Condition, [string]$Message) {
    if (-not $Condition) { Stop-Test $Message }
}

function Invoke-ProductRead([int]$ProductId) {
    try {
        $response = Invoke-RestMethod -Uri "$script:ApiBase/products/$ProductId" -Method Get `
            -StatusCodeVariable readStatus -TimeoutSec 5 -Verbose:$false -Debug:$false
    }
    catch {
        Stop-Test 'Product read request failed.'
    }
    Assert-Test ([int]$readStatus -eq 200) 'Product read did not return HTTP 200.'
    return $response
}

function Assert-ProductRead {
    param(
        [object]$Response,
        [int]$ProductId,
        [string]$Cache,
        [long]$Reads,
        [int]$Version,
        [string]$Name,
        [string]$Context
    )

    Assert-Test ($null -ne $Response) "$Context returned no JSON object."
    foreach ($property in 'product', 'cache', 'sourceReads') {
        Assert-Test ($null -ne $Response.PSObject.Properties[$property]) "$Context returned an unexpected response shape."
    }
    Assert-Test ($null -ne $Response.product) "$Context returned no product."
    foreach ($property in 'id', 'name', 'version') {
        Assert-Test ($null -ne $Response.product.PSObject.Properties[$property]) "$Context returned an unexpected product shape."
    }
    Assert-Test (($Response.product.id -is [int]) -or ($Response.product.id -is [long])) "$Context returned a non-integer product identity."
    Assert-Test (($Response.product.version -is [int]) -or ($Response.product.version -is [long])) "$Context returned a non-integer version."
    Assert-Test (($Response.sourceReads -is [int]) -or ($Response.sourceReads -is [long])) "$Context returned a non-integer read count."
    Assert-Test ($Response.product.id -eq $ProductId) "$Context returned the wrong sample product."
    Assert-Test ($Response.product.name -ceq $Name) "$Context returned an unexpected product name."
    Assert-Test ($Response.product.version -eq $Version) "$Context returned an unexpected product version."
    Assert-Test ($Response.cache -ceq $Cache) "$Context returned an unexpected cache state."
    Assert-Test ($Response.sourceReads -eq $Reads) "$Context returned an unexpected source read count; use a freshly restarted app."
}

function Wait-Until([System.Diagnostics.Stopwatch]$Clock, [double]$Seconds) {
    # Anchor to elapsed time, rather than accumulating the duration of HTTP requests in fixed sleeps.
    while ($Clock.Elapsed.TotalSeconds -lt $Seconds) {
        $remaining = $Seconds - $Clock.Elapsed.TotalSeconds
        Start-Sleep -Milliseconds ([int][Math]::Ceiling($remaining * 1000))
    }
}

function Assert-HttpStatus([string]$RelativePath, [string]$Method, [int]$ExpectedStatus, [string]$Body = '') {
    try {
        $parameters = @{
            Uri = "$script:ApiBase$RelativePath"
            Method = $Method
            SkipHttpErrorCheck = $true
            TimeoutSec = 5
            Verbose = $false
            Debug = $false
        }
        if ($Body.Length -gt 0) {
            $parameters.ContentType = 'application/json'
            $parameters.Body = $Body
        }
        $response = Invoke-WebRequest @parameters
    }
    catch {
        Stop-Test 'Error-response verification request failed.'
    }
    Assert-Test ([int]$response.StatusCode -eq $ExpectedStatus) 'An error-response status did not match the expected value.'
}

try {
    $uri = $null
    Assert-Test ([Uri]::TryCreate($BaseUrl, [UriKind]::Absolute, [ref]$uri)) 'BaseUrl must be an absolute HTTP or HTTPS address.'
    Assert-Test ($uri.Scheme -in @('http', 'https')) 'BaseUrl must use HTTP or HTTPS.'
    Assert-Test ([string]::IsNullOrEmpty($uri.UserInfo) -and [string]::IsNullOrEmpty($uri.Query) -and [string]::IsNullOrEmpty($uri.Fragment)) 'BaseUrl must not contain credentials, a query or a fragment.'
    Assert-Test ($ReadyTimeoutSeconds -ge 1 -and $ReadyTimeoutSeconds -le 120) 'ReadyTimeoutSeconds must be between 1 and 120.'
    $script:ApiBase = $BaseUrl.TrimEnd('/')

    $ready = $false
    $readiness = [System.Diagnostics.Stopwatch]::StartNew()
    while ($readiness.Elapsed.TotalSeconds -lt $ReadyTimeoutSeconds) {
        try {
            $health = Invoke-WebRequest -Uri "$script:ApiBase/healthz" -Method Get `
                -SkipHttpErrorCheck -TimeoutSec 2 -Verbose:$false -Debug:$false
            if ([int]$health.StatusCode -eq 200) { $ready = $true; break }
        }
        catch { # A starting app may not yet accept requests. Do not expose its address in output.
        }
        Start-Sleep -Milliseconds 200
    }
    Assert-Test $ready 'The cache lab did not become healthy before the readiness deadline.'
    Write-Host 'PASS Ready: cache lab healthy'

    $first = Invoke-ProductRead 1
    $absolute = [System.Diagnostics.Stopwatch]::StartNew()
    Assert-ProductRead $first 1 'miss' 1 1 'Mechanical Keyboard' 'Initial absolute-cache read'
    Assert-ProductRead (Invoke-ProductRead 1) 1 'hit' 1 1 'Mechanical Keyboard' 'Repeated absolute-cache read'
    Write-Host 'PASS Cache reuse: first read miss, second read hit, source reads 1'

    # Absolute TTL is 8 s: a hit at 4.5 s must not move the original deadline.
    Wait-Until $absolute 4.5
    Assert-ProductRead (Invoke-ProductRead 1) 1 'hit' 1 1 'Mechanical Keyboard' 'Absolute-cache keep-alive read'
    Wait-Until $absolute 9.25
    Assert-ProductRead (Invoke-ProductRead 1) 1 'miss' 2 1 'Mechanical Keyboard' 'Absolute-expiration read'
    Assert-ProductRead (Invoke-ProductRead 1) 1 'hit' 2 1 'Mechanical Keyboard' 'Absolute-cache refill read'
    Write-Host 'PASS Absolute expiration: hits did not extend lifetime, source reads 2'

    # Sliding TTL is 5 s. Hits at 3 s and 6.25 s remain less than 5 s apart.
    Assert-ProductRead (Invoke-ProductRead 2) 2 'miss' 1 1 'Wireless Mouse' 'Initial sliding-cache read'
    $sliding = [System.Diagnostics.Stopwatch]::StartNew()
    Wait-Until $sliding 3.0
    Assert-ProductRead (Invoke-ProductRead 2) 2 'hit' 1 1 'Wireless Mouse' 'First sliding keep-alive read'
    Wait-Until $sliding 6.25
    Assert-ProductRead (Invoke-ProductRead 2) 2 'hit' 1 1 'Wireless Mouse' 'Sliding read after the original deadline'
    $idle = [System.Diagnostics.Stopwatch]::StartNew()
    Wait-Until $idle 6.25
    Assert-ProductRead (Invoke-ProductRead 2) 2 'miss' 2 1 'Wireless Mouse' 'Sliding read after an idle interval'
    Write-Host 'PASS Sliding expiration: active hits extended lifetime, idle read missed, source reads 2'

    # Combined TTL: refresh the 5 s sliding window, then cross the 10 s absolute cap.
    Assert-ProductRead (Invoke-ProductRead 3) 3 'miss' 1 1 'USB-C Hub' 'Initial combined-cache read'
    $combined = [System.Diagnostics.Stopwatch]::StartNew()
    foreach ($deadline in 3.0, 6.0, 8.5) {
        Wait-Until $combined $deadline
        Assert-ProductRead (Invoke-ProductRead 3) 3 'hit' 1 1 'USB-C Hub' 'Combined-cache keep-alive read'
    }
    Wait-Until $combined 11.25
    Assert-ProductRead (Invoke-ProductRead 3) 3 'miss' 2 1 'USB-C Hub' 'Combined absolute-cap read'
    Write-Host 'PASS Combined expiration: active hits did not exceed absolute cap, source reads 2'

    Assert-ProductRead (Invoke-ProductRead 4) 4 'miss' 1 1 'Monitor Arm' 'Initial update-target read'
    Assert-ProductRead (Invoke-ProductRead 4) 4 'hit' 1 1 'Monitor Arm' 'Cached update-target read'
    try {
        $updated = Invoke-RestMethod -Uri "$script:ApiBase/products/4" -Method Patch `
            -ContentType 'application/json' -Body '{"name":"Monitor Arm Pro"}' `
            -StatusCodeVariable updateStatus -TimeoutSec 5 -Verbose:$false -Debug:$false
    }
    catch {
        Stop-Test 'Product update request failed.'
    }
    Assert-Test ([int]$updateStatus -eq 200) 'Product update did not return HTTP 200.'
    Assert-Test ($null -ne $updated -and $updated.id -eq 4 -and $updated.version -eq 2 -and $updated.name -ceq 'Monitor Arm Pro') 'The update response did not contain the expected product and version.'
    Assert-ProductRead (Invoke-ProductRead 4) 4 'miss' 2 2 'Monitor Arm Pro' 'Read after update invalidation'
    Assert-ProductRead (Invoke-ProductRead 4) 4 'hit' 2 2 'Monitor Arm Pro' 'Cached updated-product read'
    Write-Host 'PASS Update invalidation: next read missed with version 2 and updated name, source reads 2'

    Assert-HttpStatus '/products/999999' 'Get' 404
    Assert-HttpStatus '/products/4' 'Patch' 400 '{"name":""}'
    Assert-ProductRead (Invoke-ProductRead 4) 4 'hit' 2 2 'Monitor Arm Pro' 'Read after a rejected update'
    Write-Host 'PASS Error responses: missing product 404, invalid update 400'
    Write-Host 'PASS IMemoryCache flow verified'
    exit 0
}
catch {
    [Console]::Error.WriteLine('FAIL ' + $script:FailureText)
    exit 1
}
