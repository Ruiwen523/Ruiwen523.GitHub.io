Set-StrictMode -Version 2.0

function Get-OptionalProperty {
    param($Value, [string] $Name)
    if ($null -eq $Value) { return $null }
    $property = $Value.PSObject.Properties[$Name]
    if ($null -ne $property) { return $property.Value }
    return $null
}

function Get-FullDirectoryPath {
    param([Parameter(Mandatory = $true)][string] $Path)
    return [IO.Path]::GetFullPath($Path).TrimEnd([char[]]'\/')
}

function Assert-ContainedPath {
    param([string] $Path, [string] $Root, [switch] $AllowRoot)
    $fullPath = Get-FullDirectoryPath $Path
    $fullRoot = Get-FullDirectoryPath $Root
    if ($AllowRoot -and $fullPath.Equals($fullRoot, [StringComparison]::OrdinalIgnoreCase)) { return }
    if (!$fullPath.StartsWith($fullRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Path is outside its configured deployment directory.'
    }
}

function Assert-NoReparsePoint {
    param([string] $Path, [string] $Root)
    Assert-ContainedPath -Path $Path -Root $Root -AllowRoot
    $cursor = Get-FullDirectoryPath $Path
    $boundary = Get-FullDirectoryPath $Root
    while ($true) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw 'Deployment paths cannot contain symbolic links or junctions.'
            }
        }
        if ($cursor.Equals($boundary, [StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
}

function New-DeploymentDirectory {
    param([string] $Path, [string] $Root)
    Assert-NoReparsePoint -Path $Path -Root $Root
    [void][IO.Directory]::CreateDirectory($Path)
    Assert-NoReparsePoint -Path $Path -Root $Root
}

function Read-DeploymentState {
    param([string] $Path)
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    $value = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    if ((Get-OptionalProperty $value 'schemaVersion') -ne 1) { throw 'Unsupported deployment state format.' }
    return $value
}

function Write-DeploymentState {
    param([string] $Path, $State)
    $temporary = $Path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        $json = $State | ConvertTo-Json -Depth 12
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($json)
        $stream = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try {
            $stream.Write($bytes, 0, $bytes.Length)
            $stream.Flush($true)
        } finally { $stream.Dispose() }
        if (Test-Path -LiteralPath $Path -PathType Leaf) {
            # Windows PowerShell 5.1 converts a bare $null string argument to an
            # empty path. NullString preserves a real null for the .NET API.
            # A reader/antivirus may briefly deny rename/delete sharing. These
            # two errors leave both names intact, so retry the same atomic
            # replace. 1176/1177 can partially rename files and are not retried.
            $retryDelays = @(100, 200, 400, 800, 1600)
            $attempt = 0
            while ($true) {
                try {
                    [IO.File]::Replace($temporary, $Path, [System.Management.Automation.Language.NullString]::Value)
                    break
                } catch {
                    $failure = $_.Exception
                    while ($null -ne $failure.InnerException) { $failure = $failure.InnerException }
                    $nativeCode = $failure.HResult -band 65535
                    if ($attempt -ge $retryDelays.Count -or $nativeCode -notin @(32, 1175) -or ![IO.File]::Exists($temporary) -or ![IO.File]::Exists($Path)) { throw }
                    Start-Sleep -Milliseconds $retryDelays[$attempt]
                    $attempt++
                }
            }
        } else {
            [IO.File]::Move($temporary, $Path)
        }
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}

function Test-ReleasePackage {
    param([string] $Path, [string] $AllowedRoot, [switch] $DirectChild)
    $package = Get-FullDirectoryPath $Path
    Assert-ContainedPath -Path $package -Root $AllowedRoot
    Assert-NoReparsePoint -Path $package -Root $AllowedRoot
    if (!(Test-Path -LiteralPath $package -PathType Container)) { throw 'Release package directory does not exist.' }
    if ($DirectChild -and !([IO.Path]::GetDirectoryName($package)).Equals((Get-FullDirectoryPath $AllowedRoot), [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Release package must be an immediate child of the artifacts directory.'
    }
    $releaseId = [IO.Path]::GetFileName($package)
    if ($releaseId -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,159}$') { throw 'Release directory name is invalid.' }
    $allItems = @(Get-ChildItem -LiteralPath $package -Recurse -Force)
    foreach ($item in $allItems) {
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Release package contains a symbolic link or junction.' }
    }
    $manifestPath = Join-Path $package 'checksums.json'
    $metadataPath = Join-Path $package 'release.json'
    if (!(Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'Release package lacks checksums.json.' }
    if (!(Test-Path -LiteralPath $metadataPath -PathType Leaf)) { throw 'Release package lacks release.json.' }
    if (!(Test-Path -LiteralPath (Join-Path $package 'ReleaseDemo.Api.dll') -PathType Leaf)) { throw 'Release package lacks ReleaseDemo.Api.dll.' }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifest -isnot [pscustomobject]) { throw 'checksums.json must be an object mapping file paths to SHA256 hashes.' }
    $entries = @($manifest.PSObject.Properties)
    if ($entries.Count -eq 0) { throw 'The checksum manifest is empty.' }
    $expected = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $entries) {
        $relative = [string]$entry.Name
        if ($relative.Contains('\') -or $relative.Contains(':') -or $relative.StartsWith('/') -or @($relative.Split('/') | Where-Object { $_ -eq '' -or $_ -eq '.' -or $_ -eq '..' }).Count -gt 0) {
            throw 'Checksum manifest contains an unsafe relative path.'
        }
        if ($relative.Equals('checksums.json', [StringComparison]::OrdinalIgnoreCase)) { throw 'checksums.json cannot checksum itself.' }
        if (!$expected.Add($relative)) { throw 'Checksum manifest contains duplicate file names.' }
        if ([string]$entry.Value -notmatch '^[0-9A-Fa-f]{64}$') { throw 'Checksum manifest contains an invalid SHA256 hash.' }
        $filePath = Join-Path $package $relative
        Assert-ContainedPath -Path $filePath -Root $package
        if (!(Test-Path -LiteralPath $filePath -PathType Leaf)) { throw ('Manifest file is missing: ' + $relative) }
        $actual = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash
        if (!$actual.Equals([string]$entry.Value, [StringComparison]::OrdinalIgnoreCase)) { throw ('SHA256 validation failed: ' + $relative) }
    }
    foreach ($file in @($allItems | Where-Object { !$_.PSIsContainer })) {
        $relative = $file.FullName.Substring($package.Length + 1).Replace('\', '/')
        if ($relative -ne 'checksums.json' -and !$expected.Contains($relative)) { throw ('Unlisted file in release package: ' + $relative) }
    }
    if (!$expected.Contains('release.json') -or !$expected.Contains('ReleaseDemo.Api.dll')) { throw 'Manifest must include the API DLL and release metadata.' }
    $metadata = Get-Content -LiteralPath $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($field in @('version', 'commit', 'buildNumber', 'branch', 'generatedAt')) {
        $fieldValue = [string](Get-OptionalProperty $metadata $field)
        if ([string]::IsNullOrWhiteSpace($fieldValue) -or $fieldValue.Length -gt 300) { throw ('Invalid release metadata field: ' + $field) }
    }
    [void][DateTimeOffset]::Parse([string]$metadata.generatedAt, [Globalization.CultureInfo]::InvariantCulture)
    return [pscustomobject]@{
        releaseId = $releaseId
        artifactPath = $package
        metadata = $metadata
        manifestHash = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash
    }
}

function Get-KnownReleaseProcess {
    param($Record, [string] $ReleasesRoot)
    if ($null -eq $Record) { return $null }
    $processNumber = Get-OptionalProperty $Record 'processId'
    if ($null -eq $processNumber -or [int]$processNumber -le 0) { return $null }
    Assert-ContainedPath -Path ([string]$Record.releasePath) -Root $ReleasesRoot
    Assert-NoReparsePoint -Path ([string]$Record.releasePath) -Root $ReleasesRoot
    $process = Get-Process -Id ([int]$processNumber) -ErrorAction SilentlyContinue
    if ($null -eq $process) { return $null }
    $startTicks = $process.StartTime.ToUniversalTime().Ticks.ToString([Globalization.CultureInfo]::InvariantCulture)
    if ($process.ProcessName -ne 'dotnet' -or $startTicks -ne [string](Get-OptionalProperty $Record 'processStartTicks')) {
        throw 'Recorded PID belongs to a different process; refusing to stop it.'
    }
    # A PID can be reused. Match the exact creation-time ticks captured from the
    # Process returned by Start-Process, in addition to its executable name.
    # This does not require CIM/WMI permissions on the agent account.
    return $process
}

function Stop-KnownReleaseProcess {
    param($Record, [string] $ReleasesRoot)
    $process = Get-KnownReleaseProcess -Record $Record -ReleasesRoot $ReleasesRoot
    if ($null -ne $process) {
        Stop-Process -Id $process.Id -Force
        if (!$process.WaitForExit(10000)) { throw 'Timed out stopping the recorded release process.' }
    }
}

function Assert-PortAvailable {
    param([int] $Port)
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, $Port)
    try { $listener.Start() }
    catch { throw ('Loopback port ' + $Port + ' is occupied; no unknown process was stopped.') }
    finally { $listener.Stop() }
}

function Start-ReleaseProcess {
    param($Package, [string] $ReleasePath, [string] $LogsRoot, [string] $BaseUrl, [string] $EnvironmentName)
    $logId = $Package.releaseId + '-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $inputFile = Join-Path $LogsRoot ($logId + '.stdin')
    $stdoutFile = Join-Path $LogsRoot ($logId + '.stdout.log')
    $stderrFile = Join-Path $LogsRoot ($logId + '.stderr.log')
    [IO.File]::WriteAllText($inputFile, '')
    $variables = @{
        ASPNETCORE_URLS = $BaseUrl
        ASPNETCORE_ENVIRONMENT = $EnvironmentName
        DOTNET_ENVIRONMENT = $EnvironmentName
        APP_VERSION = [string]$Package.metadata.version
        APP_COMMIT = [string]$Package.metadata.commit
        APP_BUILD_NUMBER = [string]$Package.metadata.buildNumber
        APP_BRANCH = [string]$Package.metadata.branch
        JENKINS_NODE_COOKIE = 'release-demo-' + [guid]::NewGuid().ToString('N')
    }
    $original = @{}
    $worker = $null
    try {
        foreach ($name in $variables.Keys) {
            $original[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
            [Environment]::SetEnvironmentVariable($name, [string]$variables[$name], 'Process')
        }
        $dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop).Source
        $dll = Join-Path $ReleasePath 'ReleaseDemo.Api.dll'
        $requestFile = Join-Path $LogsRoot ($logId + '.launch.json')
        $resultFile = Join-Path $LogsRoot ($logId + '.process.json')
        $cancelFile = Join-Path $LogsRoot ($logId + '.cancel')
        $request = [ordered]@{
            dotnet = $dotnet; dll = $dll; workingDirectory = $ReleasePath
            inputFile = $inputFile; stdoutFile = $stdoutFile; stderrFile = $stderrFile
            variables = $variables
            deadlineUtc = [DateTime]::UtcNow.AddSeconds(12).ToString('o')
        }
        [IO.File]::WriteAllText($requestFile, ($request | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))

        # Windows PowerShell's redirected Start-Process can inherit OTHER pipe
        # handles owned by Jenkins, keeping its outer reader waiting for EOF.
        # First start a hidden, clean worker through ShellExecute (no Redirect*
        # and no NoNewWindow). Only that worker redirects the application's IO.
        # The fixed code reads JSON data; no artifact/metadata becomes PS code.
        $workerScript = @'
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$resultPath = '__RESULT_PATH__'
$cancelPath = '__CANCEL_PATH__'
$app = $null
function Save-LaunchReceipt {
    param($Value)
    $temporary = $resultPath + '.tmp'
    [IO.File]::WriteAllText($temporary, ($Value | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
    [IO.File]::Move($temporary, $resultPath)
}
try {
    $launch = Get-Content -LiteralPath '__REQUEST_PATH__' -Raw -Encoding UTF8 | ConvertFrom-Json
    $deadline = [DateTimeOffset]::Parse([string]$launch.deadlineUtc, [Globalization.CultureInfo]::InvariantCulture)
    if ([DateTimeOffset]::UtcNow -ge $deadline -or (Test-Path -LiteralPath $cancelPath)) { throw 'The application launch was cancelled before startup.' }
    foreach ($entry in $launch.variables.PSObject.Properties) {
        [Environment]::SetEnvironmentVariable($entry.Name, [string]$entry.Value, 'Process')
    }
    $app = Start-Process -FilePath $launch.dotnet -ArgumentList ('"' + $launch.dll + '"') -WorkingDirectory $launch.workingDirectory -WindowStyle Hidden -PassThru -RedirectStandardInput $launch.inputFile -RedirectStandardOutput $launch.stdoutFile -RedirectStandardError $launch.stderrFile
    if ([DateTimeOffset]::UtcNow -ge $deadline -or (Test-Path -LiteralPath $cancelPath)) { throw 'The application launch deadline expired.' }
    $app.Refresh()
    $receipt = [ordered]@{
        processId = $app.Id
        processStartTimeUtc = $app.StartTime.ToUniversalTime().ToString('o')
        processStartTicks = $app.StartTime.ToUniversalTime().Ticks.ToString([Globalization.CultureInfo]::InvariantCulture)
    }
    Save-LaunchReceipt $receipt
} catch {
    $failure = $_.Exception.Message
    if ($null -ne $app) {
        try { if (!$app.HasExited) { $app.Kill(); [void]$app.WaitForExit(5000) } } catch { }
    }
    try { Save-LaunchReceipt ([ordered]@{ error = $failure }) } catch { }
}
'@
        $workerScript = $workerScript.Replace('__REQUEST_PATH__', $requestFile.Replace("'", "''")).Replace('__RESULT_PATH__', $resultFile.Replace("'", "''")).Replace('__CANCEL_PATH__', $cancelFile.Replace("'", "''"))
        $encodedWorker = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($workerScript))
        $powershell = Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
        $worker = Start-Process -FilePath $powershell -ArgumentList @('-NoProfile', '-NonInteractive', '-EncodedCommand', $encodedWorker) -WorkingDirectory $ReleasePath -WindowStyle Hidden -PassThru
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        while (!(Test-Path -LiteralPath $resultFile -PathType Leaf)) {
            $worker.Refresh()
            if ($worker.HasExited) { throw 'The detached launcher exited without a process receipt.' }
            if ([DateTime]::UtcNow -ge $deadline) {
                [IO.File]::WriteAllText($cancelFile, 'cancelled')
                [void]$worker.WaitForExit(5000)
                if (!(Test-Path -LiteralPath $resultFile -PathType Leaf)) { throw 'The detached launcher did not report the application PID in time; startup was cancelled.' }
            }
            Start-Sleep -Milliseconds 100
        }
        $receipt = Get-Content -LiteralPath $resultFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne (Get-OptionalProperty $receipt 'error')) { throw ('Detached application launch failed: ' + $receipt.error) }
        return [pscustomobject]@{
            releaseId = $Package.releaseId
            artifactPath = $Package.artifactPath
            releasePath = $ReleasePath
            metadata = $Package.metadata
            processId = $receipt.processId
            processStartTimeUtc = $receipt.processStartTimeUtc
            processStartTicks = $receipt.processStartTicks
        }
    } finally {
        if ($null -ne $worker) { $worker.Dispose() }
        foreach ($name in $original.Keys) { [Environment]::SetEnvironmentVariable($name, $original[$name], 'Process') }
    }
}

function Wait-ReleaseHealthy {
    param($Record, [string] $ReleasesRoot, [string] $BaseUrl, [string] $EnvironmentName, [string] $HealthPath, [int] $TimeoutSeconds)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastFailure = 'The application did not become ready.'
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($null -eq (Get-KnownReleaseProcess -Record $Record -ReleasesRoot $ReleasesRoot)) { throw 'Release process exited before its health check completed.' }
        try {
            $health = Invoke-RestMethod -Uri ($BaseUrl + $HealthPath) -TimeoutSec 2 -UseBasicParsing
            if ([string](Get-OptionalProperty $health 'status') -ne 'healthy') { throw 'Health response did not report healthy.' }
            $info = Invoke-RestMethod -Uri ($BaseUrl + '/api/info') -TimeoutSec 2 -UseBasicParsing
            foreach ($field in @('version', 'commit', 'buildNumber', 'branch')) {
                if ([string](Get-OptionalProperty $info $field) -cne [string](Get-OptionalProperty $Record.metadata $field)) { throw ('Running API metadata differs for ' + $field) }
            }
            if ([string](Get-OptionalProperty $info 'environment') -cne $EnvironmentName) { throw 'Running API environment differs from the target.' }
            return
        } catch { $lastFailure = $_.Exception.Message }
        Start-Sleep -Milliseconds 250
    }
    throw ('Health validation timed out: ' + $lastFailure)
}

function Get-SanitizedRelease {
    param($Record, [string] $EnvironmentName)
    if ($null -eq $Record) { return $null }
    return [ordered]@{
        releaseId = $Record.releaseId
        version = $Record.metadata.version
        commit = $Record.metadata.commit
        buildNumber = $Record.metadata.buildNumber
        branch = $Record.metadata.branch
        environment = $EnvironmentName
        processId = Get-OptionalProperty $Record 'processId'
        processStartTimeUtc = Get-OptionalProperty $Record 'processStartTimeUtc'
    }
}

function Get-SanitizedDeploymentState {
    param($State, [string] $Target, [string] $BaseUrl, [string] $EnvironmentName)
    return [ordered]@{
        target = $Target
        baseUrl = $BaseUrl
        status = if ($null -eq $State) { 'NotDeployed' } else { $State.status }
        current = Get-SanitizedRelease -Record (Get-OptionalProperty $State 'current') -EnvironmentName $EnvironmentName
        previous = Get-SanitizedRelease -Record (Get-OptionalProperty $State 'previous') -EnvironmentName $EnvironmentName
        updatedAt = Get-OptionalProperty $State 'updatedAt'
    }
}
