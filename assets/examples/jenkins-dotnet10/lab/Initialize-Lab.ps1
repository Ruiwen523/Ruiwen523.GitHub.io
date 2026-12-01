[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$LabRoot,
    [Parameter(Mandatory = $true)][string]$JavaPath,
    [string]$ExampleRoot,
    [string]$DownloadCachePath
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ExampleRoot)) {
    if ([string]::IsNullOrWhiteSpace($PSScriptRoot)) { throw 'When running trusted inline text, pass -ExampleRoot explicitly.' }
    $ExampleRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
}
$ExampleRoot = [IO.Path]::GetFullPath($ExampleRoot)
# Loading this local, reviewable helper also supports a trusted inline invocation
# on an AllSigned desktop without changing the machine's execution policy.
. ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $ExampleRoot 'lab/Common.ps1'))))

function Get-VerifiedLabDownload {
    param([string]$Name, [string]$Url, [string]$Sha256, [string]$Destination, [string]$Cache)
    if (-not [string]::IsNullOrWhiteSpace($Cache)) {
        $cachedPath = Join-Path $Cache $Name
        if (Test-Path -LiteralPath $cachedPath -PathType Leaf) {
            if ((Get-FileHash -LiteralPath $cachedPath -Algorithm SHA256).Hash -ne $Sha256) { throw "Cached $Name failed SHA256 verification." }
            Copy-Item -LiteralPath $cachedPath -Destination $Destination
            return
        }
    }
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $Url -OutFile $Destination -UseBasicParsing
    if ((Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash -ne $Sha256) { throw "Downloaded $Name failed SHA256 verification." }
}

function Copy-CleanLabSource {
    param([string]$From, [string]$To, [string]$PrivateRoot)
    New-Item -ItemType Directory -Path $To -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $From -Force) {
        if ($item.FullName -eq $PrivateRoot -or $item.FullName.StartsWith($PrivateRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        if ($item.PSIsContainer) {
            if ($item.Name -in @('bin', 'obj', '.git', 'TestResults', 'build-output', 'lab-runtime', 'artifacts', '.vs')) { continue }
            Copy-CleanLabSource -From $item.FullName -To (Join-Path $To $item.Name) -PrivateRoot $PrivateRoot
        } else { Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $To $item.Name) }
    }
}

try {
    $LabRoot = Resolve-LabPath $LabRoot
    $JavaPath = [IO.Path]::GetFullPath($JavaPath)
    if (-not (Test-Path -LiteralPath $JavaPath -PathType Leaf)) { throw 'JavaPath must point to java.exe.' }
    if ([IO.Path]::GetFileName($JavaPath) -ne 'java.exe') { throw 'JavaPath must point to java.exe.' }
    if ($LabRoot -eq $ExampleRoot) { throw 'LabRoot must be separate from the public example source.' }
    foreach ($requiredFile in @('ReleaseDemo.slnx', 'jenkins/plugins.lock.txt', 'jenkins/bootstrap.groovy', 'jenkins/jobs.groovy', 'Jenkinsfile.manual')) {
        if (-not (Test-Path -LiteralPath (Join-Path $ExampleRoot $requiredFile) -PathType Leaf)) { throw "ExampleRoot is missing $requiredFile." }
    }
    $gitPath = (Get-Command git.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $dotnetPath = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $javaVersion = & $JavaPath --version
    if ($LASTEXITCODE -ne 0) { throw 'Java version check failed.' }
    $javaMatch = [regex]::Match(($javaVersion -join ' '), '(?:openjdk|java)\s+(\d+)')
    if (-not $javaMatch.Success -or [int]$javaMatch.Groups[1].Value -notin @(21, 25)) { throw 'Use Java 21 or 25 for this fixed Jenkins release.' }
    & $gitPath --version
    if ($LASTEXITCODE -ne 0) { throw 'Git version check failed.' }
    $gitExecPath = & $gitPath --exec-path
    if ($LASTEXITCODE -ne 0) { throw 'Cannot find the Git executable directory.' }
    $gitDaemonPath = [IO.Path]::GetFullPath((Join-Path (($gitExecPath -join '').Trim()) 'git-daemon.exe'))
    if (-not (Test-Path -LiteralPath $gitDaemonPath -PathType Leaf)) { throw 'This lab needs Git for Windows with git-daemon.exe.' }
    Push-Location -LiteralPath $ExampleRoot
    try {
        $sdkVersion = & $dotnetPath --version
        if ($LASTEXITCODE -ne 0) { throw 'The SDK required by global.json is unavailable.' }
    } finally { Pop-Location }
    if (($sdkVersion -join '').Trim() -notmatch '^10\.0\.3\d\d$') { throw 'Install the .NET 10.0.302 SDK or a compatible patch from its feature band.' }
    foreach ($port in @(8080, 9418)) {
        if (@(Get-LabListeners -Port $port).Count -gt 0) { Write-Warning "TCP port $port is busy. Initialization can finish; Start-Lab will require a free port or this lab's recorded process." }
    }

    if (Test-Path -LiteralPath $LabRoot) {
        if (Test-Path -LiteralPath (Join-Path $LabRoot 'lab.marker')) {
            Assert-LabMarker $LabRoot
            if (Test-Path -LiteralPath (Join-Path $LabRoot 'lab-settings.json')) { Write-Host 'This dedicated lab is already initialized. Run Start-Lab.ps1.'; exit 0 }
            throw 'An incomplete initialization exists. Inspect it before choosing a new empty LabRoot.'
        }
        if (@(Get-ChildItem -LiteralPath $LabRoot -Force).Count -gt 0) { throw 'Initialize-Lab requires an empty directory or an already initialized dedicated lab.' }
    }
    New-Item -ItemType Directory -Path $LabRoot -Force | Out-Null
    foreach ($directory in @('downloads', 'secrets', 'logs', 'home/plugins', 'home/init.groovy.d', 'agent', 'seed', 'git', 'source', 'tools')) {
        New-Item -ItemType Directory -Path (Join-Path $LabRoot $directory) -Force | Out-Null
    }
    Protect-LabSecrets -Directory (Join-Path $LabRoot 'secrets')
    Write-LabJson -Path (Join-Path $LabRoot 'lab.marker') -Value ([ordered]@{ kind = 'jenkins-dotnet10-lab-v1'; labRoot = $LabRoot })
    $randomBytes = New-Object byte[] 36
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($randomBytes) } finally { $random.Dispose() }
    Write-LabText -Path (Join-Path $LabRoot 'secrets/admin-password.txt') -Text ([Convert]::ToBase64String($randomBytes))
    $warPath = Join-Path $LabRoot 'downloads/jenkins.war'
    $pluginManagerPath = Join-Path $LabRoot 'downloads/jenkins-plugin-manager.jar'
    Get-VerifiedLabDownload -Name 'jenkins.war' -Url 'https://get.jenkins.io/war-stable/2.580.3/jenkins.war' -Sha256 '39f69dbd41d78b050183684f81e2eb581bf032ed1c529e5d8fa8884b5fd062e2' -Destination $warPath -Cache $DownloadCachePath
    Get-VerifiedLabDownload -Name 'jenkins-plugin-manager.jar' -Url 'https://github.com/jenkinsci/plugin-installation-manager-tool/releases/download/2.17.0/jenkins-plugin-manager-2.17.0.jar' -Sha256 '791f4b82363b6ee5686c180cb203237b4452d25154102caa3c960d662714f497' -Destination $pluginManagerPath -Cache $DownloadCachePath
    $failClosedConfig = @'
<?xml version="1.0" encoding="UTF-8"?>
<hudson>
  <version>2.580.3</version>
  <numExecutors>0</numExecutors>
  <mode>NORMAL</mode>
  <useSecurity>true</useSecurity>
  <authorizationStrategy class="hudson.security.FullControlOnceLoggedInAuthorizationStrategy">
    <denyAnonymousReadAccess>true</denyAnonymousReadAccess>
  </authorizationStrategy>
  <securityRealm class="hudson.security.HudsonPrivateSecurityRealm">
    <disableSignup>true</disableSignup>
    <enableCaptcha>false</enableCaptcha>
  </securityRealm>
  <slaveAgentPort>-1</slaveAgentPort>
  <nodeProperties/>
  <globalNodeProperties/>
</hudson>
'@
    Write-LabText -Path (Join-Path $LabRoot 'home/config.xml') -Text $failClosedConfig
    Copy-Item -LiteralPath (Join-Path $ExampleRoot 'jenkins/bootstrap.groovy') -Destination (Join-Path $LabRoot 'home/init.groovy.d/01-bootstrap.groovy')
    Copy-Item -LiteralPath (Join-Path $ExampleRoot 'jenkins/jobs.groovy') -Destination (Join-Path $LabRoot 'home/init.groovy.d/02-jobs.groovy')
    Copy-Item -LiteralPath (Join-Path $ExampleRoot 'Jenkinsfile.manual') -Destination (Join-Path $LabRoot 'seed/Jenkinsfile.manual')
    Copy-Item -LiteralPath (Join-Path $ExampleRoot 'lab/Common.ps1') -Destination (Join-Path $LabRoot 'tools/Common.ps1')
    & $JavaPath -jar $pluginManagerPath --war $warPath --plugin-file (Join-Path $ExampleRoot 'jenkins/plugins.lock.txt') --plugin-download-directory (Join-Path $LabRoot 'home/plugins') --latest false
    if ($LASTEXITCODE -ne 0) { throw 'The pinned Jenkins plugin installation failed.' }

    $sourceRoot = Join-Path $LabRoot 'source'
    $bareRepository = Join-Path $LabRoot 'git/demo.git'
    Copy-CleanLabSource -From $ExampleRoot -To $sourceRoot -PrivateRoot $LabRoot
    & $gitPath -C $sourceRoot init -b main
    if ($LASTEXITCODE -ne 0) { throw 'Cannot initialize the dedicated source repository.' }
    & $gitPath -C $sourceRoot config --local user.name 'Jenkins Demo'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set the local demonstration Git identity.' }
    & $gitPath -C $sourceRoot config --local user.email 'demo@example.invalid'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set the local demonstration Git email.' }
    & $gitPath -C $sourceRoot add --all
    if ($LASTEXITCODE -ne 0) { throw 'Cannot stage the clean example source.' }
    & $gitPath -C $sourceRoot -c commit.gpgsign=false commit -m 'chore: initialize local Jenkins demo'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot commit the dedicated demonstration source.' }
    & $gitPath -C $sourceRoot branch develop
    if ($LASTEXITCODE -ne 0) { throw 'Cannot create the demonstration develop branch.' }
    & $gitPath -C (Join-Path $LabRoot 'git') init --bare $bareRepository
    if ($LASTEXITCODE -ne 0) { throw 'Cannot initialize the dedicated bare Git repository.' }
    & $gitPath -C $bareRepository symbolic-ref HEAD refs/heads/main
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set the bare repository default branch.' }
    & $gitPath -C $sourceRoot remote add origin $bareRepository
    if ($LASTEXITCODE -ne 0) { throw 'Cannot configure the local source remote.' }
    & $gitPath -C $sourceRoot push -u origin main develop
    if ($LASTEXITCODE -ne 0) { throw 'Cannot seed the bare repository with main and develop.' }
    $settings = [ordered]@{
        schemaVersion = 1
        labRoot = $LabRoot
        exampleRoot = $ExampleRoot
        javaPath = $JavaPath
        gitPath = $gitPath
        gitDaemonPath = $gitDaemonPath
        dotnetPath = $dotnetPath
        warPath = $warPath
        pluginManagerPath = $pluginManagerPath
        jenkinsUrl = 'http://127.0.0.1:8080/'
        repoUrl = 'git://127.0.0.1:9418/demo.git'
        controllerPort = 8080
        gitPort = 9418
        agentName = 'windows-dotnet'
        sourceRoot = $sourceRoot
        bareRepositoryPath = $bareRepository
    }
    Write-LabJson -Path (Join-Path $LabRoot 'lab-settings.json') -Value $settings
    Save-LabRuntime -LabRoot $LabRoot -Processes @()
    Write-Host "Initialized the dedicated lab: $LabRoot"
    Write-Host "Source checkout: $sourceRoot"
    Write-Host 'Credentials are private files under LabRoot/secrets. No password or token is printed.'
    exit 0
} catch { Write-Error -Message $_ -ErrorAction Continue; exit 1 }
