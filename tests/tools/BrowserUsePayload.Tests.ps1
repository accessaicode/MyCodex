Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
. (Join-Path $repoRoot 'tools\build\ScriptHelpers.ps1')
$fixture = Join-Path $repoRoot ('artifacts\browser-payload-' + [Guid]::NewGuid().ToString('N'))
$scripts = Join-Path $fixture 'tools\runtime'
$source = Join-Path $fixture 'source'
$bundle = Join-Path $fixture 'runtime\browser\b1'
$utf8 = [Text.UTF8Encoding]::new($false)

function Write-FixtureFile([string]$Root, [string]$Relative, [string]$Text) {
    $path = Join-Path $Root $Relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
    [IO.File]::WriteAllText($path, $Text, $utf8)
}

$signatureChecks = [Collections.Generic.List[string]]::new()
$desktopPackages = @('sky', 'cua')
function Get-AuthenticodeSignature {
    param([string]$LiteralPath)
    $signatureChecks.Add([IO.Path]::GetFileName($LiteralPath))
    $certificate = [pscustomobject]@{}
    if ($LiteralPath.EndsWith('.msix')) {
        $certificate = [pscustomobject]@{Subject='CN=50BDFD77-8903-4850-9FFE-6E8522F64D5B';Issuer='CN=Microsoft Marketplace CA fixture'}
    }
    $certificate | Add-Member -MemberType ScriptMethod -Name GetNameInfo -Value { 'OpenAI OpCo, LLC' }
    [pscustomobject]@{ Status = 'Valid'; SignerCertificate = $certificate }
}

