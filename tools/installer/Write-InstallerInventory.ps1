param(
    [Parameter(Mandatory = $true)][string]$SourceDir,
    [Parameter(Mandatory = $true, ParameterSetName = 'Write')][string]$Destination,
    [Parameter(Mandatory = $true, ParameterSetName = 'Preflight')][string]$CheckOutputDir,
    [Parameter(Mandatory = $true, ParameterSetName = 'List')][switch]$ListPaths,
    [ValidateSet('x86_64-pc-windows-msvc','aarch64-pc-windows-msvc')][string]$ExcludedCodexTarget
)
$ErrorActionPreference = 'Stop'
$preflight = $PSCmdlet.ParameterSetName -eq 'Preflight'
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SourceDir).TrimEnd('\')
if ($root -eq [IO.Path]::GetPathRoot($root).TrimEnd('\')) { throw 'A drive root is not an installer staging directory.' }
if ($Destination) {
    $Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    $CheckOutputDir = [IO.Path]::GetDirectoryName($Destination)
}
if ($CheckOutputDir -and ([IO.Path]::GetFullPath($CheckOutputDir).TrimEnd('\') + '\').StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Installer output must be outside the package source.'
}
foreach ($path in @($root, $CheckOutputDir, $Destination)) {
    if (!$path) { continue }
    $current = [IO.Path]::GetFullPath($path)
    while ($current) {
        if ((Test-Path -LiteralPath $current) -and ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Linked installer path rejected.'
        }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}
if ($preflight -and !(Test-Path -LiteralPath $root)) { return }
$inventory = [Collections.Generic.List[string]]::new()
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
function Add-InstallerFile([string]$Path, [string]$Relative) {
    if (!$paths.Add($Relative) -or [IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Duplicate or linked installer file: $Relative"
    }
    if ($ListPaths) { return $Relative }
    $inventory.Add((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash + '|' + $Relative)
}
function Get-InstallerSourceFiles([IO.DirectoryInfo]$Directory) {
    foreach ($item in $Directory.EnumerateFileSystemInfos()) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked installer payload rejected.' }
        $relative = $item.FullName.Substring($root.Length + 1)
        if ($relative -in '.mc-backup','runtime\codex\.mycodex-verified','runtime\codex\.mutation.lock','tools\installation-exit.version' -or
            $relative -match '^unins\d{3}\.(dat|exe)$' -or $relative -match '^runtime\\codex\\\.(staging|replaced|removed|execution-locks)-[a-f0-9]{32}$') {
            throw "Local installation state in package source: $relative. Rebuild from a clean staging directory."
        }
        if ($item -is [IO.DirectoryInfo]) { Get-InstallerSourceFiles $item }
        elseif (!$preflight -and $item.Extension -ine '.pdb') { $relative }
    }
}
foreach ($relative in Get-InstallerSourceFiles $root) {
    if ($relative -match '^runtime\\codex\\') {
        if ($relative -notmatch '^runtime\\codex\\\d+\.\d+\.\d+(?:-[\w.-]+)?\\((?:aarch64|x86_64)-pc-windows-msvc)\\') {
            throw "Unsupported Codex package path: $relative"
        }
        if ($Matches[1] -eq $ExcludedCodexTarget) { continue }
    }
    if ($relative -match '^(relay|computer-use|browser-use\\host|tts\\byctrl|runtime\\(relay|cua|computer-use))\\') { continue }
    if ($relative -match '^runtime\\browser\\[^\\]+\\bin\\node_modules\\@oai\\(sky|cua)\\bin\\') { throw 'Retired browser runtime in payload.' }
    Add-InstallerFile ([IO.Path]::Combine($root, $relative)) $relative
}
if ($preflight) { return }
foreach ($helper in 'Test-MyCodexResourceUsers.ps1','InstallerImageGuard.cs','Stop-MyCodexManagedProcesses.ps1','Close-LegacyMyCodexTargets.ps1','LegacyTargetExit.cs') {
    Add-InstallerFile (Join-Path $PSScriptRoot $helper) ('tools\' + $helper)
}
if ($Destination) { [IO.File]::WriteAllLines($Destination, $inventory, [Text.UTF8Encoding]::new($false)) }
