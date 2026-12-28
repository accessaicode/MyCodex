Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$artifacts = Join-Path $repoRoot 'artifacts'
$work = Join-Path $artifacts ('staging-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $work 'artifacts\source'
$build = Join-Path $work 'tools\installer\build-installer.ps1'
$inventory = Join-Path $repoRoot 'tools\installer\Write-InstallerInventory.ps1'
$originalPath = $env:Path
$originalArchitecture = $env:PROCESSOR_ARCHITECTURE

function Write-Fixture([string]$Path, [string]$Text = 'fixture') {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Text)
}
function Assert-Failure([scriptblock]$Action, [string]$Expected) {
    try { & $Action 6>$null | Out-Null }
    catch { if ($_.Exception.Message -like $Expected) { return }; throw }
    throw "Expected failure: $Expected"
}

try {
    # A sibling script must never be selected implicitly by a public build.
    $helper = Join-Path $work 'repo\tools\installer\WindowsSigning.ps1'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($helper))
    Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\installer\WindowsSigning.ps1') -Destination $helper
    Write-Fixture (Join-Path $work 'winsign\winsign.ps1') '# fixture'
    . $helper
    $oldTool = $env:MYCODEX_SIGN_TOOL
    try {
        $env:MYCODEX_SIGN_TOOL = $null
        Assert-Failure { Get-MyCodexSigningTool } '*MYCODEX_SIGN_TOOL*'
        $env:MYCODEX_SIGN_TOOL = $helper
        if ((Get-MyCodexSigningTool) -ne $helper) { throw 'Explicit signing tool was ignored.' }
    } finally {
        $env:MYCODEX_SIGN_TOOL = $oldTool
    }

    # Exercise the production entry point, stopping at the first external dependency.
    foreach ($relative in 'Version.props','tools\build\ScriptHelpers.ps1','tools\installer\build-installer.ps1','tools\installer\Write-InstallerInventory.ps1') {
        $copy = Join-Path $work $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy)) | Out-Null
        Copy-Item -LiteralPath (Join-Path $repoRoot $relative) -Destination $copy
    }
    Write-Fixture (Join-Path $work 'tools\authentication-center\Test-AuthenticationHostPackage.ps1') @'
function Test-AuthenticationHostPackage { param($PackageRoot, [switch]$AllowDevelopment) }
function Get-InstallerCloudOrigin { throw 'Maintenance accepted' }
'@
    Write-Fixture (Join-Path $work 'tools\installer\WindowsSigning.ps1') 'function Test-MyCodexSigningEnvironment {}'
    Write-Fixture (Join-Path $work 'tools\runtime\prepare-bundled-codex-runtime.ps1') @'
