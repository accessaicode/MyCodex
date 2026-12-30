param(
    [string]$BuildDirectory,
    [string]$IsccPath = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (-not $BuildDirectory) { $BuildDirectory = Join-Path $repo 'tests\MyCodex.Application.Tests\bin\Debug' }
$work = Join-Path $repo ('artifacts\authentication-installer-' + [Guid]::NewGuid().ToString('N'))
$source = Join-Path $work 'source'
$package = Join-Path $source 'runtime\auth-core'
New-Item -ItemType Directory -Path $package -Force | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
function Write-Json($path, $value) { [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 8), $utf8) }
function Assert($condition, $message) { if (-not $condition) { throw $message } }

# Both executables are fixtures. The maintenance entry delegates to production C#;
# the backend emits fixed identities, never uses accounts/network, and never stays running.
$references = @('Infrastructure', 'Application', 'Domain', 'Shared') | ForEach-Object {
    $assembly = Join-Path $BuildDirectory ($_ + '.dll')
    Assert (Test-Path -LiteralPath $assembly) 'Build the application tests before running installer tests.'
    Copy-Item -LiteralPath $assembly -Destination $source
    Copy-Item -LiteralPath $assembly -Destination $package
    '/reference:' + $assembly
}
$application = Join-Path $source 'MyCodex.exe'
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe /platform:x64 /reference:System.Web.Extensions.dll @references ('/out:' + $application) (Join-Path $PSScriptRoot 'AuthenticationMaintenanceProbe.cs')
Assert ($LASTEXITCODE -eq 0) 'Fixture compilation failed'
$exe = Join-Path $package 'mycodex-auth-host.exe'
Copy-Item -LiteralPath $application -Destination $exe
[IO.File]::WriteAllText((Join-Path $package 'LICENSE'), 'fixture', $utf8)
$manifest = @{schemaVersion=1; hostVersion='0.6.2'; protocolVersion=3; upstreamRevision='768eec9ca94db629f086e8c01ca91e2f63bb273d'; sourceRevision=('a'*40); sourceDirty=$false; target='x86_64-pc-windows-msvc'; executable='mycodex-auth-host.exe'; sha256=(Get-FileHash $exe).Hash.ToLowerInvariant()}
Write-Json (Join-Path $package 'mycodex-auth-host.manifest.json') $manifest

function Invoke-Maintenance($root, $action) {
    $arguments = @('--authentication-maintenance', $action, ('"' + $root + '"'), ('"' + (Join-Path $root 'state.json') + '"'))
    $process = Start-Process -FilePath (Join-Path $root 'MyCodex.exe') -ArgumentList $arguments -PassThru -WindowStyle Hidden
    try {
        Assert ($process.WaitForExit(70000)) 'Compiled maintenance timed out'
        return $process.ExitCode
    } finally { $process.Dispose() }
}
function New-Install($name) {
    $root = Join-Path $work $name
    Copy-Item -LiteralPath $source -Destination $root -Recurse
    Write-Json (Join-Path $root 'state.json') @{installRoot=$root; targets=@(); hadPackage=$true; completed=$false}
    Copy-Item -LiteralPath (Join-Path $package 'mycodex-auth-host.manifest.json') -Destination (Join-Path $root 'state.json.installed')
    return $root
}

$valid = New-Install 'valid'
Assert ((Invoke-Maintenance $valid 'Finalize') -eq 0) 'Valid package did not finalize'
Assert ((Get-Content (Join-Path $valid 'state.json') -Raw | ConvertFrom-Json).completed) 'Valid finalization did not complete'

# The actual WinForms entry must work from Setup's minimal extracted dependency set.
$actual = New-Install 'actual-application'
Copy-Item -LiteralPath (Join-Path $BuildDirectory 'MyCodex.exe') -Destination (Join-Path $actual 'MyCodex.exe') -Force
Assert ((Invoke-Maintenance $actual 'Finalize') -eq 0) 'Actual application maintenance entry requires an unpackaged dependency'

