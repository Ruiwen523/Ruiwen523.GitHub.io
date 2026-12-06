#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateRange(5, 600)]
    [int]$ExpiryTimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$portA = if ($env:AP_A_PORT) { [int]$env:AP_A_PORT } else { 5081 }
$portB = if ($env:AP_B_PORT) { [int]$env:AP_B_PORT } else { 5082 }
$addressA = "http://127.0.0.1:$portA"
$addressB = "http://127.0.0.1:$portB"
$cookieName = 'SqlServerMultiAp.Auth'

function Stop-Test([string]$Message) {
    [Console]::Error.WriteLine("FAIL $Message")
    exit 1
}

function New-ApiRequest {
    param(
        [string]$Address,
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Cookie,
        [string]$Body
    )

    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$Address$Path")
    if ($Method -eq 'POST') {
        [void]$request.Headers.TryAddWithoutValidation('X-Demo-Request', '1')
    }
    if ($Cookie) {
        [void]$request.Headers.TryAddWithoutValidation('Cookie', $Cookie)
    }
    if ($Body) {
        $request.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
    }
    return $request
}

function Read-ApiResponse($Response, [string]$Path) {
    $status = [int]$Response.StatusCode
    $identity = $null
    $issuedCookie = $null

    if ($Path -eq '/me' -and $status -eq 200) {
        $responseBody = $Response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $identity = ConvertFrom-Json -InputObject $responseBody
    }
    if ($Path -eq '/login' -and $status -eq 204 -and $Response.Headers.Contains('Set-Cookie')) {
        foreach ($header in $Response.Headers.GetValues('Set-Cookie')) {
            $pair = ($header -split ';', 2)[0]
            if ($pair.StartsWith("$cookieName=", [StringComparison]::Ordinal) -and
                $pair.Length -gt ($cookieName.Length + 1)) {
                $issuedCookie = $pair
                break
            }
        }
    }

    return [pscustomobject]@{ Status = $status; Identity = $identity; Cookie = $issuedCookie }
}

function Invoke-Api {
    param(
        [string]$Address,
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Cookie,
        [string]$Body
    )

    $request = New-ApiRequest @PSBoundParameters
    try {
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            return Read-ApiResponse $response $Path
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
        [void][System.Threading.Tasks.Task]::WhenAll([System.Threading.Tasks.Task[]]@($taskA, $taskB)).GetAwaiter().GetResult()
        return [pscustomobject]@{
            A = Read-ApiResponse $taskA.Result $RequestA.RequestUri.AbsolutePath
            B = Read-ApiResponse $taskB.Result $RequestB.RequestUri.AbsolutePath
        }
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

function Confirm-Status($Result, [int]$Expected, [string]$Step) {
    if ($Result.Status -ne $Expected) {
        Stop-Test "$Step expected HTTP $Expected, received HTTP $($Result.Status)."
    }
}

function Confirm-Login($Result, [string]$Step) {
    Confirm-Status $Result 204 $Step
    if (-not $Result.Cookie) {
        Stop-Test "$Step did not issue the expected session cookie."
    }
}

function Confirm-Identity($Result, [string]$Instance, [string]$Step) {
    Confirm-Status $Result 200 $Step
    if ($Result.Identity.username -cne 'demo' -or $Result.Identity.instance -cne $Instance) {
        Stop-Test "$Step returned an unexpected identity or instance."
    }
}

function Wait-ApiReady([string]$Address, [string]$Instance) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $result = $null
        try {
            $result = Invoke-Api -Address $Address -Path '/readyz'
        } catch [System.Net.Http.HttpRequestException], [System.OperationCanceledException] {
            # A container may be unreachable while starting.
        }

        if ($result.Status -eq 200) {
            return
        }
        if ($result -and $result.Status -ne 503) {
            Stop-Test "AP $Instance readiness returned HTTP $($result.Status)."
        }
        Start-Sleep -Milliseconds 500
    } while ($timer.Elapsed.TotalSeconds -lt 25)

    Stop-Test "AP $Instance did not become ready within 25 seconds."
}

function Restart-InstanceA {
    $startInfo = [Diagnostics.ProcessStartInfo]::new('docker')
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('compose', 'restart', '--timeout', '2', 'ap-a')) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $process.BeginOutputReadLine()
        $process.BeginErrorReadLine()
        if (-not $process.WaitForExit(20000)) {
            $process.Kill($true)
            Stop-Test 'Docker Compose restart did not return within 20 seconds.'
        }
        if ($process.ExitCode -ne 0) {
            Stop-Test "Docker Compose could not restart AP A (exit $($process.ExitCode))."
        }
    } finally {
        $process.Dispose()
    }
}

