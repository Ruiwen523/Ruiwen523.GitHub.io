[CmdletBinding()]
param(
    [ValidateSet('Deploy', 'Rollback', 'Status', 'Stop')][string] $Action = 'Deploy',
    [ValidateSet('Staging', 'Release')][string] $Target = 'Staging',
    [string] $ArtifactPath,
    [string] $LabRoot = $env:JENKINS_LAB_ROOT,
    [ValidatePattern('^/[A-Za-z0-9/_-]*$')][string] $HealthPath = '/health',
    [ValidateRange(1, 300)][int] $ProbeTimeoutSeconds = 20,
    [string] $ExpectedPreviousReleaseId
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Deployment.Common.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot) -or ![IO.Path]::IsPathRooted($LabRoot)) { throw 'Supply an absolute LabRoot or JENKINS_LAB_ROOT.' }
$lab = Get-FullDirectoryPath $LabRoot
if ($lab -eq [IO.Path]::GetPathRoot($lab).TrimEnd([char[]]'\/')) { throw 'A drive root cannot be used as LabRoot.' }
$artifactsRoot = Join-Path $lab 'artifacts'
$targetRoot = Join-Path (Join-Path $lab 'deploy') $Target
$releasesRoot = Join-Path $targetRoot 'releases'
$logsRoot = Join-Path $targetRoot 'logs'
$statePath = Join-Path $targetRoot 'state.json'
$port = if ($Target -eq 'Staging') { 5191 } else { 5192 }
$environmentName = if ($Target -eq 'Staging') { 'Staging' } else { 'Production' }
$baseUrl = 'http://127.0.0.1:' + $port
foreach ($directory in @($targetRoot, $releasesRoot, $logsRoot)) { New-DeploymentDirectory -Path $directory -Root $lab }