$corrupt = New-Install 'corrupt'
[IO.File]::WriteAllText((Join-Path $corrupt 'runtime\auth-core\mycodex-auth-host.exe'), 'incomplete', $utf8)
Assert ((Invoke-Maintenance $corrupt 'Finalize') -eq 1) 'Corrupt package was accepted'
Assert ((Invoke-Maintenance $corrupt 'Resume') -eq 1) 'Recovery accepted corrupt installed files'

$deferred = New-Install 'deferred'
$target = @{home=(Join-Path $deferred 'home'); store=(Join-Path $deferred 'store'); processId=0}
New-Item -ItemType Directory -Path $target.home -Force | Out-Null
Write-Json (Join-Path $deferred 'state.json') @{installRoot=$deferred; targets=@($target); hadPackage=$true; completed=$false}
$failure = Join-Path $deferred 'runtime\auth-core\startup-fail'
[IO.File]::WriteAllText($failure, 'fixture', $utf8)
Assert ((Invoke-Maintenance $deferred 'Finalize') -eq 2) 'Unavailable backend did not retain deferred recovery'
Assert (-not (Get-Content (Join-Path $deferred 'state.json') -Raw | ConvertFrom-Json).completed) 'Deferred recovery was discarded'
Remove-Item -LiteralPath $failure
Assert ((Invoke-Maintenance $deferred 'Resume') -eq 0) 'Next recovery did not start the backend'
Assert ((Get-Content (Join-Path $deferred 'state.json') -Raw | ConvertFrom-Json).completed) 'Recovery did not complete'

$older = New-Install 'older-protocol-cancellation'
$olderManifest = $manifest.Clone()
$olderManifest.hostVersion = '0.2.1'; $olderManifest.protocolVersion = 2
$olderManifest.upstreamRevision = 'e0f70019b2758f5b6b9a04dd60e4689481a0c0ac'
Write-Json (Join-Path $older 'runtime\auth-core\mycodex-auth-host.manifest.json') $olderManifest
Remove-Item -LiteralPath (Join-Path $older 'state.json.installed')
$olderTarget = @{home=(Join-Path $older 'home'); store=(Join-Path $older 'store'); processId=0}
New-Item -ItemType Directory -Path $olderTarget.home -Force | Out-Null
Write-Json (Join-Path $older 'state.json') @{installRoot=$older; targets=@($olderTarget); hadPackage=$true; completed=$false}
Assert ((Invoke-Maintenance $older 'Resume') -eq 0) 'Cancellation failed to restore a verified older protocol backend'