if ([string]::IsNullOrWhiteSpace($env:DEMO_PASSWORD)) {
    Stop-Test 'Set DEMO_PASSWORD to the synthetic password used by this Compose instance.'
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
# Keep cookies private and send only the saved value chosen for each request.
$handler.UseCookies = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(3)
$credentials = @{ username = 'demo'; password = $env:DEMO_PASSWORD } | ConvertTo-Json -Compress

$step = 'initial readiness check'
try {
    Wait-ApiReady $addressA A
    Wait-ApiReady $addressB B

    $step = 'anonymous requests'
    Confirm-Status (Invoke-Api -Address $addressA -Path '/me') 401 'Anonymous AP A'
    Confirm-Status (Invoke-Api -Address $addressB -Path '/me') 401 'Anonymous AP B'
    Write-Host 'PASS Anonymous requests on AP A and AP B: HTTP 401'

    $step = 'login on AP A'
    $login = Invoke-Api -Address $addressA -Path '/login' -Method POST -Body $credentials
    Confirm-Login $login 'Login on AP A'
    $savedCookie = $login.Cookie
    Write-Host 'PASS Login on AP A: HTTP 204'

    $step = 'shared login on AP B'
    $identity = Invoke-Api -Address $addressB -Path '/me' -Cookie $savedCookie
    Confirm-Identity $identity B 'Shared login on AP B'
    Write-Host 'PASS Same session on AP B: HTTP 200'

    $step = 'AP A restart'
    Restart-InstanceA
    Wait-ApiReady $addressA A
    $identity = Invoke-Api -Address $addressA -Path '/me' -Cookie $savedCookie
    Confirm-Identity $identity A 'Session after AP A restart'
    Write-Host 'PASS Same session after AP A restart: HTTP 200'

    $step = 'logout on AP B'
    $logout = Invoke-Api -Address $addressB -Path '/logout' -Method POST -Cookie $savedCookie
    Confirm-Status $logout 204 'Logout on AP B'
    Write-Host 'PASS Logout on AP B: HTTP 204'

    $step = 'rejection of the prior session'
    Confirm-Status (Invoke-Api -Address $addressA -Path '/me' -Cookie $savedCookie) 401 'Prior session on AP A'
    Write-Host 'PASS Prior session rejected on AP A: HTTP 401'

    $step = 'fresh login on AP A'
    $freshLogin = Invoke-Api -Address $addressA -Path '/login' -Method POST -Body $credentials
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Confirm-Login $freshLogin 'Fresh login on AP A'
    $identity = Invoke-Api -Address $addressA -Path '/me' -Cookie $freshLogin.Cookie
    Confirm-Identity $identity A 'Fresh session on AP A'
    Write-Host 'PASS Fresh session on AP A: HTTP 204 login, HTTP 200 authenticated'

    $step = 'server-side session expiry'
    while ($timer.Elapsed.TotalSeconds -lt $ExpiryTimeoutSeconds) {
        Start-Sleep -Seconds 1
        # Send the saved value even past its browser expiration time.
        $identity = Invoke-Api -Address $addressA -Path '/me' -Cookie $freshLogin.Cookie
        if ($identity.Status -eq 401) {
            $elapsed = [Math]::Round($timer.Elapsed.TotalSeconds, 1)
            Write-Host "PASS Expired session rejected with the same cookie: HTTP 401 (${elapsed}s)"
            break
        }
        Confirm-Identity $identity A 'Session before expiry'
    }
    if ($identity.Status -ne 401) {
        Stop-Test "Session did not expire within $ExpiryTimeoutSeconds seconds. Check SESSION_TTL_SECONDS in Compose."
    }

    $step = 'prior login before replacement'
    $priorLogin = Invoke-Api -Address $addressA -Path '/login' -Method POST -Body $credentials
    Confirm-Login $priorLogin 'Prior login on AP A'
    Confirm-Identity (Invoke-Api -Address $addressB -Path '/me' -Cookie $priorLogin.Cookie) B 'Prior session on AP B'
    Write-Host 'PASS Prior session before replacement: HTTP 200'

    $step = 'concurrent logins'
    $requestA = New-ApiRequest -Address $addressA -Path '/login' -Method POST -Body $credentials
    $requestB = New-ApiRequest -Address $addressB -Path '/login' -Method POST -Body $credentials
    $concurrent = Invoke-ConcurrentApi $requestA $requestB
    Confirm-Login $concurrent.A 'Concurrent login on AP A'
    Confirm-Login $concurrent.B 'Concurrent login on AP B'
    if ($concurrent.A.Cookie -ceq $concurrent.B.Cookie) {
        Stop-Test 'Concurrent logins issued identical session cookies.'
    }
    Write-Host 'PASS Concurrent logins on AP A and AP B: HTTP 204 / 204'

    $step = 'prior session after replacement'
    Confirm-Status (Invoke-Api -Address $addressA -Path '/me' -Cookie $priorLogin.Cookie) 401 'Replaced prior session on AP A'
    Confirm-Status (Invoke-Api -Address $addressB -Path '/me' -Cookie $priorLogin.Cookie) 401 'Replaced prior session on AP B'
    Write-Host 'PASS Prior session rejected after replacement on AP A and AP B: HTTP 401'

    $step = 'single current session after concurrent logins'
    $probeA = Invoke-Api -Address $addressA -Path '/me' -Cookie $concurrent.A.Cookie
    $probeB = Invoke-Api -Address $addressA -Path '/me' -Cookie $concurrent.B.Cookie
    if ($probeA.Status -eq 200 -and $probeB.Status -eq 401) {
        Confirm-Identity $probeA A 'Current session on AP A'
        $currentCookie = $concurrent.A.Cookie
        $staleCookie = $concurrent.B.Cookie
    } elseif ($probeA.Status -eq 401 -and $probeB.Status -eq 200) {
        Confirm-Identity $probeB A 'Current session on AP A'
        $currentCookie = $concurrent.B.Cookie
        $staleCookie = $concurrent.A.Cookie
    } else {
        Stop-Test "Expected only one concurrent session on AP A, received HTTP $($probeA.Status) / $($probeB.Status)."
    }
    Confirm-Identity (Invoke-Api -Address $addressB -Path '/me' -Cookie $currentCookie) B 'Current session on AP B'
    Confirm-Status (Invoke-Api -Address $addressB -Path '/me' -Cookie $staleCookie) 401 'Stale session on AP B'
    Write-Host 'PASS Exactly one concurrent session valid on both APs: HTTP 200 / 401'

    $step = 'stale logout after concurrent logins'
    $logout = Invoke-Api -Address $addressB -Path '/logout' -Method POST -Cookie $staleCookie
    Confirm-Status $logout 401 'Stale logout on AP B'
    Confirm-Identity (Invoke-Api -Address $addressA -Path '/me' -Cookie $currentCookie) A 'Current session after stale logout on AP A'
    Confirm-Identity (Invoke-Api -Address $addressB -Path '/me' -Cookie $currentCookie) B 'Current session after stale logout on AP B'
    Write-Host 'PASS Stale logout: HTTP 401, current session still HTTP 200 on both APs'

    $step = 'concurrent logout and replacement login'
    $requestA = New-ApiRequest -Address $addressA -Path '/logout' -Method POST -Cookie $currentCookie
    $requestB = New-ApiRequest -Address $addressB -Path '/login' -Method POST -Body $credentials
    $replacement = Invoke-ConcurrentApi $requestA $requestB
    if ($replacement.A.Status -notin 204, 401) {
        Stop-Test "Concurrent logout expected HTTP 204 or 401, received HTTP $($replacement.A.Status)."
    }
    Confirm-Login $replacement.B 'Replacement login on AP B'
    Confirm-Status (Invoke-Api -Address $addressA -Path '/me' -Cookie $currentCookie) 401 'Replaced session on AP A'
    Confirm-Identity (Invoke-Api -Address $addressA -Path '/me' -Cookie $replacement.B.Cookie) A 'Replacement session on AP A'
    Confirm-Identity (Invoke-Api -Address $addressB -Path '/me' -Cookie $replacement.B.Cookie) B 'Replacement session on AP B'
    Write-Host "PASS Concurrent logout and replacement: logout HTTP $($replacement.A.Status), login HTTP 204, replacement HTTP 200 on both APs"

    $step = 'closing the final test session'
    $logout = Invoke-Api -Address $addressB -Path '/logout' -Method POST -Cookie $replacement.B.Cookie
    Confirm-Status $logout 204 'Final logout on AP B'
    Write-Host 'PASS Login flow verified'
} catch {
    Stop-Test "Unexpected error during $step."
} finally {
    $client.Dispose()
}
