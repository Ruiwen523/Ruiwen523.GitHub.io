#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateRange(5, 600)]
    [int]$ExpiryTimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$addressA = 'http://127.0.0.1:5081'
$addressB = 'http://127.0.0.1:5082'
$cookieName = 'RedisMultiAp.Auth'

function Stop-Test([string]$Message) {
    [Console]::Error.WriteLine("FAIL $Message")
    exit 1
}

function Invoke-Api {
    param(
        [string]$Address,
        [string]$Path,
        [string]$Method = 'GET',
        [string]$Cookie,
        [string]$Body
    )

    $request = [System.Net.Http.HttpRequestMessage]::new($Method, "$Address$Path")
    try {
        if ($Method -eq 'POST') {
            [void]$request.Headers.TryAddWithoutValidation('X-Demo-Request', '1')
        }
        if ($Cookie) {
            [void]$request.Headers.TryAddWithoutValidation('Cookie', $Cookie)
        }
        if ($Body) {
            $request.Content = [System.Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
        }

        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $status = [int]$response.StatusCode
            $identity = $null
            $issuedCookie = $null

            if ($Path -eq '/me' -and $status -eq 200) {
                $responseBody = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $identity = ConvertFrom-Json -InputObject $responseBody
            }
            if ($Path -eq '/login' -and $status -eq 204 -and $response.Headers.Contains('Set-Cookie')) {
                foreach ($header in $response.Headers.GetValues('Set-Cookie')) {
                    $pair = ($header -split ';', 2)[0]
                    if ($pair.StartsWith("$cookieName=", [StringComparison]::Ordinal) -and
                        $pair.Length -gt ($cookieName.Length + 1)) {
                        $issuedCookie = $pair
                        break
                    }
                }
            }

            return [pscustomobject]@{ Status = $status; Identity = $identity; Cookie = $issuedCookie }
        } finally {
            $response.Dispose()
        }
    } finally {
        $request.Dispose()
    }
}

function Confirm-Status($Result, [int]$Expected, [string]$Step) {
    if ($Result.Status -ne $Expected) {
        Stop-Test "$Step expected HTTP $Expected, received HTTP $($Result.Status)."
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
    Confirm-Status $login 204 'Login on AP A'
    if (-not $login.Cookie) { Stop-Test 'Login did not issue the expected session cookie.' }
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
    Confirm-Status $freshLogin 204 'Fresh login on AP A'
    if (-not $freshLogin.Cookie) { Stop-Test 'Fresh login did not issue the expected session cookie.' }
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

    Write-Host 'PASS Login flow verified'
} catch {
    Stop-Test "Unexpected error during $step."
} finally {
    $client.Dispose()
}
