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
    $records = @(Get-LabRuntime -LabRoot $LabRoot)
    $remaining = @()
    foreach ($role in @('Agent', 'Controller', 'GitDaemon')) {
        foreach ($record in @($records | Where-Object { $null -ne $_ -and $_.role -eq $role })) {
            $process = Get-LabManagedProcess -Record $record -Settings $settings
            if ($null -eq $process) { Write-Warning "Skipped stale $role identity; no other process was stopped."; continue }
            try {
                # Recheck immediately before stopping to avoid using a stale PID.
                $verified = Get-LabManagedProcess -Record $record -Settings $settings
                if ($null -eq $verified) { Write-Warning "The $role identity changed; nothing was stopped."; continue }
                Stop-Process -InputObject $verified -ErrorAction Stop
                $verified.WaitForExit(10000) | Out-Null
                if (-not $verified.HasExited) { throw "The $role process did not exit." }
                Write-Host "Stopped the recorded $role process."
            } catch { $remaining += $record; Write-Warning "Could not stop the recorded $role process. Inspect it before retrying." }
        }
    }
    Save-LabRuntime -LabRoot $LabRoot -Processes $remaining
    Write-Host 'Deployment data was kept. API processes are separate: use eng/Invoke-Deployment.ps1 -Action Stop -Target Staging or Release when needed.'
    if ($remaining.Count -gt 0) { exit 1 }
    exit 0
} catch { Write-Error -Message $_ -ErrorAction Continue; exit 1 }
