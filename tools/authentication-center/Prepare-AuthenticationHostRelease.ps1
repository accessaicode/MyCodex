[CmdletBinding()]
param([string]$DestinationRoot)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($DestinationRoot)) { $DestinationRoot = Join-Path $repoRoot 'runtime\auth-core' }
$destination = [IO.Path]::GetFullPath($DestinationRoot)
$tag = 'auth-core-v0.6.2'
$name = 'mycodex-auth-host-0.6.2-x86_64-pc-windows-msvc.zip'
$archiveSha256 = 'ea36cc20f45b9253c1a46ee97e405bd2969990d6de31f51a1e5f296b86405a8a'
$executableSha256 = '37ce76718f25e56df4152c5cedfb994a88010e54837a91cf94e33948a644723b'
$sourceRevision = 'b88878d3c13e4597219b5408bcbb0765f6b5b8fd'
. (Join-Path $PSScriptRoot 'Test-AuthenticationHostPackage.ps1')

$existingExecutable = Join-Path $destination 'mycodex-auth-host.exe'
# Test-AuthenticationHostPackage runs the executable; only a copy of the pinned build may run.
if ((Test-Path -LiteralPath (Join-Path $destination 'mycodex-auth-host.manifest.json') -PathType Leaf) -and
    (Test-Path -LiteralPath $existingExecutable -PathType Leaf) -and
    (Get-FileHash -LiteralPath $existingExecutable -Algorithm SHA256).Hash -ieq $executableSha256) {
    try {
        $existing = Test-AuthenticationHostPackage -PackageRoot $destination
        if ($existing.sha256 -ceq $executableSha256 -and $existing.sourceRevision -ceq $sourceRevision) {
            Write-Host "Using verified authentication core in runtime: $tag"
            return
        }
    } catch {
        # An invalid local package is replaced only after a fixed release verifies.
    }
}

$cacheRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "temp\auth-core-release\$sourceRevision"))
$allowedRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'temp\auth-core-release')).TrimEnd('\') + '\'
if (-not $cacheRoot.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Unsafe authentication core cache path.'
}
[IO.Directory]::CreateDirectory($cacheRoot) | Out-Null
$archivePath = Join-Path $cacheRoot $name
if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf) -or
    (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -ine $archiveSha256) {
    $temporary = Join-Path $cacheRoot ($name + '.' + [guid]::NewGuid().ToString('N') + '.download')
    try {
        $url = "https://api.gitcode.com/api/v5/repos/gcw_SpGZ48lW/mycodex-auth-host/releases/$tag/attach_files/$name/download"
        Invoke-WebRequest -Uri $url -OutFile $temporary -UseBasicParsing -TimeoutSec 120
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ine $archiveSha256) {
            throw 'GitCode authentication archive differs from the pinned SHA-256.'
        }
        Move-Item -LiteralPath $temporary -Destination $archivePath -Force
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}

$stage = Join-Path $cacheRoot ('stage-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($stage) | Out-Null
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $expected = @('mycodex-auth-host.exe', 'mycodex-auth-host.manifest.json', 'LICENSE', 'RUNTIME.md', 'dependencies.txt')
        if ($archive.Entries.Count -ne $expected.Count -or
            @($archive.Entries | Where-Object { $_.FullName -cnotin $expected }).Count -ne 0) {
            throw 'Authentication core archive has unexpected entries.'
        }
        foreach ($fileName in @('mycodex-auth-host.exe', 'mycodex-auth-host.manifest.json', 'LICENSE')) {
            $entry = $archive.GetEntry($fileName)
            if ($null -eq $entry) { throw "Authentication core archive is missing $fileName" }
            $inputStream = $entry.Open()
            $outputStream = [IO.File]::Create((Join-Path $stage $fileName))
            try { $inputStream.CopyTo($outputStream) }
            finally { $outputStream.Dispose(); $inputStream.Dispose() }
        }
    } finally { $archive.Dispose() }
    if ((Get-FileHash -LiteralPath (Join-Path $stage 'mycodex-auth-host.exe') -Algorithm SHA256).Hash -ine $executableSha256) {
        throw 'Extracted authentication executable differs from the pinned SHA-256.'
    }
    $package = Test-AuthenticationHostPackage -PackageRoot $stage
    if ($package.sha256 -cne $executableSha256 -or $package.sourceRevision -cne $sourceRevision) {
        throw 'Authentication core Windows identity differs from the pinned release.'
    }
    [IO.Directory]::CreateDirectory($destination) | Out-Null
    foreach ($fileName in @('mycodex-auth-host.exe', 'mycodex-auth-host.manifest.json', 'LICENSE')) {
        Copy-Item -LiteralPath (Join-Path $stage $fileName) -Destination (Join-Path $destination $fileName) -Force
    }
    Test-AuthenticationHostPackage -PackageRoot $destination | Out-Null
    Write-Host "Prepared authentication core $tag from the pinned GitCode release."
} finally {
    $resolvedStage = [IO.Path]::GetFullPath($stage)
    if ($resolvedStage.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolvedStage)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