try {
    [IO.Directory]::CreateDirectory($scripts) | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\runtime\prepare-browser-use-runtime.ps1') -Destination $scripts
    Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\runtime\BrowserComponentPaths.ps1') -Destination $scripts
    $prepare = Join-Path $scripts 'prepare-browser-use-runtime.ps1'
    $pin = [ordered]@{ bundleId = 'b1'; runtimeVersion = 'fixture'; nodeVersion = 'fixture'; browserVersion = 'fixture'; cuaReplVersion = 'fixture'
        retainedPaths = @('manifest.json', 'bin/node.exe', 'bin/node_repl.exe', 'bin/node_modules/@oai/cua-repl/', 'bin/node_modules/@oai/browser-desktop/',
            'bin/node_modules/@oai/cua/dist/', 'bin/node_modules/classic-level/')
        manifestSha256 = ('0' * 64) }
    Write-FixtureFile $scripts 'browser-use-bundle.json' ($pin | ConvertTo-Json)
    $retained = @{
        'manifest.json' = '{"platform":"windows","arch":"x64","target":"windows-x64","runtime_archive_version":"fixture","node_version":"fixture","node_path":"bin/node.exe","node_repl_path":"bin/node_repl.exe","node_modules":"bin/node_modules"}'
        'bin/node.exe' = 'node fixture'
        'bin/node_repl.exe' = 'node repl fixture'
        'bin/node_modules/@oai/cua-repl/package.json' = '{"name":"@oai/cua-repl","version":"fixture"}'
        'bin/node_modules/@oai/cua-repl/bin/cua-repl.mjs' = 'repl fixture'
        'bin/node_modules/@oai/browser-desktop/package.json' = '{"name":"@oai/browser-desktop","version":"fixture"}'
        'bin/node_modules/@oai/browser-desktop/scripts/browser-service.mjs' = 'browser service fixture'
        'bin/node_modules/@oai/browser-desktop/scripts/browser-client.mjs' = 'browser client fixture'
        'bin/node_modules/@oai/cua/dist/client.js' = 'retained CUA JavaScript dependency'
        'bin/node_modules/classic-level/index.js' = 'retained browser storage dependency'
    }
    foreach ($entry in $retained.GetEnumerator()) { Write-FixtureFile $source $entry.Key $entry.Value }
    foreach ($relative in @('bin/README.md', 'bin/node_modules/.bin/playwright', 'bin/node_modules/sharp/lib/index.js',
        'bin/node_modules/playwright-core/index.js', 'bin/node_modules/@oai/sky/dist/client.js', 'bin/node_modules/@oai/cua/package.json')) {
        Write-FixtureFile $source $relative 'unused upstream file'
    }
    foreach ($package in $desktopPackages) {
        foreach ($relative in @('windows/codex-computer-use.exe', 'windows/swift/x64/codex-computer-use-swift.exe', 'windows/swift/x64/MSVCP140.dll')) {
            Write-FixtureFile $source ("bin/node_modules/@oai/$package/bin/" + $relative) 'desktop fixture'
        }
    }
    Write-FixtureFile $source 'bundle.json' 'old inventory must not be copied'
    & $prepare -SourceRuntime $source -UpdatePin
    & $prepare
    & $prepare -VerifyRoot $bundle
    foreach ($package in $desktopPackages) {
        if (Test-Path -LiteralPath (Join-Path $bundle "bin/node_modules/@oai/$package/bin")) { throw 'Desktop binaries survived preparation.' }
    }
    foreach ($entry in $retained.GetEnumerator()) {
        if ((Get-FileHash -LiteralPath (Join-Path $source $entry.Key)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $bundle $entry.Key)).Hash) { throw 'Preparation changed a retained file.' }
    }
    if ($signatureChecks.Count -ne 4 -or @($signatureChecks | Where-Object { $_ -notin @('node.exe', 'node_repl.exe') }).Count) { throw 'Only retained executable signatures should be required.' }
    $manifest = Get-Content -LiteralPath (Join-Path $bundle 'bundle.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifest.files.Count -ne $retained.Count) { throw 'Prepared inventory is not the exact retained payload.' }

    $before = (Get-FileHash -LiteralPath (Join-Path $bundle 'bundle.json')).Hash
    foreach ($package in $desktopPackages) {
        Write-FixtureFile $bundle "bin/node_modules/@oai/$package/bin/windows/codex-computer-use.exe" 'stale desktop file'
        foreach ($update in @($false, $true)) {
            try {
                if ($update) { & $prepare -UpdatePin } else { & $prepare -VerifyRoot $bundle }
                throw 'Desktop payload was accepted.'
            } catch { if ($_.Exception.Message -ne 'Browser Use bundle contains a file outside the reviewed allowlist.') { throw } }
        }
        Remove-DirectorySafely -Path (Join-Path $bundle "bin/node_modules/@oai/$package/bin") -AllowedRoot $bundle
    }
    if ((Get-FileHash -LiteralPath (Join-Path $bundle 'bundle.json')).Hash -ne $before) { throw 'Rejected payload changed its inventory.' }
    $pinPath = Join-Path $scripts 'browser-use-bundle.json'
    $reviewedPin = [IO.File]::ReadAllText($pinPath)
    $stalePin = $reviewedPin | ConvertFrom-Json
    $stalePin.retainedPaths = @($stalePin.retainedPaths) + 'bin/node_modules/moved-upstream/'
    [IO.File]::WriteAllText($pinPath, ($stalePin | ConvertTo-Json), $utf8)
    try {
        & $prepare -VerifyRoot $bundle
        throw 'A retained path without files was accepted.'
    } catch { if ($_.Exception.Message -ne 'Browser Use retained path matched no file; review the upstream layout.') { throw } }
    [IO.File]::WriteAllText($pinPath, $reviewedPin, $utf8)

    Write-FixtureFile $fixture 'runtime/browser/old/bin/desktop.exe' 'old output'
    Write-FixtureFile $fixture 'runtime/browser-host/h1/extension-host.exe' 'retired host'
    Write-FixtureFile $fixture 'runtime/browser-host/h2/extension-host.exe' 'active host'
    foreach ($package in $desktopPackages) {
        Write-FixtureFile $bundle "bin/node_modules/@oai/$package/bin/windows/codex-computer-use.exe" 'stale desktop file'
    }
    Remove-RetiredBrowserPayload -PackageSourceDir $fixture -BundleId 'b1'
    Remove-RetiredBrowserPayload -PackageSourceDir $fixture -BundleId 'b1'
    if (Test-Path -LiteralPath (Join-Path $fixture 'runtime/browser/old')) { throw 'Old bundle survived output cleanup.' }
    foreach ($package in $desktopPackages) {
        if (Test-Path -LiteralPath (Join-Path $bundle "bin/node_modules/@oai/$package/bin")) { throw 'Stale native files survived output cleanup.' }
    }
    Remove-RetiredBrowserPayload -PackageSourceDir $fixture -BundleId 'h2' -Payload 'browser-host'
    if (Test-Path -LiteralPath (Join-Path $fixture 'runtime/browser-host/h1')) { throw 'Old extension host survived output cleanup.' }
    if (-not (Test-Path -LiteralPath (Join-Path $fixture 'runtime/browser-host/h2/extension-host.exe'))) { throw 'Cleanup changed the active extension host.' }
    & $prepare -VerifyRoot $bundle
    try {
        Remove-RetiredBrowserPayload -PackageSourceDir $fixture -BundleId '../escape'
        throw 'Unsafe bundle identity was accepted.'
    } catch { if ($_.Exception.Message -ne 'Invalid Browser Use bundle identity.') { throw } }
    Write-Output 'Browser payload allowlist preparation, unchanged retained files, desktop rejection, read-only verification and output cleanup passed.'

    foreach ($script in 'prepare-browser-components.ps1','expand-browser-package.ps1','prepare-browser-extension-host.ps1') {
        Copy-Item -LiteralPath (Join-Path $repoRoot "tools\runtime\$script") -Destination $scripts
    }
    Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\build\ScriptHelpers.ps1') -Destination (New-Item -ItemType Directory -Path (Join-Path $fixture 'tools\build')).FullName
    $restore = Join-Path $scripts 'prepare-browser-components.ps1'
    $native = Join-Path $fixture 'runtime\browser-host\h3\extension-host.exe'
    $hostBytes = 'fixture host'
    Write-FixtureFile $fixture 'compact/host/extension-host.exe' $hostBytes
    $hostSha = (Get-FileHash -LiteralPath (Join-Path $fixture 'compact/host/extension-host.exe')).Hash
    Write-FixtureFile $scripts 'browser-extension-host.json' (@{
        bundleId='h3';pluginVersion='1.0';fileName='extension-host.exe';size=$hostBytes.Length;sha256=$hostSha
    } | ConvertTo-Json)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Add-Type -AssemblyName System.IO.Compression
    function Write-TestArchive([string]$File, $Items) {
        $testZip = [IO.Compression.ZipFile]::Open($File, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($pair in $Items.GetEnumerator()) {
                $bytes = $utf8.GetBytes($pair.Value)
                $out = $testZip.CreateEntry($pair.Key).Open()
                try { $out.Write($bytes,0,$bytes.Length) } finally { $out.Dispose() }
            }
        } finally { $testZip.Dispose() }
    }
    $testArchive = Join-Path $fixture 'compact.zip'
    $content = @{ 'host/extension-host.exe' = $hostBytes; 'browser/bundle.json' = [IO.File]::ReadAllText((Join-Path $bundle 'bundle.json')) }
    $chrome = 'app/resources/plugins/openai-bundled/plugins/chrome'
    $packageFiles = @{
        "$chrome/extension-host/windows/x64/extension-host.exe" = $hostBytes
        "$chrome/.codex-plugin/plugin.json" = '{"name":"chrome","version":"1.0"}'
        'app/resources/cua_node/bin/node_modules/@oai/sky/bin/tool.exe' = 'must be skipped'
    }
    foreach ($entry in $retained.GetEnumerator()) {
        $content["browser/$($entry.Key)"] = $entry.Value
        $packageFiles["app/resources/cua_node/$($entry.Key)"] = $entry.Value
    }
    Write-TestArchive $testArchive $content
    $sha = [Security.Cryptography.SHA256]::Create()
    $blocks = foreach ($item in $packageFiles.GetEnumerator()) {
        $bytes = $utf8.GetBytes($item.Value)
        '<File Name="{0}" Size="{1}"><Block Hash="{2}"/></File>' -f $item.Key,$bytes.Length,[Convert]::ToBase64String($sha.ComputeHash($bytes))
    }
    $sha.Dispose()
    $packageFiles['AppxBlockMap.xml'] = '<BlockMap HashMethod="http://www.w3.org/2001/04/xmlenc#sha256">' + ($blocks -join '') + '</BlockMap>'
    $packageFiles['AppxManifest.xml'] = '<Package><Identity Name="OpenAI.Codex" Version="1.2.3.4" Publisher="CN=50BDFD77-8903-4850-9FFE-6E8522F64D5B" ProcessorArchitecture="x64"/></Package>'
    $testMsix = Join-Path $fixture 'official.msix'
    Write-TestArchive $testMsix $packageFiles
    $transport = @{packageVersion='1.2.3.4';msixSha256=(Get-FileHash -LiteralPath $testMsix).Hash;archiveSha256=(Get-FileHash -LiteralPath $testArchive).Hash}
    Write-FixtureFile $scripts 'browser-source.json' ($transport | ConvertTo-Json)
    $downloads = [Collections.Generic.List[string]]::new()
    $offline = $false
    function Invoke-WebRequest {
        param($Uri, $OutFile, [switch]$UseBasicParsing, $TimeoutSec, $MaximumRedirection)
        $downloads.Add($Uri)
        if ($Uri -ceq "https://github.com/accessaicode/MyCodex/releases/download/browser-components-1.2.3.4-$($transport.archiveSha256.Substring(0,12))/browser-components.zip") {
            if ($offline) { throw 'Release unavailable' }
            Copy-Item -LiteralPath $testArchive -Destination $OutFile
        } elseif ($Uri -ceq 'https://persistent.oaistatic.com/codex-app-prod/releases/1.2.3.4/ChatGPT-x64.msix') {
            Copy-Item -LiteralPath $testMsix -Destination $OutFile
        } else { throw 'Unexpected download address.' }
    }
    Remove-DirectorySafely -Path $bundle -AllowedRoot $fixture
    & $restore
    & $restore
    Write-FixtureFile $bundle 'bin/node.exe' 'corrupt'
    & $restore
    if ($downloads.Count -ne 1 -or [IO.File]::ReadAllText($native) -ne $hostBytes -or
        [IO.File]::ReadAllText((Join-Path $bundle 'bin/node.exe')) -ne 'node fixture') { throw 'Cold restore, reuse or repair failed.' }
    $cached = Join-Path $fixture ('temp\browser-components\' + $transport.archiveSha256 + '.zip')
    [IO.File]::WriteAllText($cached, 'bad cache')
    [IO.File]::WriteAllText($native, 'keep until repaired')
    [IO.File]::AppendAllText($testArchive, 'tampered')
    try { & $restore; throw 'Tampered download accepted.' }
    catch { if ($_.Exception.Message -ne 'Browser component download checksum mismatch.') { throw } }
    if ([IO.File]::ReadAllText($native) -ne 'keep until repaired') { throw 'Failed restore damaged the existing host.' }
    $offline = $true
    & $restore
    if ($downloads.Count -ne 4 -or [IO.File]::ReadAllText($native) -ne $hostBytes) { throw 'Pinned MSIX fallback failed.' }
    $packageFiles['app/resources/cua_node/bin/node.exe'] = 'node altered'
    $bad = Join-Path $fixture 'bad.msix'
    Write-TestArchive $bad $packageFiles
    $expand = Join-Path $scripts 'expand-browser-package.ps1'
    try {
        & $expand -ArchivePath $bad -Sha256 (Get-FileHash -LiteralPath $bad).Hash -PackageVersion 1.2.3.4 -Destination (Join-Path $fixture 'bad')
        throw 'Invalid block accepted.'
    } catch { if ($_.Exception.Message -notlike 'Package block hash mismatch*') { throw } }
    $bad = Join-Path $fixture 'escape.zip'
    Write-TestArchive $bad @{'browser/bin/node_modules/classic-level/../../escape'='bad'}
    try {
        & $expand -ArchivePath $bad -Sha256 (Get-FileHash -LiteralPath $bad).Hash -Destination (Join-Path $fixture 'escape')
        throw 'Unsafe compact entry accepted.'
    } catch { if ($_.Exception.Message -ne 'Unsafe browser package path.') { throw } }
    Write-Output 'Cold browser restore, cache repair, tamper rejection, pinned MSIX fallback, block map and path checks passed.'
} finally {
    Remove-DirectorySafely -Path $fixture -AllowedRoot (Join-Path $repoRoot 'artifacts')
}
