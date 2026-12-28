[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).ProviderPath
. (Join-Path $root 'tools\build\ScriptHelpers.ps1')
. (Join-Path $root 'tools\installer\WindowsSigning.ps1')
$version = Get-AppVersion (Join-Path $root 'Version.props')
$release = Join-Path $root "artifacts\signed\$version"
$setup = Join-Path $release "MyCodex_v$($version)_Setup.exe"
$app = Join-Path $release 'Windows\MyCodex.exe'
Import-MyCodexSignatureVerifier
$verifier = [MyCodex.Infrastructure.Updates.WindowsReleaseSignature]
foreach ($name in 'MyCodex.exe','Application.dll','Domain.dll','Infrastructure.dll','Shared.dll',
    'zh-CN\MyCodex.resources.dll','zh-CN\Shared.resources.dll') {
    if (-not $verifier::IsSigned((Join-Path $release "Windows\$name"))) { throw "Bad signature on $name" }
}
if ($verifier::IsInstaller($app, $version) -or $verifier::IsInstaller($setup, '0.0.0')) {
    throw 'Wrong product or version accepted as an installer.'
}
if ($verifier::IsSigned((Join-Path $env:SystemRoot 'System32\cmd.exe'))) { throw 'Wrong publisher accepted.' }

$artifacts = Join-Path $root 'artifacts'
$channel = 'signing-test-' + [guid]::NewGuid().ToString('N')
$scratch = Join-Path $artifacts $channel
$manifest = Join-Path $artifacts "update\$channel.json"
[void][IO.Directory]::CreateDirectory($scratch)
$originalTool = $env:MYCODEX_SIGN_TOOL
try {
    $env:MYCODEX_SIGN_TOOL = Join-Path $scratch 'fixture tool.ps1'
    [IO.File]::WriteAllText($env:MYCODEX_SIGN_TOOL, '[Console]::Error.WriteLine("private-diagnostic"); exit 12')
    $failed = $false
    try { Test-MyCodexSigningEnvironment } catch {
        if ($_.Exception.Message.Contains('private-diagnostic')) { throw 'Signing diagnostic leaked.' }
        $failed = $true
    }
    if (-not $failed) { throw 'Failed signing tool accepted.' }
    & (Join-Path $root 'tools\update\Build-MyCodexRelease.ps1') -SkipInstallerBuild -PackageBaseUrl 'https://example.invalid/' -Channel $channel
    $asset = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).app.asset
    if ($asset.size -ne (Get-Item -LiteralPath $setup).Length -or $asset.sha256 -ine (Get-FileHash -LiteralPath $setup).Hash) {
        throw 'Manifest must describe the final signed Setup.'
    }

    $copy = Join-Path $scratch 'modified.exe'
    $bytes = [IO.File]::ReadAllBytes($app)
    $bytes[0x40] = $bytes[0x40] -bxor 1
    [IO.File]::WriteAllBytes($copy, $bytes)
    if ($verifier::IsSigned($copy)) { throw 'Modified executable accepted.' }
    Write-Host 'PASS: signed Windows payload, installer manifest, product, version and tamper checks.'
} finally {
    $env:MYCODEX_SIGN_TOOL = $originalTool
    [IO.File]::Delete($manifest)
    Remove-DirectorySafely -Path $scratch -AllowedRoot $artifacts
}
