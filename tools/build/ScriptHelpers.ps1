# Shared by the build, installer, and release scripts. Dot-source it; it defines functions only.

function Get-AppVersion {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Version.props was not found: $Path"
    }

    $content = Get-Content -LiteralPath $Path -Raw
    $match = [regex]::Match($content, "<Version>([^<]+)</Version>")
    if (-not $match.Success) {
        throw "Unable to read <Version> from $Path"
    }

    return $match.Groups[1].Value.Trim()
}

# Only paths strictly inside Root count. Root itself, with or without a trailing separator, does not,
# so a cleanup can never delete the directory it is confined to.
function Test-IsPathUnderRoot {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $resolvedPath = [System.IO.Path]::GetFullPath($Path).TrimEnd(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.IO.Path]::AltDirectorySeparatorChar)
    $resolvedRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.IO.Path]::AltDirectorySeparatorChar)
    $rootWithSeparator = $resolvedRoot + [System.IO.Path]::DirectorySeparatorChar

    return $resolvedPath -ne $resolvedRoot -and
        $resolvedPath.StartsWith($rootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)
}

function Remove-DirectorySafely {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$AllowedRoot
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    $resolvedPath = (Resolve-Path -LiteralPath $Path).Path
    $resolvedRoot = (Resolve-Path -LiteralPath $AllowedRoot).Path
    if (-not (Test-IsPathUnderRoot -Path $resolvedPath -Root $resolvedRoot)) {
        throw "Refusing to delete outside allowed root: $resolvedPath"
    }

    Remove-Item -LiteralPath $resolvedPath -Recurse -Force
}

function Remove-RetiredBrowserPayload {
    param([string]$PackageSourceDir, [string]$BundleId, [ValidateSet('browser', 'browser-host')][string]$Payload = 'browser')

    if ($BundleId -notmatch '^[a-zA-Z0-9._-]+$' -or $BundleId -in @('.', '..')) { throw 'Invalid Browser Use bundle identity.' }
    $browserRoot = Join-Path (Join-Path $PackageSourceDir 'runtime') $Payload
    if (-not (Test-Path -LiteralPath $browserRoot)) { return }
    foreach ($path in @($PackageSourceDir, (Join-Path $PackageSourceDir 'runtime'), $browserRoot)) {
        if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked browser output cannot be cleaned.' }
    }
    if (Get-ChildItem -LiteralPath $browserRoot -Recurse -Force -Attributes ReparsePoint) { throw 'Linked browser output cannot be cleaned.' }
    foreach ($bundle in Get-ChildItem -LiteralPath $browserRoot -Directory) {
        if ($bundle.Name -eq $BundleId -and $Payload -eq 'browser-host') { continue }
        $retired = if ($bundle.Name -eq $BundleId) {
            @('sky', 'cua') | ForEach-Object { Join-Path $bundle.FullName "bin\node_modules\@oai\$_\bin" }
        } else { $bundle.FullName }
        foreach ($path in $retired) { Remove-DirectorySafely -Path $path -AllowedRoot $browserRoot }
    }
}
