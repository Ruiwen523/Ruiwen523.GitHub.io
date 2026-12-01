[CmdletBinding()]
param(
    [string]$LabRoot = $env:JENKINS_LAB_ROOT,
    [string]$SourceRef = $env:CI_SOURCE_REF,
    [string]$Version = $env:CI_VERSION
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') failed (exit $LASTEXITCODE)." }
}

try {
    $projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    Set-Location -LiteralPath $projectRoot
    # Clear this workspace's previous reports before validation so post actions
    # cannot mistake an earlier build's XML or ZIP for this run's evidence.
    $outputRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'build-output'))
    $reportRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'TestResults'))
    foreach ($generatedPath in @($outputRoot, $reportRoot)) {
        if (-not $generatedPath.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Generated output path escaped the project directory.'
        }
        if (Test-Path -LiteralPath $generatedPath) { Remove-Item -LiteralPath $generatedPath -Recurse -Force }
        New-Item -ItemType Directory -Path $generatedPath | Out-Null
    }
    if ([string]::IsNullOrWhiteSpace($LabRoot) -or -not [IO.Path]::IsPathRooted($LabRoot)) {
        throw 'Set JENKINS_LAB_ROOT to an absolute private lab directory.'
    }
    $LabRoot = [IO.Path]::GetFullPath($LabRoot)
    if ([string]::IsNullOrWhiteSpace($SourceRef) -or $SourceRef -notmatch '^refs/(heads|tags)/') {
        throw 'CI_SOURCE_REF must be a full refs/heads/... or refs/tags/... Git ref.'
    }
    & git check-ref-format $SourceRef
    if ($LASTEXITCODE -ne 0) { throw 'CI_SOURCE_REF is not a valid Git ref.' }
    $commitOutput = & git rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read the checked-out Git commit.' }
    $commit = ($commitOutput -join '').Trim()
    if ($commit -notmatch '^[0-9a-fA-F]{40}$') { throw 'Expected the full 40-character checked-out commit SHA.' }
    $commit = $commit.ToLowerInvariant()
    $buildNumber = $env:BUILD_NUMBER
    if ([string]::IsNullOrWhiteSpace($buildNumber)) { $buildNumber = 'local' }
    if ([string]::IsNullOrWhiteSpace($Version)) {
        if ($SourceRef.StartsWith('refs/tags/')) { $Version = $SourceRef.Substring(10) }
        else { $Version = '{0}-{1}-{2}' -f $SourceRef.Substring(11).Replace('/', '-'), $buildNumber, $commit.Substring(0, 8) }
    }
    if ($Version -notmatch '^[A-Za-z0-9][A-Za-z0-9._+-]{0,100}$') { throw 'Version contains unsupported characters.' }
    $artifactId = $env:BUILD_TAG
    if ([string]::IsNullOrWhiteSpace($artifactId)) {
        $artifactId = 'local-{0}-{1}' -f [DateTime]::UtcNow.ToString('yyyyMMddHHmmss'), [Guid]::NewGuid().ToString('N').Substring(0, 8)
    }
    if ($artifactId -notmatch '^[A-Za-z0-9][A-Za-z0-9_.-]{0,180}$' -or $artifactId.Contains('..')) {
        throw 'BUILD_TAG must be a single safe artifact directory name.'
    }
    $artifactRoot = Join-Path $LabRoot 'artifacts'
    $artifactPath = Join-Path $artifactRoot $artifactId
    if (Test-Path -LiteralPath $artifactPath) { throw "Artifact already exists; refusing to overwrite: $artifactPath" }

    Invoke-DotNet -Arguments @('restore', 'ReleaseDemo.slnx')
    Invoke-DotNet -Arguments @('build', 'ReleaseDemo.slnx', '-c', 'Release', '--no-restore')
    Invoke-DotNet -Arguments @('test', 'ReleaseDemo.slnx', '-c', 'Release', '--no-build', '--no-restore',
        '--logger', 'trx;LogFileName=tests.trx',
        '--logger', "junit;LogFilePath=$reportRoot/junit.xml;MethodFormat=Class;FailureBodyFormat=Verbose",
        '--results-directory', $reportRoot)
    if (-not (Test-Path -LiteralPath (Join-Path $reportRoot 'junit.xml'))) { throw 'The required JUnit report was not produced.' }
    if (-not (Test-Path -LiteralPath (Join-Path $reportRoot 'tests.trx'))) { throw 'The required TRX report was not produced.' }

    $publishPath = Join-Path $outputRoot 'publish'
    Invoke-DotNet -Arguments @('publish', 'src/ReleaseDemo.Api/ReleaseDemo.Api.csproj', '-c', 'Release', '--no-build', '--no-restore', '-o', $publishPath)
    $metadata = [ordered]@{
        version = $Version
        commit = $commit
        buildNumber = [string]$buildNumber
        branch = $SourceRef
        generatedAt = [DateTime]::UtcNow.ToString('o')
    }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText((Join-Path $publishPath 'release.json'), ($metadata | ConvertTo-Json), $utf8)
    $checksums = [ordered]@{}
    foreach ($file in (Get-ChildItem -LiteralPath $publishPath -File -Recurse | Sort-Object FullName)) {
        $relativePath = $file.FullName.Substring($publishPath.Length + 1).Replace('\', '/')
        $checksums[$relativePath] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    [IO.File]::WriteAllText((Join-Path $publishPath 'checksums.json'), ($checksums | ConvertTo-Json), $utf8)

    New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $artifactPath | Out-Null
    Get-ChildItem -LiteralPath $publishPath -Force | Copy-Item -Destination $artifactPath -Recurse -Force
    Compress-Archive -Path (Join-Path $artifactPath '*') -DestinationPath (Join-Path $outputRoot 'release.zip')
    $archiveMetadata = [ordered]@{
        artifactId = $artifactId
        artifactPath = $artifactPath
        version = $metadata.version
        commit = $metadata.commit
        buildNumber = $metadata.buildNumber
        branch = $metadata.branch
        generatedAt = $metadata.generatedAt
    }
    [IO.File]::WriteAllText((Join-Path $outputRoot 'release-metadata.json'), ($archiveMetadata | ConvertTo-Json), $utf8)
    Write-Host "CI passed. Immutable candidate: $artifactPath"
    Write-Host "Version: $Version | Commit: $commit | Ref: $SourceRef"
    exit 0
}
catch {
    Write-Error -Message $_ -ErrorAction Continue
    exit 1
}
