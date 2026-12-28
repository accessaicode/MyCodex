param(
    [Parameter(Mandatory)][string]$ArchivePath,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [ValidatePattern('^[0-9]+(\.[0-9]+){3}$')][string]$PackageVersion
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BrowserComponentPaths.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$pin = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'browser-use-bundle.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$destination = [IO.Path]::GetFullPath($Destination)
Assert-UnlinkedAncestors $destination
Assert-UnlinkedAncestors $ArchivePath
if (Test-Path -LiteralPath $destination) { throw 'Browser extraction requires a new staging directory.' }

function Read-PackageXml([string]$Name) {
    $entry = $archive.GetEntry($Name)
    if (-not $entry -or $entry.Length -gt 16MB) { throw "Missing or oversized $Name." }
    $stream = $entry.Open()
    $reader = [Xml.XmlReader]::Create($stream)
    try {
        $doc = [Xml.XmlDocument]::new()
        $doc.XmlResolver = $null
        $doc.Load($reader)
        return $doc
    } finally { $reader.Dispose(); $stream.Dispose() }
}

function Get-OfficialBlockMap {
    $signature = Get-AuthenticodeSignature -LiteralPath $ArchivePath
    $publisher = 'CN=50BDFD77-8903-4850-9FFE-6E8522F64D5B'
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -ne $publisher -or
        $signature.SignerCertificate.Issuer -notlike 'CN=Microsoft Marketplace CA *') { throw 'Invalid Microsoft Store signature on the Codex package.' }
    $identity = (Read-PackageXml 'AppxManifest.xml').Package.Identity
    if ($identity.Name -cne 'OpenAI.Codex' -or $identity.Publisher -ne $publisher -or
        $identity.ProcessorArchitecture -cne 'x64' -or $identity.Version -cne $PackageVersion) { throw 'Unexpected Codex package identity.' }
    $map = (Read-PackageXml 'AppxBlockMap.xml').BlockMap
    if ($map.HashMethod -cne 'http://www.w3.org/2001/04/xmlenc#sha256') { throw 'Unsupported package block hash.' }
    $index = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($item in $map.File) { $index.Add($item.Name.Replace('\','/'), $item) }
    return $index
}

function Copy-VerifiedEntry($Entry, [string]$Relative, $BlockFile) {
    if ($Relative -match '(^/|\\|:|//)' -or (($Entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000 -or
        ($Entry.ExternalAttributes -band 0x400) -or $Entry.Length -gt 192MB) { throw 'Unsafe browser package entry.' }
    foreach ($part in $Relative.Split('/')) {
        if (-not $part -or $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $part.EndsWith('.') -or $part.EndsWith(' ') -or
            $part -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)') { throw 'Unsafe browser package path.' }
    }
    $path = [IO.Path]::GetFullPath((Join-Path $destination $Relative))
    if (-not $path.StartsWith($destination + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Browser package escaped staging.' }
    if ($PackageVersion) {
        if (-not $BlockFile -or [long]$BlockFile.Size -ne $Entry.Length) { throw 'Invalid package block map entry.' }
        $blocks = $BlockFile.SelectNodes("*[local-name()='Block']")
        if ($blocks.Count -ne [Math]::Ceiling($Entry.Length / 65536)) { throw 'Invalid package block count.' }
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
    $source = $Entry.Open()
    try {
        $target = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
        try {
            for ($offset = 0; $offset -lt $Entry.Length; $offset += 65536) {
                $length = [int][Math]::Min([long]65536, $Entry.Length - $offset)
                $read = 0
                while ($read -lt $length) {
                    $n = $source.Read($buffer, $read, $length - $read)
                    if ($n -eq 0) { throw 'Truncated browser package entry.' }
                    $read += $n
                }
                if ($PackageVersion -and [Convert]::ToBase64String($hasher.ComputeHash($buffer, 0, $length)) -cne $blocks[$offset / 65536].Hash) {
                    throw "Package block hash mismatch: $Relative"
                }
                $target.Write($buffer, 0, $length)
            }
            if ($source.ReadByte() -ne -1) { throw 'Browser package size mismatch.' }
        } finally { $target.Dispose() }
    } finally { $source.Dispose() }
}

$prefix = 'app/resources/cua_node/'
$chrome = 'app/resources/plugins/openai-bundled/plugins/chrome/'
$buffer = [byte[]]::new(65536)
$hasher = [Security.Cryptography.SHA256]::Create()
$archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
try {
    if ((Get-FileHash -LiteralPath $ArchivePath).Hash -ine $Sha256) { throw 'Browser archive checksum mismatch.' }
    if ($PackageVersion) { $map = Get-OfficialBlockMap }
    $total = 0
    $count = 0
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName
        $blockFile = $null
        if ($PackageVersion) {
            $name = [Uri]::UnescapeDataString($name)
            if ($name.StartsWith($prefix, [StringComparison]::Ordinal)) {
                $path = $name.Substring($prefix.Length)
                if (-not (Test-RetainedPath $path $pin.retainedPaths)) { continue }
                $relative = 'browser/' + $path
            } elseif ($name -ceq ($chrome + 'extension-host/windows/x64/extension-host.exe')) {
                $relative = 'host/extension-host.exe'
            } elseif ($name -ceq ($chrome + '.codex-plugin/plugin.json')) {
                $relative = 'plugin.json'
            } else { continue }
            $blockFile = $map[$name]
        } else {
            if ($name -cne 'host/extension-host.exe' -and $name -cne 'browser/bundle.json' -and
                (-not $name.StartsWith('browser/', [StringComparison]::Ordinal) -or
                 -not (Test-RetainedPath $name.Substring(8) $pin.retainedPaths))) { throw 'Unexpected browser archive entry.' }
            $relative = $name
        }
        $total += $entry.Length
        if ($total -gt 512MB -or ++$count -gt 10003) { throw 'Oversized browser package.' }
        Copy-VerifiedEntry $entry $relative $blockFile
    }
} finally { $archive.Dispose(); $hasher.Dispose() }
