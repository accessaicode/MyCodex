[CmdletBinding()]
param([string]$PackageRoot)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$authTools = Join-Path $repoRoot 'tools\authentication-center'
if ([string]::IsNullOrWhiteSpace($PackageRoot)) { $PackageRoot = Join-Path $repoRoot 'runtime\auth-core' }
. (Join-Path $authTools 'Test-AuthenticationHostPackage.ps1')
$original = Test-AuthenticationHostPackage -PackageRoot $PackageRoot -AllowDevelopment
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('mycodex-auth-package-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
function Expect-Failure([scriptblock]$Action) {
    $failed = $false
    try { & $Action | Out-Null } catch { $failed = $true }
    if (-not $failed) { throw 'Expected packaging validation to reject this fixture.' }
}
try {
    foreach ($name in @('mycodex-auth-host.exe','mycodex-auth-host.manifest.json','LICENSE')) {
        Copy-Item -LiteralPath (Join-Path $PackageRoot $name) -Destination (Join-Path $testRoot $name)
    }
    Test-AuthenticationHostPackage -PackageRoot $testRoot -AllowDevelopment | Out-Null
    if ($original.sourceDirty) { Expect-Failure { Test-AuthenticationHostPackage -PackageRoot $testRoot } }
    $manifestPath = Join-Path $testRoot 'mycodex-auth-host.manifest.json'
    $originalText = [IO.File]::ReadAllText($manifestPath)
    foreach ($change in @(@{ guardedVaultWrites = $false }, @{ supportsSyncAll = $false }, @{ protocolVersion = 999 }, @{ sourceRevision = 'unknown' }, @{ sha256 = ('0' * 64) }, @{ target = 'unknown' })) {
        $manifest = $originalText | ConvertFrom-Json
        foreach ($key in $change.Keys) { $manifest.$key = $change[$key] }
        [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json))
        Expect-Failure { Test-AuthenticationHostPackage -PackageRoot $testRoot -AllowDevelopment }
    }
    [IO.File]::WriteAllText($manifestPath, $originalText)
    $unix = Join-Path $testRoot 'unix'
    [IO.Directory]::CreateDirectory($unix) | Out-Null
    foreach ($target in @('x86_64-unknown-linux-gnu','aarch64-unknown-linux-gnu','aarch64-apple-darwin')) {
        $manifest = $originalText | ConvertFrom-Json
        $manifest.sourceDirty = $false
        $manifest.target = $target
        $manifest.executable = 'mycodex-auth-host'
        $name = "mycodex-auth-host-$($manifest.hostVersion)-$target.tar.gz"
        $archive = Join-Path $unix $name
        [IO.File]::WriteAllText($archive, "fixture-$target")
        $pin = @{ manifest=$manifest; archive=$name; sha256=(Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant() }
        $pinPath = Join-Path $unix "$target.json"
        [IO.File]::WriteAllText($pinPath, ($pin | ConvertTo-Json -Depth 5))
    }
    Assert-AuthenticationUnixPackages -Root $unix -Windows $original
    $staged = Join-Path $testRoot 'stage'
    $bundled = Join-Path $staged 'runtime\auth-core-unix'
    [IO.Directory]::CreateDirectory($bundled) | Out-Null
    $resources = @(Get-ChildItem -LiteralPath $unix -Filter '*.json' | ForEach-Object {
        '/resource:"' + $_.FullName + '",MyCodex.UnixAuth.' + $_.BaseName
    })
    Copy-Item -Path (Join-Path $unix '*.tar.gz') -Destination $bundled
    $compiler = New-Object System.CodeDom.Compiler.CompilerParameters
    $compiler.OutputAssembly = Join-Path $staged 'Infrastructure.dll'
    $compiler.CompilerOptions = $resources -join ' '
    $provider = New-Object Microsoft.CSharp.CSharpCodeProvider
    try {
        $result = $provider.CompileAssemblyFromSource($compiler, 'public class PinFixture {}')
        if ($result.Errors.HasErrors) { throw $result.Errors[0].ErrorText }
    } finally { $provider.Dispose() }
    Assert-AuthenticationUnixPackages -StagedRoot $staged -Windows $original
    [IO.File]::AppendAllText((Join-Path $bundled $name), 'bad')
    Expect-Failure { Assert-AuthenticationUnixPackages -StagedRoot $staged -Windows $original }
    $manifest.sourceRevision = 'b' * 40
    [IO.File]::WriteAllText($pinPath, ($pin | ConvertTo-Json -Depth 5))
    Expect-Failure { Assert-AuthenticationUnixPackages -Root $unix -Windows $original }
    $manifest.sourceRevision = $original.sourceRevision
    [IO.File]::WriteAllText($pinPath, ($pin | ConvertTo-Json -Depth 5))
    [IO.File]::AppendAllText($archive, 'corrupt')
    Expect-Failure { Assert-AuthenticationUnixPackages -Root $unix -Windows $original }
    [IO.File]::WriteAllText((Join-Path $testRoot 'LICENSE'), '')
    Expect-Failure { Test-AuthenticationHostPackage -PackageRoot $testRoot -AllowDevelopment }
    $installer = Join-Path $testRoot 'fixture.exe'
    [IO.File]::WriteAllText($installer, 'fixture-not-executed')
    Expect-Failure { Test-AuthenticationInstallerReceipt -InstallerPath $installer }
    $metadataFixture = Join-Path $testRoot 'origin-fixture.dll'
    Add-Type -TypeDefinition '[assembly: System.Reflection.AssemblyMetadata("MyCodexCloudApiOrigin", "https://api.example.invalid")] public class EndpointFixture {}' -OutputAssembly $metadataFixture
    if ((Get-InstallerCloudOrigin $metadataFixture) -cne 'https://api.example.invalid') { throw 'Staged assembly origin was not read correctly.' }
    if ((Get-InstallerCloudOrigin $metadataFixture -AllowDevelopment) -cne 'https://api.example.invalid') { throw 'Internal installer receipt lost the configured origin.' }
    $clean = $originalText | ConvertFrom-Json
    $clean.sourceDirty = $false
    $receipt = @{ schemaVersion = 2; development = $false; installerSha256 = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash; authenticationHost = $clean }
    foreach ($invalid in @('', 'http://api.example.invalid', 'https://127.0.0.1', 'https://api.example.invalid/v2')) {
        $receipt.cloudApiOrigin = $invalid
        [IO.File]::WriteAllText(($installer + '.auth.json'), ($receipt | ConvertTo-Json -Depth 5))
        Expect-Failure { Test-AuthenticationInstallerReceipt -InstallerPath $installer }
    }
    $receipt.cloudApiOrigin = 'https://api.example.invalid'
    [IO.File]::WriteAllText(($installer + '.auth.json'), ($receipt | ConvertTo-Json -Depth 5))
    Test-AuthenticationInstallerReceipt -InstallerPath $installer
    $manifestScript = Join-Path $repoRoot 'tools\update\New-MyCodexUpdateManifest.ps1'
    $updatePath = Join-Path $testRoot 'update.json'
    . (Join-Path $repoRoot 'tools\installer\WindowsSigning.ps1')
    Import-MyCodexSignatureVerifier
    Expect-Failure { & $manifestScript -Version '0.0.1' -InstallerPath $installer -PackageBaseUrl 'https://example.invalid/releases/' -OutputPath $updatePath }
    if (Test-Path -LiteralPath $updatePath) { throw 'A valid receipt must not authorize an unsigned installer.' }
    [IO.File]::WriteAllText($updatePath, 'previous manifest')
    [IO.File]::WriteAllText($installer, 'changed-fixture')
    Expect-Failure { Test-AuthenticationInstallerReceipt -InstallerPath $installer }
    $before = [IO.File]::ReadAllText($updatePath)
    Expect-Failure { & $manifestScript -Version '0.0.1' -InstallerPath $installer -PackageBaseUrl 'https://example.invalid/releases/' -OutputPath $updatePath }
    if ([IO.File]::ReadAllText($updatePath) -cne $before) { throw 'Rejected installer changed the update manifest.' }
    Write-Host 'Authentication package and installer receipt checks passed.'
} finally {
    $resolved = [IO.Path]::GetFullPath($testRoot)
    $allowed = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $resolved) -notlike 'mycodex-auth-package-*') { throw 'Refusing fixture cleanup outside temporary root.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
