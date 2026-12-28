function Test-RetainedPath([string]$relative, [string[]]$retainedPaths) {
    if ($relative -match '^bin/node_modules/@oai/(sky|cua/bin)/') { return $false }
    foreach ($retained in $retainedPaths) {
        if ($relative -ceq $retained -or ($retained.EndsWith('/') -and $relative.StartsWith($retained, [StringComparison]::Ordinal))) { return $true }
    }
    return $false
}

function Assert-UnlinkedAncestors([string]$path) {
    $current = [IO.Path]::GetFullPath($path)
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            $entry = Get-Item -LiteralPath $current -Force
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked Browser Use ancestor is unsupported.' }
        }
        $parent = [IO.Directory]::GetParent($current)
        $current = if ($parent) { $parent.FullName } else { $null }
    }
}

function Assert-UnlinkedTree([string]$root) {
    $entry = Get-Item -LiteralPath $root -Force
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked Browser Use path is unsupported.' }
    if ($entry.PSIsContainer) {
        foreach ($child in Get-ChildItem -LiteralPath $root -Force) { Assert-UnlinkedTree $child.FullName }
    }
}