# FileShare.None provides a cross-process, cross-Job lock for this one target.
$lockPath = Join-Path $targetRoot 'deployment.lock'
Assert-NoReparsePoint -Path $lockPath -Root $lab
$lockStream = $null
$lockDeadline = [DateTime]::UtcNow.AddSeconds(90)
while ($null -eq $lockStream) {
    try { $lockStream = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
    catch [IO.IOException] {
        if ([DateTime]::UtcNow -ge $lockDeadline) { throw 'Another deployment still holds this target lock.' }
        Start-Sleep -Milliseconds 250
    }
}
try {
    Assert-NoReparsePoint -Path $statePath -Root $lab
    $state = Read-DeploymentState $statePath
    if ($null -ne $state -and ([string]$state.target -cne $Target -or [string]$state.baseUrl -cne $baseUrl)) { throw 'Deployment state does not belong to this target.' }
    $oldCurrent = Get-OptionalProperty $state 'current'
    $oldPrevious = Get-OptionalProperty $state 'previous'
    if ($Action -eq 'Status') {
        Get-SanitizedDeploymentState -State $state -Target $Target -BaseUrl $baseUrl -EnvironmentName $environmentName | ConvertTo-Json -Depth 8
        return
    }
    if ($Action -eq 'Stop') {
        Stop-KnownReleaseProcess -Record $oldCurrent -ReleasesRoot $releasesRoot
        if ($null -ne $state) {
            if ($null -ne $oldCurrent) { $oldCurrent.processId = $null; $oldCurrent.processStartTimeUtc = $null; $oldCurrent.processStartTicks = $null }
            $state.status = 'Stopped'
            $state.updatedAt = [DateTime]::UtcNow.ToString('o')
            Write-DeploymentState -Path $statePath -State $state
        }
        Get-SanitizedDeploymentState -State $state -Target $Target -BaseUrl $baseUrl -EnvironmentName $environmentName | ConvertTo-Json -Depth 8
        return
    }
    if ($Action -eq 'Rollback') {
        if ($null -eq $oldPrevious) { throw 'No previous verified artifact is available for rollback.' }
        if (![string]::IsNullOrWhiteSpace($ExpectedPreviousReleaseId) -and [string]$oldPrevious.releaseId -cne $ExpectedPreviousReleaseId) { throw 'Previous release changed after approval; review and approve the new rollback target.' }
        $ArtifactPath = [string]$oldPrevious.artifactPath
    }
    if ([string]::IsNullOrWhiteSpace($ArtifactPath)) { throw 'Deploy requires ArtifactPath.' }
    # All package/path validation happens before stopping the active application.
    $package = Test-ReleasePackage -Path $ArtifactPath -AllowedRoot $artifactsRoot -DirectChild
    $releasePath = Join-Path $releasesRoot $package.releaseId
    Assert-NoReparsePoint -Path $releasePath -Root $lab
    if (Test-Path -LiteralPath $releasePath) {
        $existing = Test-ReleasePackage -Path $releasePath -AllowedRoot $releasesRoot -DirectChild
        if ($existing.manifestHash -ne $package.manifestHash) { throw 'Release ID already exists with different content; immutable releases cannot be overwritten.' }
    } else {
        Copy-Item -LiteralPath $package.artifactPath -Destination $releasePath -Recurse
        $copied = Test-ReleasePackage -Path $releasePath -AllowedRoot $releasesRoot -DirectChild
        if ($copied.manifestHash -ne $package.manifestHash) { throw 'Copied release differs from its verified artifact.' }
    }
    # Validate the existing PID identity before any state-changing operation.
    [void](Get-KnownReleaseProcess -Record $oldCurrent -ReleasesRoot $releasesRoot)
    $candidate = $null
    try {
        Stop-KnownReleaseProcess -Record $oldCurrent -ReleasesRoot $releasesRoot
        Assert-PortAvailable $port
        $candidate = Start-ReleaseProcess -Package $package -ReleasePath $releasePath -LogsRoot $logsRoot -BaseUrl $baseUrl -EnvironmentName $environmentName
        Wait-ReleaseHealthy -Record $candidate -ReleasesRoot $releasesRoot -BaseUrl $baseUrl -EnvironmentName $environmentName -HealthPath $HealthPath -TimeoutSeconds $ProbeTimeoutSeconds
        $previous = $oldCurrent
        if ($null -ne $oldCurrent -and $oldCurrent.releaseId -eq $candidate.releaseId) { $previous = $oldPrevious }
        $state = [pscustomobject]@{
            schemaVersion = 1; target = $Target; baseUrl = $baseUrl; status = 'Running'
            current = $candidate; previous = $previous; updatedAt = [DateTime]::UtcNow.ToString('o')
        }
        Write-DeploymentState -Path $statePath -State $state
        Write-Host ('Applied ' + $Action + ' to ' + $Target + ': ' + $package.releaseId)
    } catch {
        $deploymentFailure = $_.Exception.Message
        if ($null -ne $candidate) { Stop-KnownReleaseProcess -Record $candidate -ReleasesRoot $releasesRoot }
        if ($null -ne $oldCurrent) {
            $restored = $null
            try {
                $recoveryPackage = Test-ReleasePackage -Path ([string]$oldCurrent.artifactPath) -AllowedRoot $artifactsRoot -DirectChild
                $recoveryRelease = Test-ReleasePackage -Path ([string]$oldCurrent.releasePath) -AllowedRoot $releasesRoot -DirectChild
                if ($recoveryPackage.manifestHash -ne $recoveryRelease.manifestHash) { throw 'Previous release content no longer matches its verified artifact.' }
                Assert-PortAvailable $port
                $restored = Start-ReleaseProcess -Package $recoveryPackage -ReleasePath ([string]$oldCurrent.releasePath) -LogsRoot $logsRoot -BaseUrl $baseUrl -EnvironmentName $environmentName
                Wait-ReleaseHealthy -Record $restored -ReleasesRoot $releasesRoot -BaseUrl $baseUrl -EnvironmentName $environmentName -HealthPath '/health' -TimeoutSeconds $ProbeTimeoutSeconds
                $state = [pscustomobject]@{
                    schemaVersion = 1; target = $Target; baseUrl = $baseUrl; status = 'Running'
                    current = $restored; previous = $oldPrevious; updatedAt = [DateTime]::UtcNow.ToString('o')
                }
                Write-DeploymentState -Path $statePath -State $state
                Write-Host ('Restored previous active release: ' + $restored.releaseId)
            } catch {
                $recoveryFailure = $_.Exception.Message
                if ($null -ne $restored) {
                    Stop-KnownReleaseProcess -Record $restored -ReleasesRoot $releasesRoot
                }
                # Preserve release history while describing the actual stopped
                # state. A state-write failure must not leave an untracked app.
                $oldCurrent.processId = $null
                $oldCurrent.processStartTimeUtc = $null
                $oldCurrent.processStartTicks = $null
                $failedState = [pscustomobject]@{
                    schemaVersion = 1; target = $Target; baseUrl = $baseUrl; status = 'RecoveryFailed'
                    current = $oldCurrent; previous = $oldPrevious; updatedAt = [DateTime]::UtcNow.ToString('o')
                }
                try { Write-DeploymentState -Path $statePath -State $failedState }
                catch { Write-Warning 'Could not persist RecoveryFailed state; no recovery process was left running.' }
                throw ('Deployment failed: ' + $deploymentFailure + '; recovery also failed: ' + $recoveryFailure)
            }
        }
        throw ('Deployment failed: ' + $deploymentFailure)
    }
    Get-SanitizedDeploymentState -State $state -Target $Target -BaseUrl $baseUrl -EnvironmentName $environmentName | ConvertTo-Json -Depth 8
} finally {
    if ($null -ne $lockStream) { $lockStream.Dispose() }
}