param($Version, $TargetTriple, $DestinationRoot, [switch]$RequireOfficialMetadata)
throw "Runtime request $TargetTriple $RequireOfficialMetadata"
'@
    Write-Fixture (Join-Path $work 'ISCC.exe')
    $env:Path = "$work;$originalPath"
    $env:PROCESSOR_ARCHITECTURE = 'ARM64'
    Assert-Failure { & $build -Sign } 'Runtime request x86_64-pc-windows-msvc True'
    Assert-Failure { & $build } 'Runtime request aarch64-pc-windows-msvc False'

    $main = Join-Path $source 'MyCodex.exe'
    Write-Fixture $main
    foreach ($relative in '.mc-backup','tools\installation-exit.version','runtime\codex\.mycodex-verified','runtime\codex\.mutation.lock','unins000.dat','unins001.exe') {
        $marker = Join-Path $source $relative
        Write-Fixture $marker
        Assert-Failure { & $build -SourceDir $source -SkipBuild } 'Local installation state*'
        Assert-Failure { & $build -SourceDir $source } 'Local installation state*'
        if ([IO.File]::ReadAllText($marker) -ne 'fixture' -or [IO.File]::ReadAllText($main) -ne 'fixture') { throw 'Existing installation changed.' }
        [IO.File]::Delete($marker)
    }
    $recovery = Join-Path $source ('runtime\codex\.replaced-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($recovery) | Out-Null
    Assert-Failure { & $build -SourceDir $source -SkipBuild } 'Local installation state*'
    [IO.Directory]::Delete($recovery)
    Assert-Failure { & $build -SourceDir $source -OutputDir $source } 'Installer output must be outside*'
    Assert-Failure { & $build -SourceDir $source -OutputDir (Join-Path $source 'out') -SkipBuild } 'Installer output must be outside*'
    Assert-Failure { & $inventory -SourceDir $source -Destination (Join-Path $source 'payload.sha256') } 'Installer output must be outside*'
    $link = Join-Path $source 'runtime\linked'
    New-Item -ItemType Junction -Path $link -Target (Join-Path $work 'tools') | Out-Null
    try {
        Assert-Failure { & $build -SourceDir $source -SkipBuild } 'Linked installer payload*'
        Assert-Failure { & $build -SourceDir $source } 'Linked installer payload*'
        Assert-Failure { & $build -SourceDir (Join-Path $link 'installer') -SkipBuild } 'Linked installer path*'
    } finally { [IO.Directory]::Delete($link) }

    foreach ($version in 0,1,2) {
        $field = if ($version) { "public const int ProtocolVersion = $version;" }
        $code = "namespace MyCodex.Infrastructure {
            namespace Updates { public static class InstallerMaintenance { $field } }
            namespace AuthenticationCenter { public class AuthenticationInstallationMaintenance {} }
        }"
        $fixture = Join-Path $work "maintenance$version.dll"
        Add-Type -TypeDefinition $code -OutputAssembly $fixture
        Copy-Item -LiteralPath $fixture -Destination (Join-Path $source 'Infrastructure.dll') -Force
        $expected = if ($version -eq 2) { 'Maintenance accepted' } else { '*lacks compatible installer maintenance*' }
        Assert-Failure { & $build -SourceDir $source -SkipBuild } $expected
    }

    # Use the same isolated path calculation as BrowserUseInstaller.Tests.ps1.
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($build, [ref]$tokens, [ref]$errors)
    $definition = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-MaximumInstallRootLength' }, $true)
    Invoke-Expression $definition.Extent.Text
    $arm = 'aarch64-pc-windows-msvc'
    $x64 = 'x86_64-pc-windows-msvc'
    $runtime = "runtime\codex\0.178.0\$x64\vendor\$x64\bin"
    Write-Fixture (Join-Path $source "$runtime\codex.exe")
    Write-Fixture (Join-Path $source ("runtime\codex\0.178.0\$arm\" + ('x' * 70) + '\unused.dat'))
    Write-Fixture (Join-Path $source ('runtime\relay\' + ('x' * 110) + '\unused.dat'))
    $limit = Get-MaximumInstallRootLength -PackageSourceDir $source -ExcludedTarget $arm
    if ($limit -ne (259 - $runtime.Length - 2 - 17)) { throw 'Excluded files reduced the installation path budget.' }
    if ((Get-MaximumInstallRootLength -PackageSourceDir $source -ExcludedTarget $x64) -ge $limit) { throw 'ARM64 files were ignored when selected.' }
    $manifest = Join-Path $work 'payload.sha256'
    & $inventory -SourceDir $source -Destination $manifest -ExcludedCodexTarget $arm
    $contents = [IO.File]::ReadAllText($manifest)
    if ($contents.Contains('unused.dat') -or !$contents.Contains("$runtime\codex.exe")) { throw 'Wrong files in inventory.' }
    Write-Output 'PASS: installer preflight, maintenance protocol, architecture and installation path budget.'
} finally {
    $env:Path = $originalPath
    $env:PROCESSOR_ARCHITECTURE = $originalArchitecture
    if ([IO.Path]::GetFullPath($work).StartsWith($artifacts + '\staging-', [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $work)) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
