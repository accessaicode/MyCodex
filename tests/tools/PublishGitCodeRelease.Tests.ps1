$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

function Assert-True($Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

# Runs the real release script against a fixture: every GitCode call is replaced by an event
# recorder, so the test checks what is published and in which order, offline.
function Invoke-ReleaseFixture([bool]$FailInstallerUpload, [string[]]$ExistingTags = @(), [bool]$PublishRuntime = $false,
    [switch]$ChangeAfterManifest, [switch]$RejectSignature, [switch]$WrongAsset, [switch]$PrepareOnly,
    [switch]$LocalRuntime, [string]$ExistingRuntimeUrl) {
    $fixtureRoot = Join-Path $repoRoot ('temp\gitcode-release-test-' + [Guid]::NewGuid().ToString('N'))
    $global:gitCodeReleaseFixture = @{ Events = [Collections.Generic.List[string]]::new(); FailInstallerUpload = $FailInstallerUpload
        ExistingTags = $ExistingTags; ChangeAfterManifest = $ChangeAfterManifest; RejectSignature = $RejectSignature; WrongAsset = $WrongAsset }
    try {
        foreach ($relative in @('tools\gitcode', 'tools\build', 'tools\update', 'tools\authentication-center', 'tools\installer', 'artifacts\signed\9.9.9', 'updates')) {
            New-Item -ItemType Directory -Path (Join-Path $fixtureRoot $relative) -Force | Out-Null
        }
        foreach ($relative in @('tools\gitcode\Publish-GitCodeRelease.ps1', 'tools\gitcode\GitCodePublishing.ps1', 'tools\build\ScriptHelpers.ps1', 'tools\update\New-MyCodexUpdateManifest.ps1')) {
            Copy-Item -LiteralPath (Join-Path $repoRoot $relative) -Destination (Join-Path $fixtureRoot $relative)
        }
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'Version.props') -Encoding ASCII -Value '<Project><PropertyGroup><Version>9.9.9</Version></PropertyGroup></Project>'
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'artifacts\signed\9.9.9\MyCodex_v9.9.9_Setup.exe') -Encoding ASCII -Value 'fixture installer'
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'artifacts\signed\9.9.9\MyCodex_v9.9.9_Setup.exe.auth.json') -Encoding ASCII -Value '{}'
        $stable = Join-Path $fixtureRoot 'updates\stable.json'
        $previous = @{ runtimes = @(); app = @{ version = '8.2.0' } }
        if ($ExistingRuntimeUrl) {
            $previous.runtimes += @{ source = 'Bundled'; targetTriple = 'x86_64-pc-windows-msvc'; version = '0.171.0'
                asset = @{ url = $ExistingRuntimeUrl; fileName = 'codex-0.171.0-win32-x64.tgz'; size = 42 } }
        }
        [IO.File]::WriteAllText($stable, ($previous | ConvertTo-Json -Depth 5))
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'tools\installer\WindowsSigning.ps1') -Encoding ASCII -Value 'function Assert-MyCodexInstallerSignature($Path,$Version) { if ($global:gitCodeReleaseFixture.RejectSignature -or $Version -ne "9.9.9" -or -not (Test-Path -LiteralPath $Path)) { throw "Invalid installer" } }'
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'tools\authentication-center\Test-AuthenticationHostPackage.ps1') -Encoding ASCII -Value 'function Test-AuthenticationInstallerReceipt { param($InstallerPath) }'
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'tools\gitcode\Publish-GitCodeDistributionRepo.ps1') -Encoding ASCII -Value @'
param($RepoUrl, $CommitMessage, $GitUsername, $GitPassword)
$global:gitCodeReleaseFixture.Events.Add('distribution')
$global:LASTEXITCODE = 0
'@
        Add-Content -LiteralPath (Join-Path $fixtureRoot 'tools\update\New-MyCodexUpdateManifest.ps1') -Encoding ASCII -Value @'
if ($global:gitCodeReleaseFixture.ChangeAfterManifest) { [IO.File]::AppendAllText($InstallerPath, 'changed') }
$global:LASTEXITCODE = 0
'@
        Set-Content -LiteralPath (Join-Path $fixtureRoot 'tools\gitcode\Publish-GitCodeRuntime.ps1') -Encoding ASCII -Value @'