# Execute the complete production installer with a unique identity and fixture payload.
function Test-Installer($name, $interrupted) {
    $output = Join-Path $work $name
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $inventory = Join-Path $output 'payload.sha256'
    & (Join-Path $repo 'tools\installer\Write-InstallerInventory.ps1') -SourceDir $source -Destination $inventory -ExcludedCodexTarget aarch64-pc-windows-msvc
    Assert (![IO.File]::ReadAllText($inventory).Contains('aarch64-pc-windows-msvc')) 'Wrong architecture in installer inventory'
    if ($name -eq 'bad-hash') {
        $bad = [IO.File]::ReadAllText($inventory).Replace((Get-FileHash -LiteralPath (Join-Path $source 'MyCodex.exe')).Hash, ('0' * 64))
        [IO.File]::WriteAllText($inventory, $bad, $utf8)
    }
    # Drive only the manual repair case. The online case must advance on its own.
    $fixture = Join-Path $output 'setup-test.iss'
    [IO.File]::WriteAllText($fixture, @"
[Setup]
SourceDir=$repo\tools\installer
#include "$repo\tools\installer\MyCodex.iss"
[Code]
<event('CurPageChanged')>
procedure DriveManualWizard(Page: Integer);
begin
  if ExpandConstant('{param:TESTMANUAL|0}') <> '1' then Exit;
  if Page = wpSelectTasks then Log('Manual task page shown.')
  else if Page = wpReady then Log('Manual ready page shown.')
  else Exit;
  PostMessage(WizardForm.NextButton.Handle, BM_CLICK, 0, 0);
end;
"@, $utf8)
    & $IsccPath /Q ('/DSourceDir=' + $source) ('/DOutputDir=' + $output) ('/DInstallerInventory=' + $inventory) /DExcludedCodexTarget=aarch64-pc-windows-msvc /DMaximumInstallRootLength=180 ('/DAuthenticationInstallTest=AuthTest' + [Guid]::NewGuid().ToString('N')) $fixture
    Assert ($LASTEXITCODE -eq 0) 'Installer compilation failed'
    $root = Join-Path $output 'installed'
    $installer = Join-Path $output 'MyCodex_v3.0.0_Setup.exe'
    $process = Start-Process -FilePath $installer -ArgumentList @('/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/DIR="'+$root+'"'), ('/LOG="'+$output+'\setup.log"')) -PassThru -WindowStyle Hidden
    try {
        Assert ($process.WaitForExit(120000)) 'Installer timed out'
        if ($name -eq 'bad-hash') {
            $failure = [IO.File]::ReadAllText((Join-Path $output 'setup.log'))
            Assert ($process.ExitCode -ne 0 -and $failure.Contains('action=rollback result=0')) 'Verification error did not roll back'
            Assert (!(Test-Path -LiteralPath (Join-Path $root 'unins000.dat'))) 'Uninstall record committed before verification'
            Assert (!(Test-Path -LiteralPath (Join-Path $root 'MyCodex.exe'))) 'Invalid application left installed'
            return
        }
        Assert ($process.ExitCode -eq 0) ("Installer $name returned " + $process.ExitCode)
    } finally { $process.Dispose() }
    $log = Get-Content -LiteralPath (Join-Path $output 'setup.log') -Raw
    Assert (!(Test-Path -LiteralPath (Join-Path $root 'runtime\codex\0.178.0\aarch64-pc-windows-msvc'))) 'Wrong Codex architecture installed'
    Assert ($log.Contains('action=Prepare result=0 started=1')) 'Compiled preparation did not run'
    $expected = if ($interrupted) { 'action=Finalize result=-1 started=1' } else { 'action=Finalize result=0 started=1' }
    Assert ($log.Contains($expected)) ('Wrong finalization outcome: ' + $name)
    Assert (-not $log.Contains('action=Resume')) 'Installed files triggered pre-install rollback'
    if ($interrupted) {
        $diagnosticPath = [regex]::Match($log, 'action=Finalize result=-1 started=1 diagnostics=([^\r\n]+)').Groups[1].Value
        $statePath = $diagnosticPath.Substring(0, $diagnosticPath.Length - 4)
        Assert (Test-Path -LiteralPath ($statePath + '.installed')) 'Failed helper lost the expected package identity'
        Assert (-not (Get-Content -LiteralPath $diagnosticPath -Raw).Contains('Finalize started')) 'Fixture did not reproduce interruption before the first Finalize log'
        $resume = Start-Process -FilePath (Join-Path $root 'MyCodex.exe') -ArgumentList '--resume-authentication-hosts' -PassThru -WindowStyle Hidden
        try { Assert ($resume.WaitForExit(70000) -and $resume.ExitCode -eq 0) 'Installed application could not recover pending work' }
        finally { $resume.Dispose() }
        Assert ((Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json).completed) 'Pending installation was not recovered'
    }
}
foreach ($path in @('runtime\git\cmd\git.exe','runtime\browser\b8\bundle.json','runtime\browser-host\h7\extension-host.exe',
    'runtime\codex\0.178.0\aarch64-pc-windows-msvc\vendor\aarch64-pc-windows-msvc\bin\codex.exe',
    'runtime\codex\0.178.0\x86_64-pc-windows-msvc\vendor\x86_64-pc-windows-msvc\bin\codex.exe','zz-block\child.dat')) {
    $file = Join-Path $source $path
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)) | Out-Null
    [IO.File]::WriteAllText($file, 'fixture', $utf8)
}
foreach ($relative in '.mc-backup','runtime\codex\.mycodex-verified') {
    $marker = Join-Path $source $relative
    [IO.File]::WriteAllText($marker, 'local only')
    try {
        & (Join-Path $repo 'tools\installer\Write-InstallerInventory.ps1') -SourceDir $source -Destination (Join-Path $work 'unexpected.sha256')
        throw 'Accepted a package containing local installation state'
    } catch {
        if ($_.Exception.Message -notlike 'Local installation state in package source:*') { throw }
    } finally { [IO.File]::Delete($marker) }
}
Test-Installer 'bad-hash' $false
Test-Installer 'success' $false

