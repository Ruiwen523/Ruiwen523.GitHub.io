[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$LabRoot)

$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathRooted($LabRoot)) { throw 'LabRoot must be an absolute path.' }
$LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\', '/')
. ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $LabRoot 'tools/Common.ps1'))))

try {
    $LabRoot = Resolve-LabPath $LabRoot
    Assert-LabMarker $LabRoot
    $settings = Get-Content -LiteralPath (Join-Path $LabRoot 'lab-settings.json') -Raw | ConvertFrom-Json
    if ($settings.schemaVersion -ne 1 -or (Resolve-LabPath $settings.labRoot) -ne $LabRoot) { throw 'The settings do not belong to this lab.' }
    $records = @()
    $live = @{}
    $storedRecords = @(Get-LabRuntime -LabRoot $LabRoot)
    foreach ($role in @('GitDaemon', 'Controller', 'Agent')) {
        $matching = @($storedRecords | Where-Object { $null -ne $_ -and $_.role -eq $role })
        if ($matching.Count -gt 1) { throw "Multiple $role records exist. Inspect runtime-processes.json first." }
        if ($matching.Count -eq 1) {
            $process = Get-LabManagedProcess -Record $matching[0] -Settings $settings
            if ($null -ne $process) { $live[$role] = $process; $records += $matching[0] }
        }
    }
    $controllerId = 0
    $daemonId = 0
    if ($live.ContainsKey('Controller')) { $controllerId = $live.Controller.Id }
    if ($live.ContainsKey('GitDaemon')) { $daemonId = $live.GitDaemon.Id }
    Assert-LabPort -Port ([int]$settings.controllerPort) -AllowedProcessId $controllerId
    Assert-LabPort -Port ([int]$settings.gitPort) -AllowedProcessId $daemonId

    foreach ($directory in @('logs', 'agent', 'cache/war')) { New-Item -ItemType Directory -Path (Join-Path $LabRoot $directory) -Force | Out-Null }
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    $suffix = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
    if (-not $live.ContainsKey('GitDaemon')) {
        $record = Start-LabService -LabRoot $LabRoot -Role GitDaemon -Executable $settings.gitDaemonPath -Arguments @('--listen=127.0.0.1', '--port=9418', '--reuseaddr', '--export-all', ('--base-path=' + (Join-Path $LabRoot 'git'))) -Suffix $suffix
        $records += $record
        $live.GitDaemon = Get-Process -Id ([int]$record.pid)
        Save-LabRuntime -LabRoot $LabRoot -Processes $records
    }
    if (-not $live.ContainsKey('Controller')) {
        $record = Start-LabService -LabRoot $LabRoot -Role Controller -Executable $settings.javaPath -Arguments @('-Djenkins.install.runSetupWizard=false', '-jar', $settings.warPath, '--httpListenAddress=127.0.0.1', '--httpPort=8080', ('--webroot=' + (Join-Path $LabRoot 'cache/war'))) -Suffix $suffix
        $records += $record
        $live.Controller = Get-Process -Id ([int]$record.pid)
        Save-LabRuntime -LabRoot $LabRoot -Processes $records
    }
    Wait-LabCondition -Deadline $deadline -Description 'authenticated controller bootstrap' -Condition {
        try {
            $headers = Get-LabAuthHeaders -LabRoot $LabRoot
            $response = Invoke-WebRequest -Uri ($settings.jenkinsUrl + 'api/json') -Headers $headers -UseBasicParsing -TimeoutSec 3
            return ($response.StatusCode -eq 200 -and (Test-Path -LiteralPath (Join-Path $LabRoot 'secrets/api-token.txt')) -and (Test-Path -LiteralPath (Join-Path $LabRoot 'secrets/agent.args')))
        } catch { return $false }
    }
    Protect-LabSecrets -Directory (Join-Path $LabRoot 'secrets')
    if (-not $live.ContainsKey('Agent')) {
        $headers = Get-LabAuthHeaders -LabRoot $LabRoot
        $agentJar = Join-Path $LabRoot 'agent/agent.jar'
        Invoke-WebRequest -Uri ($settings.jenkinsUrl + 'jnlpJars/agent.jar') -Headers $headers -OutFile $agentJar -UseBasicParsing -TimeoutSec 15
        $agentBytes = [IO.File]::ReadAllBytes($agentJar)
        if ($agentBytes.Length -lt 4 -or $agentBytes[0] -ne 0x50 -or $agentBytes[1] -ne 0x4b) { throw 'The authenticated agent.jar response is not a JAR file.' }
        $record = Start-LabService -LabRoot $LabRoot -Role Agent -Executable $settings.javaPath -Arguments @(('@' + (Join-Path $LabRoot 'secrets/agent.args'))) -Suffix $suffix
        $records += $record
        $live.Agent = Get-Process -Id ([int]$record.pid)
        Save-LabRuntime -LabRoot $LabRoot -Processes $records
    }
    Wait-LabCondition -Deadline $deadline -Description 'the windows-dotnet agent to become online' -Condition {
        try {
            $headers = Get-LabAuthHeaders -LabRoot $LabRoot
            $computer = Invoke-RestMethod -Uri ($settings.jenkinsUrl + 'computer/' + $settings.agentName + '/api/json?tree=offline') -Headers $headers -TimeoutSec 3
            return ($computer.offline -eq $false)
        } catch { return $false }
    }
    Save-LabRuntime -LabRoot $LabRoot -Processes $records
    Write-Host "Jenkins is authenticated and the dedicated agent is online: $($settings.jenkinsUrl)"
    Write-Host 'Existing matching processes were reused. Credentials remain in LabRoot/secrets.'
    exit 0
} catch { Write-Error -Message $_ -ErrorAction Continue; exit 1 }