param($Owner, $Repo, $RepoUrl, $Token, $Version, $ManifestPath, [switch]$LocalManifestOnly)
$global:gitCodeReleaseFixture.Events.Add("runtime local=$LocalManifestOnly manifest=$([IO.Path]::GetFileName($ManifestPath))")
$global:LASTEXITCODE = 0
'@
        # Later definitions win when the script dot-sources the helpers.
        Add-Content -LiteralPath (Join-Path $fixtureRoot 'tools\gitcode\GitCodePublishing.ps1') -Encoding ASCII -Value @'
function Get-GitCodeToken { 'fixture-token' }
function Test-RemoteTagExists { param([string]$TagName) @($global:gitCodeReleaseFixture.ExistingTags) -contains $TagName }
function Remove-RemoteTagIfExists { param([string]$TagName) $global:gitCodeReleaseFixture.Events.Add("remove $TagName") }
function New-GitCodeRelease { param([string]$TagName, [string]$Name, [string]$Body) $global:gitCodeReleaseFixture.Events.Add("create $TagName") }
function Send-GitCodeReleaseFile {
    param([string]$TagName, [string]$Path)
    $name = [IO.Path]::GetFileName($Path)
    if ($global:gitCodeReleaseFixture.FailInstallerUpload -and $name.EndsWith('.exe')) { throw 'Injected installer upload failure' }
    $global:gitCodeReleaseFixture.Events.Add("upload $TagName/$name")
}
function Assert-GitCodePublicDownloadSize {
    param([string]$Url, [long]$ExpectedSize, [string]$Name)
    $global:gitCodeReleaseFixture.Events.Add("verify $Name")
}
'@

        Push-Location $fixtureRoot
        try {
            $arguments = @{ Token = 'fixture-token'; SkipInstallerBuild = $true; SkipStandardRuntimePublish = (-not $PublishRuntime); PrepareOnly = $PrepareOnly
                UniqueSuffix = 'fixture'; ReleaseNotesZhCn = 'zh'; ReleaseNotesEnUs = 'en' }
            if ($LocalRuntime) {
                $arguments.StandardRuntimeVersion = '0.171.0'
                $arguments.StandardRuntimePath = Join-Path $fixtureRoot 'local.tgz'
                [IO.File]::WriteAllText($arguments.StandardRuntimePath, 'fixture runtime')
            }
            & (Join-Path $fixtureRoot 'tools\gitcode\Publish-GitCodeRelease.ps1') @arguments | Out-Null
            if ($PrepareOnly -and $LocalRuntime) {
                $preview = Get-ChildItem -LiteralPath (Join-Path $fixtureRoot 'artifacts') -Filter stable.json -Recurse
                $manifest = Get-Content -LiteralPath $preview.FullName -Raw | ConvertFrom-Json
                Assert-True ($manifest.runtimes[0].asset.url -ceq 'local.tgz/download') 'Preview dropped its local runtime.'
            }
            return $null
        }
        catch { return $_.Exception.Message }
        finally {
            Pop-Location
            if ($FailInstallerUpload -or $PrepareOnly -or $ChangeAfterManifest -or $RejectSignature -or $LocalRuntime) {
                Assert-True ((Get-Content -LiteralPath $stable -Raw | ConvertFrom-Json).app.version -eq '8.2.0') 'Unpublished release changed the source manifest.'
            }
        }
    }
    finally {
        if (Test-Path -LiteralPath $fixtureRoot) { Remove-Item -LiteralPath $fixtureRoot -Recurse -Force }
    }
}

# The script checks `git remote` for a gitcode remote; the fixture has none.
function git { param([Parameter(ValueFromRemainingArguments = $true)]$Arguments) 'origin'; $global:LASTEXITCODE = 0 }
function Invoke-RestMethod {
    param([string]$Uri, [string]$Method, $Body, $TimeoutSec)
    if ($Uri -like '*/releases/updates-stable/attach_files/stable.json/download') {
        # Serve the manifest this run uploaded; the fixture runs from its own root.
        $live = Get-Content -LiteralPath (Join-Path (Get-Location) 'updates\stable.json') -Raw | ConvertFrom-Json
        if ($global:gitCodeReleaseFixture.WrongAsset) { $live.app.asset.sha256 = 'unexpected' }
        return $live
    }
    throw "Unexpected fixture API request: $Uri"
}

