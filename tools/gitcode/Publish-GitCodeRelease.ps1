param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",

    [string]$Owner = "gcw_SpGZ48lW",

    [string]$Repo = "mycodex-updates",

    [string]$RepoUrl,

    [string]$Token = $env:GITCODE_TOKEN,

    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]*$')][string]$Channel = "stable",

    [string]$ReleaseNotesZhCn = "",

    [string]$ReleaseNotesEnUs = "",

    [string]$BundledCodexVersion = "latest",

    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]*$')][string]$UniqueSuffix,

    [string]$StandardRuntimePath,

    [string]$StandardRuntimeVersion,

    [switch]$SkipInstallerBuild,

    [switch]$SkipStandardRuntimePublish,

    [switch]$SkipDistributionRepoPublish,

    [switch]$PrepareOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not $PrepareOnly -and (-not [string]::IsNullOrWhiteSpace($StandardRuntimePath) -or
    -not [string]::IsNullOrWhiteSpace($StandardRuntimeVersion))) {
    throw 'GitCode does not upload runtime archives. Use -BundledCodexVersion for verified npm URLs or -PrepareOnly for a local archive.'
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$versionPropsPath = Join-Path $repoRoot "Version.props"
$installerScript = Join-Path $repoRoot "tools\installer\build-installer.ps1"
$manifestScript = Join-Path $repoRoot "tools\update\New-MyCodexUpdateManifest.ps1"
$distributionScript = Join-Path $repoRoot "tools\gitcode\Publish-GitCodeDistributionRepo.ps1"
$runtimeScript = Join-Path $repoRoot "tools\gitcode\Publish-GitCodeRuntime.ps1"
$gitCodeApiBase = "https://api.gitcode.com/api/v5"
$script:CachedGitCodeToken = $null
. (Join-Path $repoRoot "tools\gitcode\GitCodePublishing.ps1")
. (Join-Path $repoRoot "tools\build\ScriptHelpers.ps1")

if ([string]::IsNullOrWhiteSpace($RepoUrl)) {
    $RepoUrl = "https://gitcode.com/$Owner/$Repo.git"
}

if ([string]::IsNullOrWhiteSpace($Token)) {
    $Token = [Environment]::GetEnvironmentVariable("GITCODE_TOKEN", "User")
}

if ([string]::IsNullOrWhiteSpace($Token)) {
    $Token = [Environment]::GetEnvironmentVariable("GITCODE_TOKEN", "Machine")
}

$sourceRemotes = @(git remote)
if ($sourceRemotes -contains "gitcode") {
    throw "Source repository still has a 'gitcode' remote. Remove it first to avoid publishing source code to GitCode."
}

$version = Get-AppVersion -Path $versionPropsPath
if ([string]::IsNullOrWhiteSpace($UniqueSuffix)) {
    $UniqueSuffix = [DateTime]::UtcNow.ToString("yyyyMMddHHmmss")
}

$releaseTag = "app-v$version"
# Republishing a version must not delete the release the live pointer still downloads from.
if (-not $PrepareOnly -and (Test-RemoteTagExists -TagName $releaseTag)) {
    $releaseTag = "app-v$version-$UniqueSuffix"
    if (Test-RemoteTagExists -TagName $releaseTag) { throw 'Installer release tag already exists. Use a new suffix.' }
}
$stableTag = "updates-$Channel"
$packageBaseUrl = "$gitCodeApiBase/repos/$Owner/$Repo/releases/$releaseTag/attach_files/"
$installerPath = Join-Path $repoRoot "artifacts\signed\$version\MyCodex_v$($version)_Setup.exe"

if (-not $SkipInstallerBuild) {
    & $installerScript `
        -Configuration $Configuration -Sign `
        -BundledCodexVersion $BundledCodexVersion
    if ($LASTEXITCODE -ne 0) {
        throw "Installer build failed."
    }
}

if (-not (Test-Path -LiteralPath $installerPath)) {
    throw "Installer was not found: $installerPath"
}

. (Join-Path $repoRoot 'tools\authentication-center\Test-AuthenticationHostPackage.ps1')
. (Join-Path $repoRoot 'tools\installer\WindowsSigning.ps1')
Test-AuthenticationInstallerReceipt -InstallerPath $installerPath
Assert-MyCodexInstallerSignature $installerPath $version
# Previews and interrupted uploads must never change the input of a later runtime publication.
$installerDirectory = Join-Path (Split-Path -Parent $installerPath) ('release-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($installerDirectory)
$channelPath = Join-Path $repoRoot "updates\$Channel.json"
$manifestPath = Join-Path $installerDirectory "$Channel.json"
if (Test-Path -LiteralPath $channelPath) { Copy-Item -LiteralPath $channelPath -Destination $manifestPath }
$uniqueInstallerName = "MyCodex_v$version`_Setup_$UniqueSuffix.exe"
$uniqueInstallerPath = Join-Path $installerDirectory $uniqueInstallerName
Copy-Item -LiteralPath $installerPath -Destination $uniqueInstallerPath -Force
Copy-Item -LiteralPath ($installerPath + '.auth.json') -Destination ($uniqueInstallerPath + '.auth.json') -Force

if (-not $PrepareOnly -and -not $SkipStandardRuntimePublish) {
    $runtimePublishArguments = @{
        Owner = $Owner
        Repo = $Repo
        RepoUrl = $RepoUrl
        Token = Get-GitCodeToken
        ManifestPath = $manifestPath
        # This script publishes the distribution repo and pointer after the installer upload.
        LocalManifestOnly = $true
    }
    if (-not [string]::IsNullOrWhiteSpace($BundledCodexVersion) -and
        -not [string]::Equals($BundledCodexVersion.Trim(), "latest", [StringComparison]::OrdinalIgnoreCase)) {
        $runtimePublishArguments.Version = $BundledCodexVersion.Trim()
    }

    & $runtimeScript @runtimePublishArguments
    if ($LASTEXITCODE -ne 0) {
        throw "Standard runtime publish failed."
    }
}

& $manifestScript `
    -Version $version `
    -InstallerPath $uniqueInstallerPath `
    -PackageBaseUrl $packageBaseUrl `
    -Channel $Channel `
    -OutputPath $manifestPath `
    -ReleaseNotesZhCn $ReleaseNotesZhCn `
    -ReleaseNotesEnUs $ReleaseNotesEnUs `
    -StandardRuntimePath $StandardRuntimePath `
    -StandardRuntimeVersion $StandardRuntimeVersion `
    -AssetUrlSuffix "/download" `
    -PreserveExistingRuntimes `
    -EscapeNonAscii
if ($PrepareOnly) {
    Write-Host ""
    Write-Host "Release prepared without publishing:"
    Write-Host "  Version:   $version"
    Write-Host "  Installer: $uniqueInstallerPath"
    Write-Host "  Manifest:  $manifestPath"
    return
}

$gitCodeTokenForPublish = Get-GitCodeToken

# Clients read only the stable pointer. Publish and verify the installer first, so a failed
# upload leaves the previous pointer (and every client's update check) untouched.
$manifestLock = [IO.File]::OpenRead($manifestPath)
try {
    $expected = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $manifestAsset = $expected.app.asset
    if ($expected.app.version -cne $version -or $expected.packageBaseUrl -cne $packageBaseUrl -or
        $manifestAsset.fileName -cne $uniqueInstallerName -or $manifestAsset.url -cne "$uniqueInstallerName/download") {
        throw 'The manifest does not target the prepared installer.'
    }
    # The new release changes packageBaseUrl, so inherited relative runtime URLs would point at missing attachments.
    foreach ($runtime in $expected.runtimes) {
        if ($runtime.source -ne 'Bundled') { continue }
        $asset = $runtime.asset
        if ($asset.url -cnotmatch '\Ahttps://registry\.(npmjs\.org|npmmirror\.com)/@openai/codex/-/codex-[A-Za-z0-9.+-]+\.tgz\z') {
            throw 'Bundled runtime entries require direct npm URLs. Refresh the runtime manifest before publishing.'
        }
        if ($SkipStandardRuntimePublish) {
            Assert-GitCodePublicDownloadSize -Url $asset.url -ExpectedSize ([long]$asset.size) -Name "Runtime package $($runtime.targetTriple)"
        }
    }
    $installer = [IO.File]::OpenRead($uniqueInstallerPath)
    try {
        if ($installer.Length -ne $manifestAsset.size -or (Get-FileHash -InputStream $installer -Algorithm SHA256).Hash -ine $manifestAsset.sha256) {
            throw 'Installer changed after manifest verification. Refusing to publish.'
        }
        Assert-MyCodexInstallerSignature $uniqueInstallerPath $version
        $releaseBody = "$ReleaseNotesZhCn`n`n$ReleaseNotesEnUs".Trim()
        New-GitCodeRelease -TagName $releaseTag -Name "MyCodex $version" -Body $releaseBody
        Send-GitCodeReleaseFile -TagName $releaseTag -Path $uniqueInstallerPath
    } finally { $installer.Dispose() }
    $assetUrl = "$packageBaseUrl$($manifestAsset.url)"
    Assert-GitCodePublicDownloadSize -Url $assetUrl -ExpectedSize ([long]$manifestAsset.size) -Name "Installer"

    Copy-Item -LiteralPath $manifestPath -Destination $channelPath -Force
    if (-not $SkipDistributionRepoPublish) {
        & $distributionScript `
            -RepoUrl $RepoUrl `
            -CommitMessage "Publish MyCodex $version $Channel update manifest" `
            -GitUsername $Owner `
            -GitPassword $gitCodeTokenForPublish
        if ($LASTEXITCODE -ne 0) {
            throw "Distribution repository publish failed."
        }
    }

    # GitCode cannot overwrite an attachment; the pointer is missing only while this small file uploads.
    Remove-RemoteTagIfExists -TagName $stableTag
    New-GitCodeRelease -TagName $stableTag -Name "Stable Update Manifest" -Body "Stable manifest pointer for MyCodex update checks."
    Send-GitCodeReleaseFile -TagName $stableTag -Path $manifestPath
} finally { $manifestLock.Dispose() }

$manifestUrl = "$gitCodeApiBase/repos/$Owner/$Repo/releases/$stableTag/attach_files/$Channel.json/download"
$manifest = Invoke-RestMethod -Uri $manifestUrl -TimeoutSec 120
Assert-GitCodeAppManifest $expected $manifest

Write-Host ""
Write-Host "GitCode release published:"
Write-Host "  Version:  $version"
Write-Host "  Manifest: $manifestUrl"
Write-Host "  Asset:    $assetUrl"
