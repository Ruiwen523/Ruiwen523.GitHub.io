Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# A managed terminal can leave WinPS 5.1 with a PS7-only PSModulePath. Import
# these Windows modules by their absolute manifests; do not change that variable.
if ($PSVersionTable.PSVersion.Major -eq 5) {
    $windowsModuleRoot = [IO.Path]::Combine($env:WINDIR, 'System32\WindowsPowerShell\v1.0\Modules')
    foreach ($moduleName in @('Microsoft.PowerShell.Management', 'Microsoft.PowerShell.Utility', 'Microsoft.PowerShell.Security', 'Microsoft.PowerShell.Archive', 'CimCmdlets', 'NetTCPIP')) {
        $moduleManifest = [IO.Path]::Combine($windowsModuleRoot, $moduleName, ($moduleName + '.psd1'))
        if ([IO.File]::Exists($moduleManifest)) { Import-Module -Name $moduleManifest -ErrorAction Stop }
    }
}

function Resolve-LabPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not [IO.Path]::IsPathRooted($Path)) { throw 'LabRoot must be an absolute path.' }
    $full = [IO.Path]::GetFullPath($Path).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    if ($full -eq [IO.Path]::GetPathRoot($full).TrimEnd('\')) { throw 'A drive root cannot be used as LabRoot.' }
    return $full
}

function Write-LabText {
    param([string]$Path, [string]$Text)
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-LabJson {
    param([string]$Path, $Value)
    $temporaryPath = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    Write-LabText -Path $temporaryPath -Text ($Value | ConvertTo-Json -Depth 10)
    Move-Item -LiteralPath $temporaryPath -Destination $Path -Force
}

function Assert-LabMarker {
    param([string]$LabRoot)
    $markerPath = Join-Path $LabRoot 'lab.marker'
    if (-not (Test-Path -LiteralPath $markerPath -PathType Leaf)) { throw 'This directory has no dedicated Jenkins lab.marker.' }
    $marker = Get-Content -LiteralPath $markerPath -Raw | ConvertFrom-Json
    if ($marker.kind -ne 'jenkins-dotnet10-lab-v1' -or (Resolve-LabPath $marker.labRoot) -ne $LabRoot) {
        throw 'The marker does not identify this dedicated Jenkins lab directory.'
    }
}

function Protect-LabSecrets {
    param([string]$Directory)
    $currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $systemSid = New-Object Security.Principal.SecurityIdentifier('S-1-5-18')
    $directoryInfo = New-Object IO.DirectoryInfo($Directory)
    $accessSection = [Security.AccessControl.AccessControlSections]::Access
    if ($PSVersionTable.PSVersion.Major -ge 6) {
        $acl = [IO.FileSystemAclExtensions]::GetAccessControl($directoryInfo, $accessSection)
    } else { $acl = $directoryInfo.GetAccessControl($accessSection) }
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($existingRule in @($acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]))) {
        $acl.RemoveAccessRuleSpecific($existingRule)
    }
    $inheritance = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    $allowedSids = @($currentSid.Value, $systemSid.Value | Select-Object -Unique)
    foreach ($sidValue in $allowedSids) {
        $sid = New-Object Security.Principal.SecurityIdentifier($sidValue)
        $rule = New-Object Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', $inheritance, 'None', 'Allow')
        $acl.AddAccessRule($rule)
    }
    # Persist only the modified DACL. Do not request Owner, Group, or SACL access.
    if ($PSVersionTable.PSVersion.Major -ge 6) {
        [IO.FileSystemAclExtensions]::SetAccessControl($directoryInfo, $acl)
        $verified = [IO.FileSystemAclExtensions]::GetAccessControl($directoryInfo, $accessSection)
    } else {
        $directoryInfo.SetAccessControl($acl)
        $verified = $directoryInfo.GetAccessControl($accessSection)
    }
    $rules = @($verified.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]))
    if (-not $verified.AreAccessRulesProtected -or $rules.Count -ne $allowedSids.Count) { throw 'The private secrets DACL did not match the required protected policy.' }
    foreach ($rule in $rules) {
        if ($rule.IdentityReference.Value -notin $allowedSids -or $rule.AccessControlType -ne 'Allow' -or $rule.IsInherited -or $rule.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or $rule.InheritanceFlags -ne $inheritance -or $rule.PropagationFlags -ne 'None') {
            throw 'The private secrets DACL contains an unexpected permission.'
        }
    }
}

function Get-LabListeners {
    param([int]$Port)
    return @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
}

function Assert-LabPort {
    param([int]$Port, [int]$AllowedProcessId = 0)
    foreach ($listener in @(Get-LabListeners -Port $Port)) {
        if ($AllowedProcessId -eq 0 -or $listener.OwningProcess -ne $AllowedProcessId) {
            throw "TCP port $Port is occupied by a process that is not the recorded process for this lab."
        }
    }
}

function Get-LabRuntime {
    param([string]$LabRoot)
    $path = Join-Path $LabRoot 'runtime-processes.json'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $runtime = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    if ($runtime.schemaVersion -ne 1) { throw 'Unsupported runtime-processes.json schema.' }
    return @($runtime.processes)
}

function Save-LabRuntime {
    param([string]$LabRoot, [object[]]$Processes)
    Write-LabJson -Path (Join-Path $LabRoot 'runtime-processes.json') -Value ([ordered]@{ schemaVersion = 1; processes = @($Processes) })
}

