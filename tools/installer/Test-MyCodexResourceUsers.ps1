param([Parameter(Mandatory = $true)][string]$InstallRoot, [switch]$FunctionsOnly, [string]$MutexNamePath, [switch]$IncludeManagedProcesses, [string]$DiagnosticPath, [switch]$AllowLegacyNodeCleanup, [string]$UninstallerPath)

$ErrorActionPreference = 'Stop'

function Get-MyCodexUpdateMutexName {
    param([string]$Root)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $directory = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
        $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($directory.ToUpperInvariant()))).Replace('-', '')
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        $route = $sid + "`nSHAREDUPDATE`n" + $key.ToLowerInvariant()
        return 'Global\MyCodex.Target.' + [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($route))).Replace('-', '')
    } finally { $sha.Dispose() }
}

function Initialize-MyCodexInstallerNative {
    if (-not ('MyCodexInstaller.ProcessImage' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
namespace MyCodexInstaller {
    public static class ProcessImage {
        [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        public static string Read(int id) {
            var handle = OpenProcess(0x1000, false, id);
            if (handle == IntPtr.Zero) return null;
            try { var size = 32768; var name = new StringBuilder(size); return QueryFullProcessImageName(handle, 0, name, ref size) ? name.ToString() : null; }
            finally { CloseHandle(handle); }
        }
    }
}
'@
    }
    if (-not ('MyCodexInstaller.ImageLock' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'InstallerImageGuard.cs')
    }
}

function Resolve-MyCodexProcessPath {
    param([int]$ProcessId)
    Initialize-MyCodexInstallerNative
    return [MyCodexInstaller.ProcessImage]::Read($ProcessId)
}

function Test-MyCodexImageLocked {
    param([string]$Path)
    Initialize-MyCodexInstallerNative
    return [MyCodexInstaller.ImageLock]::IsLocked([IO.Path]::GetFullPath($Path))
}

function Get-MyCodexLockedImages {
    param([string]$Root)
    Initialize-MyCodexInstallerNative
    return @([MyCodexInstaller.ImageLock]::FindLocked([IO.Path]::GetFullPath($Root).TrimEnd('\')))
}

function Test-MyCodexLegacyNodePath {
    param([string]$Path, [string]$Root)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    $normalized = [IO.Path]::GetFullPath($Path)
    $legacy = (Join-Path ([IO.Path]::GetFullPath($Root)) 'runtime\node') + '\'
    return [IO.Path]::GetFileName($normalized) -ieq 'node.exe' -and $normalized.StartsWith($legacy, [StringComparison]::OrdinalIgnoreCase)
}

function Test-MyCodexGuardedImage {
    # Decides whether a locked image (relative to the installation) blocks the current stage.
    param([string]$RelativePath, [switch]$IncludeManagedProcesses, [switch]$AllowLegacyNodeCleanup)
    Initialize-MyCodexInstallerNative
    return [MyCodexInstaller.ImageLock]::Blocks($RelativePath, $IncludeManagedProcesses.IsPresent, $AllowLegacyNodeCleanup.IsPresent)
}

function Assert-NoMyCodexResourceUsers {
    param([string]$Root, [string[]]$LockedImages, [switch]$IncludeManagedProcesses, [string]$DiagnosticPath, [switch]$AllowLegacyNodeCleanup, [string]$UninstallerPath)
    $resolved = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar)
    $uninstallerName = $null
    if ($UninstallerPath) {
        $uninstaller = [IO.Path]::GetFullPath($UninstallerPath)
        $uninstallerName = [IO.Path]::GetFileName($uninstaller)
        if ([IO.Path]::GetDirectoryName($uninstaller) -ine $resolved -or $uninstallerName -notmatch '^unins[0-9]+\.exe$') { throw 'invalid_uninstaller_path' }
    }
    if ($null -eq $LockedImages) { $LockedImages = @(Get-MyCodexLockedImages -Root $resolved) }
    $busy = $false
    $details = [Collections.Generic.List[string]]::new()
    foreach ($relative in $LockedImages) {
        # Inno's original uninstaller remains mapped while its temporary child removes files.
        # Exempt only that exact root image, only during uninstall; Setup still checks it.
        if ($uninstallerName -and $relative -ieq $uninstallerName) { continue }
        if (-not (Test-MyCodexGuardedImage -RelativePath $relative -IncludeManagedProcesses:$IncludeManagedProcesses -AllowLegacyNodeCleanup:$AllowLegacyNodeCleanup)) { continue }
        $busy = $true
        if ($details.Count -lt 20) {
            # Paths are relative to this installation; no process, account or command-line data is recorded.
            $text = $relative -replace '[\r\n\t]', '?'
            if ($text.Length -gt 240) { $text = $text.Substring(0, 240) }
            $details.Add("in_use path=$text")
        }
    }
    if ($DiagnosticPath) {
        try { [IO.File]::WriteAllLines($DiagnosticPath, $details.ToArray(), [Text.UTF8Encoding]::new($false)) } catch { }
    }
    if ($busy) { throw 'mycodex_resource_still_in_use' }
}

if (-not $FunctionsOnly) {
    try {
        if ($MutexNamePath) {
            [IO.File]::WriteAllText($MutexNamePath, (Get-MyCodexUpdateMutexName $InstallRoot), [Text.Encoding]::ASCII)
        } else { Assert-NoMyCodexResourceUsers -Root $InstallRoot -IncludeManagedProcesses:$IncludeManagedProcesses -DiagnosticPath $DiagnosticPath -AllowLegacyNodeCleanup:$AllowLegacyNodeCleanup -UninstallerPath $UninstallerPath }
        exit 0
    } catch {
        if ($_.Exception.Message -ceq 'mycodex_resource_still_in_use') {
            [Console]::Error.WriteLine('mycodex_resource_still_in_use'); exit 1
        }
        [Console]::Error.WriteLine('resource_inspection_failed'); exit 2
    }
}
