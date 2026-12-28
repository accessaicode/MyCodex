# Restore the two reviewed payloads together. Only the maintainer updater reads the latest feed.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
. (Join-Path $PSScriptRoot 'BrowserComponentPaths.ps1')
. (Join-Path $repoRoot 'tools\build\ScriptHelpers.ps1')
$browser = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'browser-use-bundle.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$native = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'browser-extension-host.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'browser-source.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$version = $source.packageVersion
$hash = $source.archiveSha256
if ($version -notmatch '^[0-9]+(\.[0-9]+){3}$' -or $hash -notmatch '^[a-fA-F0-9]{64}$' -or
    $source.msixSha256 -notmatch '^[a-fA-F0-9]{64}$' -or $browser.bundleId -cnotmatch '^b[0-9]+$' -or
    $native.bundleId -cnotmatch '^h[0-9]+$') { throw 'Invalid browser component pin.' }
$targets = [ordered]@{
    browser = Join-Path $repoRoot ('runtime\browser\' + $browser.bundleId)
    host = Join-Path $repoRoot ('runtime\browser-host\' + $native.bundleId)
}
$runtimeScript = Join-Path $PSScriptRoot 'prepare-browser-use-runtime.ps1'
$hostScript = Join-Path $PSScriptRoot 'prepare-browser-extension-host.ps1'
$cache = Join-Path $repoRoot 'temp\browser-components'
Assert-UnlinkedAncestors $cache
[IO.Directory]::CreateDirectory($cache) | Out-Null
$zip = Join-Path $cache "$hash.zip"
$stage = Join-Path $cache ([guid]::NewGuid().ToString('N').Substring(0, 12))
$payload = Join-Path $stage 'payload'

function Get-BrowserPayload {
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $expand = Join-Path $PSScriptRoot 'expand-browser-package.ps1'
    Assert-UnlinkedAncestors $zip
    if (-not (Test-Path -LiteralPath $zip -PathType Leaf) -or (Get-FileHash -LiteralPath $zip).Hash -ine $hash) {
        $download = Join-Path $stage 'browser-components.zip'
        $tag = "browser-components-$version-$($hash.Substring(0, 12))"
        $url = "https://github.com/accessaicode/MyCodex/releases/download/$tag/browser-components.zip"
        Write-Host "Downloading browser components for $version..."
        try {
            Invoke-WebRequest -Uri $url -OutFile $download -UseBasicParsing -TimeoutSec 180
        } catch {
            Write-Host "Compact download unavailable. Restoring from the pinned official package $version..."
            $msix = Join-Path $stage 'ChatGPT-x64.msix'
            $url = "https://persistent.oaistatic.com/codex-app-prod/releases/$version/ChatGPT-x64.msix"
            Invoke-WebRequest -Uri $url -OutFile $msix -UseBasicParsing -TimeoutSec 900 -MaximumRedirection 0
            & $expand -ArchivePath $msix -Sha256 $source.msixSha256 -PackageVersion $version -Destination $payload
            $plugin = Get-Content -LiteralPath (Join-Path $payload 'plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($plugin.name -cne 'chrome' -or $plugin.version -cne $native.pluginVersion) { throw 'Unexpected Chrome plugin version.' }
            return
        }
        if ((Get-FileHash -LiteralPath $download).Hash -ine $hash) { throw 'Browser component download checksum mismatch.' }
        Move-Item -LiteralPath $download -Destination $zip -Force
    }
    & $expand -ArchivePath $zip -Sha256 $hash -Destination $payload
}

function Install-BrowserPayload([string[]]$Missing) {
    $backups = @()
    $installed = @()
    try {
        foreach ($key in $Missing) {
            $path = $targets[$key]
            Assert-UnlinkedAncestors $path
            if (Test-Path -LiteralPath $path) {
                Assert-UnlinkedTree $path
                [IO.Directory]::Move($path, (Join-Path $stage "old-$key"))
                $backups += $key
            }
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
            [IO.Directory]::Move((Join-Path $payload $key), $path)
            $installed += $key
        }
    } catch {
        foreach ($key in $installed) { [IO.Directory]::Move($targets[$key], (Join-Path $payload $key)) }
        foreach ($key in $backups) { [IO.Directory]::Move((Join-Path $stage "old-$key"), $targets[$key]) }
        throw
    }
}

$installedBoth = $false
$stageCreated = $false
$lockPath = Join-Path $cache 'prepare.lock'
Assert-UnlinkedAncestors $lockPath
$lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
try {
    $missing = @()
    foreach ($key in $targets.Keys) {
        $path = $targets[$key]
        Assert-UnlinkedAncestors $path
        $verify = if ($key -eq 'browser') { $runtimeScript } else { $hostScript }
        try { & $verify -VerifyRoot $path }
        catch {
            if (Test-Path -LiteralPath $path) { Assert-UnlinkedTree $path }
            Write-Host "Restoring $key. $($_.Exception.Message)"
            $missing += $key
        }
    }
    if (-not $missing.Count) { return }
    New-Item -ItemType Directory -Path $stage | Out-Null
    $stageCreated = $true
    Get-BrowserPayload
    & $runtimeScript -InventoryRoot (Join-Path $payload 'browser')
    & $hostScript -VerifyRoot (Join-Path $payload 'host')
    Install-BrowserPayload $missing
    $installedBoth = $true
} finally {
    $lock.Dispose()
    if ($stageCreated) {
        Assert-UnlinkedAncestors $stage
        if (-not $installedBoth -and (Get-ChildItem -LiteralPath $stage -Filter 'old-*' -Force)) {
            Write-Warning "Browser rollback incomplete. Previous files preserved at $stage"
        } else {
            Remove-DirectorySafely -Path $stage -AllowedRoot $cache
        }
    }
}