function Invoke-Reinstall([string]$scenario, [bool]$expectSuccess) {
    $dir = Join-Path $work 'success'
    $logPath = Join-Path $dir ($scenario + '.log')
    $arguments = @('/SP-', '/LANG=english', '/NORESTART', ('/DIR="'+$installed+'"'), ('/LOG="'+$logPath+'"'))
    if ($scenario -eq 'reuse') { $arguments += '/MYCODEXUPDATE=1' }
    elseif ($scenario -eq 'repair') { $arguments += '/TESTMANUAL=1' }
    else { $arguments += @('/VERYSILENT', '/SUPPRESSMSGBOXES') }
    $process = Start-Process -FilePath (Join-Path $dir 'MyCodex_v3.0.0_Setup.exe') -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(60000)) {
            # The test loader owns a temporary Setup child, which can be waiting at a wizard page.
            & "$env:SystemRoot\System32\taskkill.exe" /PID $process.Id /T /F | Out-Null
            throw "$scenario timed out"
        }
        Assert (($process.ExitCode -eq 0) -eq $expectSuccess) "$scenario returned $($process.ExitCode)"
    } finally { $process.Dispose() }
    return [IO.File]::ReadAllText($logPath)
}
$installed = Join-Path $work 'success\installed'
$backend = Join-Path $installed 'runtime\auth-core\mycodex-auth-host.exe'
$held = Start-Process -FilePath $backend -ArgumentList 'hold' -WindowStyle Hidden -PassThru
try {
    $blocked = Invoke-Reinstall 'unknown-backend' $false
    Assert (!$held.HasExited -and $blocked.Contains('action=Prepare result=3 started=1')) 'Unverified backend was not protected'
    Assert ($blocked.Contains('Windows could not verify the authentication process') -and !$blocked.Contains('action=stage')) 'Wrong inspection message or staging started'
} finally {
    $release = Join-Path $installed 'runtime\auth-core\release'
    [IO.File]::WriteAllText($release, 'release')
    try { Assert ($held.WaitForExit(10000)) 'Backend fixture did not exit' }
    finally { $held.Dispose(); [IO.File]::Delete($release) }
}
$git = Join-Path $installed 'runtime\git\cmd\git.exe'
$browser = Join-Path $installed 'runtime\browser\b8\bundle.json'
$custom = Join-Path $installed 'runtime\custom\keep.txt'
$retired = @('computer-use','browser-use\host','runtime\computer-use','runtime\cua','runtime\browser\b3')
foreach ($relative in $retired + @('runtime\custom')) {
    $path = Join-Path $installed $relative
    [IO.Directory]::CreateDirectory($path) | Out-Null
    [IO.File]::WriteAllText((Join-Path $path 'keep.txt'), 'original')
}
[IO.File]::WriteAllText((Join-Path $installed 'runtime\browser\b3\bundle.json'), '{}')
$readerDir = Join-Path $installed 'tts\byctrl'
[IO.Directory]::CreateDirectory($readerDir) | Out-Null
[IO.File]::WriteAllText((Join-Path $readerDir 'byctrl-x64.dll'), 'legacy')
$repeat = Invoke-Reinstall 'reuse' $true
Assert (!(Test-Path -LiteralPath $readerDir)) 'Upgrade left the retired reader directory'
Assert ($repeat.Contains('Starting confirmed online update.')) 'Confirmed interactive update did not advance automatically'
foreach ($group in 'browser','browser-host','git','codex') {
    Assert ($repeat.Contains("Verified component reused: $group")) "Component not reused: $group"
    Assert (!$repeat.Contains(('Dest filename: ' + $installed + '\runtime\' + $group + '\'))) "Reused component rewritten: $group"
}
foreach ($relative in $retired) { Assert (!(Test-Path -LiteralPath (Join-Path $installed $relative))) "Retired component remains: $relative" }
Assert ([IO.File]::ReadAllText($custom) -eq 'original') 'Removed a user-owned directory'
[IO.File]::WriteAllText($git, 'damaged')
[IO.File]::SetAttributes($git, [IO.FileAttributes]::ReadOnly)
$repair = Invoke-Reinstall 'repair' $true
Assert ($repair.Contains('Manual task page shown.') -and $repair.Contains('Manual ready page shown.') -and
    !$repair.Contains('Starting confirmed online update.')) 'Manual setup bypassed the wizard'
Assert ($repair.Contains('action=commit result=0')) 'Read-only component blocked final cleanup'
Assert ($repair.Contains('Verified component reused: browser') -and !$repair.Contains('Verified component reused: git')) 'Repair selected the wrong components'
Assert ([IO.File]::ReadAllText($git) -eq 'fixture') 'Damaged component was not repaired'

# Force a real file-copy failure after staging the previous runtime.
$conflict = Join-Path $installed 'zz-block'
Remove-Item -LiteralPath (Join-Path $conflict 'child.dat')
[IO.Directory]::Delete($conflict)
[IO.File]::WriteAllText($conflict, 'block directory creation')
[IO.File]::WriteAllText($browser, 'original browser')
[IO.Directory]::CreateDirectory($readerDir) | Out-Null
$failure = Invoke-Reinstall 'copy-failed' $false
Assert (Test-Path -LiteralPath $readerDir) 'Failed upgrade removed the old reader directory'
Assert ($failure.Contains('action=rollback result=0')) 'Interrupted copy did not roll back'
Assert ([IO.File]::ReadAllText($browser) -eq 'original browser') 'Original runtime lost on failed update'
Assert ([IO.File]::ReadAllText($custom) -eq 'original') 'Unrelated data lost on failed update'
Assert (Test-Path -LiteralPath (Join-Path $installed 'runtime\auth-core\mycodex-auth-host.exe')) 'Authentication backend missing after rollback'
Assert (!(Test-Path -LiteralPath (Join-Path $installed '.mc-backup'))) 'Rollback left a stale backup'
Remove-Item -LiteralPath $conflict
$retry = Invoke-Reinstall 'retry' $true
Assert (!(Test-Path -LiteralPath $readerDir)) 'Retry left the empty reader directory'
Assert ([IO.File]::ReadAllText($browser) -eq 'fixture') 'Retry did not repair runtime'
Write-Output 'PASS: component reuse, selective repair, obsolete runtime cleanup and rollback on copy failure.'

# A manual upgrade can leave a stale receipt or none at all.
$codex = Join-Path $installed 'runtime\codex'
$codexRelative = 'x86_64-pc-windows-msvc\vendor\x86_64-pc-windows-msvc\bin\codex.exe'
$bundled = Join-Path $codex "0.178.0\$codexRelative"
$newer = Join-Path $codex "0.179.0\$codexRelative"
$receipt = Join-Path $codex '.mycodex-verified'
$originalReceipt = (Get-FileHash -LiteralPath $receipt).Hash
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($newer)) | Out-Null
[IO.File]::WriteAllText($newer, 'manual upgrade', $utf8)
[IO.File]::Delete($bundled)
foreach ($scenario in 'stale-receipt','no-receipt') {
    if ($scenario -eq 'no-receipt') { [IO.File]::Delete($receipt) }
    $locked = [IO.File]::Open($newer, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try { $kept = Invoke-Reinstall $scenario $true } finally { $locked.Dispose() }
    Assert ($kept.Contains('Preserving newer Codex runtime without verification.')) 'Setup did not keep the newer runtime'
    Assert (!$kept.Contains('Verified component reused: codex')) 'Setup claimed to verify the manual upgrade'
    Assert (![IO.File]::Exists($bundled) -and [IO.File]::ReadAllText($newer) -eq 'manual upgrade') 'Setup changed the runtime'
    if ($scenario -eq 'stale-receipt') {
        Assert ((Get-FileHash -LiteralPath $receipt).Hash -eq $originalReceipt) 'Existing receipt was rewritten'
    } else {
        Assert (![IO.File]::Exists($receipt)) 'Setup issued a receipt for a user-provided runtime'
    }
}
Write-Output 'PASS: older installer preserved a newer Codex runtime with a stale or missing receipt.'

# The uninstaller does not own a version the user added after Setup finished.
$uninstaller = Join-Path $installed 'unins000.exe'
$uninstallLog = Join-Path $work 'success\uninstall.log'
$process = Start-Process -FilePath $uninstaller -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/LOG="'+$uninstallLog+'"')) -PassThru -WindowStyle Hidden
try {
    Assert ($process.WaitForExit(60000) -and $process.ExitCode -eq 0) 'Uninstall failed before reinstall'
} finally { $process.Dispose() }
Assert (![IO.File]::Exists((Join-Path $installed 'MyCodex.exe')) -and [IO.File]::Exists($newer)) 'Unexpected files after uninstall'
# Inno's temporary child can still be closing the log when the launcher exits.
$deadline = [DateTime]::UtcNow.AddSeconds(5)
while ($true) {
    try { $uninstalled = [IO.File]::ReadAllText($uninstallLog); break }
    catch [IO.IOException] {
        if ([DateTime]::UtcNow -ge $deadline) { throw }
        Start-Sleep -Milliseconds 100
    }
}
Assert ($uninstalled.Contains('action=PrepareUninstall result=0') -and $uninstalled.Contains('action=FinalizeUninstall result=0')) 'Uninstall protocol did not complete'
[IO.File]::WriteAllText($conflict, 'block the first reinstall')
$cancelled = Invoke-Reinstall 'interrupted-reinstall' $false
Assert ($cancelled.Contains('action=rollback result=0')) 'Interrupted reinstall did not roll back'
Assert (![IO.File]::Exists((Join-Path $installed 'runtime\auth-core\mycodex-auth-host.exe'))) 'Cancelled reinstall revived an uninstalled backend'
Remove-Item -LiteralPath $conflict
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($bundled)) | Out-Null
[IO.File]::Move($newer, $bundled)
$unknown = Invoke-Reinstall 'protect-unowned' $false
Assert ($unknown.Contains('action=plan result=14') -and [IO.File]::ReadAllText($bundled) -eq 'manual upgrade') 'Reinstall overwrote an unowned directory'
[IO.File]::Move($bundled, $newer)
$null = Invoke-Reinstall 'same-folder' $true
Assert (![IO.File]::Exists($bundled) -and [IO.File]::ReadAllText($newer) -eq 'manual upgrade') 'Reinstall replaced the newer runtime'
Write-Output 'PASS: uninstall and reinstall preserved a manual runtime in the original directory.'

$older = Join-Path $codex "0.177.0\$codexRelative"
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($older)) | Out-Null
[IO.File]::Move($newer, $older)
$null = Invoke-Reinstall 'older-runtime' $true
Assert ([IO.File]::ReadAllText($bundled) -eq 'fixture' -and [IO.File]::Exists($receipt)) 'Setup did not upgrade the older runtime'
Write-Output 'PASS: installer upgraded an older Codex runtime.'

[IO.File]::WriteAllText((Join-Path $source 'abort-finalize'), 'fixture', $utf8)
Test-Installer 'helper-interrupted' $true
Remove-Item -LiteralPath (Join-Path $source 'abort-finalize')
[IO.File]::WriteAllText((Join-Path $package 'version-fail'), 'fixture', $utf8)
Test-Installer 'no-install-time-backend-probe' $false

# Exercise the actual static hash gate independently of any running backend.
$iss = [IO.File]::ReadAllText((Join-Path $repo 'tools\installer\MyCodex.iss'))
$begin = $iss.IndexOf('function AuthenticationFilesInstalled(): Boolean;', [StringComparison]::Ordinal)
$end = $iss.IndexOf('function VerifiedExitCapability(', $begin, [StringComparison]::Ordinal)
$check = $iss.Substring($begin, $end - $begin)
$integrityScript = @"
[Setup]
AppName=MyCodex isolated authentication integrity test
AppVersion=1
DefaultDirName=$work\integrity-installed
PrivilegesRequired=lowest
CreateUninstallRegKey=no
Uninstallable=no
DisableProgramGroupPage=yes
OutputDir=$work
OutputBaseFilename=integrity-test
[Files]
Source: "$package\mycodex-auth-host.exe"; DestDir: "{tmp}"; Flags: dontcopy
Source: "$package\mycodex-auth-host.manifest.json"; DestDir: "{tmp}"; Flags: dontcopy
Source: "$package\LICENSE"; DestDir: "{tmp}"; Flags: dontcopy
Source: "$package\*"; DestDir: "{app}\runtime\auth-core"; Flags: ignoreversion
[Code]
var Valid: Boolean;
$check
procedure CurStepChanged(Step: TSetupStep);
var Scenario: String;
begin
  if Step <> ssPostInstall then Exit;
  ExtractTemporaryFile('mycodex-auth-host.exe');
  ExtractTemporaryFile('mycodex-auth-host.manifest.json');
  ExtractTemporaryFile('LICENSE');
  Scenario := ExpandConstant('{param:CASE|valid}');
  if Scenario = 'missing' then DeleteFile(ExpandConstant('{app}\runtime\auth-core\mycodex-auth-host.exe'));
  if Scenario = 'changed' then SaveStringToFile(ExpandConstant('{app}\runtime\auth-core\mycodex-auth-host.exe'), 'changed', False);
  if Scenario = 'manifest' then SaveStringToFile(ExpandConstant('{app}\runtime\auth-core\mycodex-auth-host.manifest.json'), '{}', False);
  Valid := AuthenticationFilesInstalled();
end;
function GetCustomSetupExitCode(): Integer;
begin
  if Valid then Result := 0 else Result := 10;
end;
"@
$integrityPath = Join-Path $work 'integrity-test.iss'
[IO.File]::WriteAllText($integrityPath, $integrityScript, $utf8)
& $IsccPath /Q $integrityPath
Assert ($LASTEXITCODE -eq 0) 'Static integrity fixture did not compile'
foreach ($scenario in @('valid', 'missing', 'changed', 'manifest')) {
    $child = Start-Process -FilePath (Join-Path $work 'integrity-test.exe') -ArgumentList @('/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/CASE=' + $scenario)) -PassThru -WindowStyle Hidden
    try {
        Assert ($child.WaitForExit(60000)) 'Static integrity fixture timed out'
        $expected = if ($scenario -eq 'valid') { 0 } else { 10 }
        Assert ($child.ExitCode -eq $expected) ('Wrong static integrity decision: ' + $scenario)
    } finally { $child.Dispose() }
}
Write-Host 'PASS: compiled maintenance, integrity failures, deferred restart/recovery, and installer success when Finalize exits -1 before logging.'
Write-Host ('Artifacts: ' + $work)