function Get-LabManagedProcess {
    param($Record, $Settings)
    if ($null -eq $Record -or $Record.role -notin @('Controller', 'Agent', 'GitDaemon')) { return $null }
    try {
        $process = Get-Process -Id ([int]$Record.pid) -ErrorAction Stop
        if ($process.StartTime.ToUniversalTime().Ticks.ToString() -ne [string]$Record.startTicks) { return $null }
        $expectedPaths = @($Settings.javaPath)
        if ($Record.role -eq 'GitDaemon') { $expectedPaths = @($Settings.gitDaemonPath, $Settings.gitPath) }
        if ($expectedPaths -notcontains $process.Path -or $process.Path -ne $Record.executable) { return $null }
        return $process
    } catch { return $null }
}

function New-LabProcessRecord {
    param([string]$Role, [Diagnostics.Process]$Process)
    $Process.Refresh()
    if ($Process.HasExited) { throw "The new $Role process exited immediately; inspect the lab logs." }
    return [pscustomobject][ordered]@{
        role = $Role
        pid = $Process.Id
        startTicks = $Process.StartTime.ToUniversalTime().Ticks.ToString()
        executable = $Process.Path
    }
}

function ConvertTo-LabArguments {
    param([string[]]$Arguments)
    return (($Arguments | ForEach-Object {
        if ($_ -match '[\r\n\x00"]') { throw 'An argument contains an unsupported quote or control character.' }
        if ($_ -match '\s') { '"' + $_ + '"' } else { $_ }
    }) -join ' ')
}

function Start-LabService {
    param([string]$LabRoot, [string]$Role, [string]$Executable, [string[]]$Arguments, [string]$Suffix)
    # Only this short-lived worker changes its environment. In particular, Java
    # never inherits the managed terminal's GIT_CONFIG_* or PS7-only module path.
    $launchId = [Guid]::NewGuid().ToString('N')
    $launchPath = Join-Path $LabRoot ("tools/launch-$launchId.json")
    $resultPath = Join-Path $LabRoot ("tools/launch-$launchId.result.json")
    $logBase = Join-Path $LabRoot ("logs/$($Role.ToLowerInvariant())-$Suffix")
    Write-LabJson -Path $launchPath -Value ([ordered]@{
        labRoot = $LabRoot
        role = $Role
        executable = $Executable
        arguments = (ConvertTo-LabArguments -Arguments $Arguments)
        standardOutput = $logBase + '.stdout.log'
        standardError = $logBase + '.stderr.log'
        resultPath = $resultPath
    })
    $workerText = '$launchPath = ''' + $launchPath.Replace("'", "''") + "'`r`n" + @'
$ErrorActionPreference = 'Stop'
$nativeModules = [IO.Path]::Combine($env:WINDIR, 'System32\WindowsPowerShell\v1.0\Modules')
[Environment]::SetEnvironmentVariable('PSModulePath', $nativeModules, 'Process')
foreach ($key in @([Environment]::GetEnvironmentVariables('Process').Keys)) {
    if ([string]$key -like 'GIT_CONFIG*') { [Environment]::SetEnvironmentVariable([string]$key, $null, 'Process') }
}
try {
    $launch = [IO.File]::ReadAllText($launchPath) | ConvertFrom-Json
    $env:JENKINS_HOME = [IO.Path]::Combine($launch.labRoot, 'home')
    $env:JENKINS_LAB_ROOT = $launch.labRoot
    $process = Start-Process -FilePath $launch.executable -ArgumentList $launch.arguments -WorkingDirectory $launch.labRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput $launch.standardOutput -RedirectStandardError $launch.standardError
    $process.Refresh()
    if ($process.HasExited) { throw 'The service exited immediately.' }
    $record = [ordered]@{ role = $launch.role; pid = $process.Id; startTicks = $process.StartTime.ToUniversalTime().Ticks.ToString(); executable = $process.Path }
    $result = [ordered]@{ success = $true; record = $record }
    [IO.File]::WriteAllText($launch.resultPath, ($result | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
    exit 0
} catch {
    if ($null -ne $launch) {
        [IO.File]::WriteAllText($launch.resultPath, '{"success":false}', (New-Object Text.UTF8Encoding($false)))
    }
    Write-Error 'The isolated service launcher failed. Inspect its private lab logs.' -ErrorAction Continue
    exit 1
}
'@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($workerText))
    $windowsPowerShell = Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
    $worker = Start-Process -FilePath $windowsPowerShell -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded) -WindowStyle Hidden -PassThru -RedirectStandardOutput ($logBase + '.launcher.stdout.log') -RedirectStandardError ($logBase + '.launcher.stderr.log')
    if (-not $worker.WaitForExit(30000)) { throw "The isolated $Role launcher timed out; inspect LabRoot/logs and its launch result file." }
    if (-not (Test-Path -LiteralPath $resultPath)) { throw "The isolated $Role launcher produced no process identity; inspect LabRoot/logs." }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    if ($worker.ExitCode -ne 0 -or -not $result.success) { throw "The isolated $Role launcher failed; inspect LabRoot/logs." }
    Remove-Item -LiteralPath $launchPath, $resultPath
    return $result.record
}

function Get-LabAuthHeaders {
    param([string]$LabRoot)
    $credentialPath = Join-Path $LabRoot 'secrets/api-token.txt'
    if (-not (Test-Path -LiteralPath $credentialPath)) { $credentialPath = Join-Path $LabRoot 'secrets/admin-password.txt' }
    $credential = [IO.File]::ReadAllText($credentialPath).Trim()
    return @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('demo-admin:' + $credential)) }
}

function Wait-LabCondition {
    param([scriptblock]$Condition, [DateTime]$Deadline, [string]$Description)
    do {
        if (& $Condition) { return }
        if ([DateTime]::UtcNow -ge $Deadline) { throw "Timed out waiting for $Description. Inspect the files in LabRoot/logs; credentials remain in LabRoot/secrets." }
        Start-Sleep -Seconds 2
    } while ($true)
}