$failure = Invoke-ReleaseFixture -FailInstallerUpload $false
Assert-True ($null -eq $failure) "Fixture release failed: $failure"
$events = @($global:gitCodeReleaseFixture.Events)
$expected = @('create app-v9.9.9', 'upload app-v9.9.9/MyCodex_v9.9.9_Setup_fixture.exe', 'verify Installer',
    'distribution', 'remove updates-stable', 'create updates-stable', 'upload updates-stable/stable.json')
Assert-True (($events -join '|') -eq ($expected -join '|')) ('Unexpected publish order: ' + ($events -join ' > '))

$failure = Invoke-ReleaseFixture -PrepareOnly
Assert-True ($null -eq $failure -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Preview had side effects: $failure"
$failure = Invoke-ReleaseFixture -PrepareOnly -LocalRuntime
Assert-True ($null -eq $failure -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Local archive preview failed: $failure"
$failure = Invoke-ReleaseFixture -LocalRuntime -PublishRuntime $true
Assert-True ($failure -like '*-BundledCodexVersion*' -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Local archive published: $failure"
$failure = Invoke-ReleaseFixture -ExistingRuntimeUrl 'codex-0.171.0-win32-x64.tgz/download'
Assert-True ($failure -like '*direct npm URLs*' -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Relative runtime URL published: $failure"
foreach ($registry in @('registry.npmjs.org', 'registry.npmmirror.com')) {
    $failure = Invoke-ReleaseFixture -ExistingRuntimeUrl "https://$registry/@openai/codex/-/codex-0.171.0-win32-x64.tgz"
    Assert-True ($null -eq $failure -and $global:gitCodeReleaseFixture.Events[0] -eq 'verify Runtime package x86_64-pc-windows-msvc') "Existing npm URL was not checked: $failure"
}
$failure = Invoke-ReleaseFixture -RejectSignature -PublishRuntime $true
Assert-True ($failure -like '*Invalid installer*' -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Signature rejection was too late: $failure"
$failure = Invoke-ReleaseFixture -ExistingTags @('app-v9.9.9','app-v9.9.9-fixture')
Assert-True ($failure -like '*tag already exists*' -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Tag collision was not stopped: $failure"
$failure = Invoke-ReleaseFixture -WrongAsset
Assert-True ($failure -like '*does not match the expected installer*') "Wrong asset accepted for the same version: $failure"
$failure = Invoke-ReleaseFixture -FailInstallerUpload $false -ChangeAfterManifest
Assert-True ($failure -like '*Installer changed*' -and $global:gitCodeReleaseFixture.Events.Count -eq 0) "Changed setup was not rejected before publishing: $failure"

# A failed installer upload must leave the live pointer and the distribution repository alone.
$failure = Invoke-ReleaseFixture -FailInstallerUpload $true
Assert-True ($failure -like '*Injected installer upload failure*') "Installer upload failure was not reported: $failure"
$events = @($global:gitCodeReleaseFixture.Events)
Assert-True (-not ($events -contains 'remove updates-stable')) ('The stable pointer was removed before the installer existed: ' + ($events -join ' > '))
Assert-True (-not ($events -contains 'distribution')) ('The distribution repository was pushed before the installer existed: ' + ($events -join ' > '))

# The runtime step only refreshes the local manifest; the pointer still waits for the installer.
$failure = Invoke-ReleaseFixture -FailInstallerUpload $true -PublishRuntime $true
Assert-True ($failure -like '*Injected installer upload failure*') "Installer upload failure was not reported: $failure"
$events = @($global:gitCodeReleaseFixture.Events)
Assert-True ($events[0] -eq 'runtime local=True manifest=stable.json') ('Runtime publish was not local-only: ' + ($events -join ' > '))
Assert-True (-not ($events -contains 'remove updates-stable')) ('The runtime step moved the stable pointer: ' + ($events -join ' > '))

# Republishing an existing version uploads to a new release, leaving the live one downloadable.
$failure = Invoke-ReleaseFixture -FailInstallerUpload $false -ExistingTags @('app-v9.9.9')
Assert-True ($null -eq $failure) "Fixture republish failed: $failure"
$events = @($global:gitCodeReleaseFixture.Events)
Assert-True (-not ($events -contains 'remove app-v9.9.9')) ('The live release was deleted: ' + ($events -join ' > '))
Assert-True ($events -contains 'upload app-v9.9.9-fixture/MyCodex_v9.9.9_Setup_fixture.exe') ('Republish did not use a new release: ' + ($events -join ' > '))

Remove-Item Function:\git, Function:\Invoke-RestMethod
Write-Host 'GitCode release publish order checks passed.'
