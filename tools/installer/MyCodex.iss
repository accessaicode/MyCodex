#ifndef MyCodexVersion
  #define MyCodexVersion "3.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\..\artifacts\package\MyCodex"
#endif

#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

#ifndef MaximumInstallRootLength
  #error MaximumInstallRootLength is required; use tools/installer/build-installer.ps1.
#endif

#ifdef ExcludedCodexTarget
  #define CodexExcludes "*.pdb,\*\" + ExcludedCodexTarget
#else
  #define CodexExcludes "*.pdb"
#endif

[Setup]
#ifdef AuthenticationInstallTest
AppId={#AuthenticationInstallTest}
CreateUninstallRegKey=no
DisableFinishedPage=yes
#else
AppId={{1C2A4E62-3C4A-4D6B-AB9A-2F6B6A0F6A21}
#endif
AppName=MyCodex
AppVersion={#MyCodexVersion}
VersionInfoVersion={#MyCodexVersion}
VersionInfoProductVersion={#MyCodexVersion}
VersionInfoProductTextVersion={#MyCodexVersion}
VersionInfoDescription=MyCodex Setup
#ifdef MyCodexSign
AppPublisher=Customized Little Blind (Hangzhou) Technology Co., Ltd
SignTool=winsign
SignedUninstaller=yes
SignToolRetryCount=0
#endif
AppVerName=MyCodex {#MyCodexVersion}
DefaultDirName={localappdata}\Programs\MyCodex
DefaultGroupName=MyCodex
UninstallDisplayIcon={app}\MyCodex.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
WizardStyle=classic
Compression=lzma2/ultra64
SolidCompression=yes
LZMANumBlockThreads=2
LZMAUseSeparateProcess=yes
OutputDir={#OutputDir}
OutputBaseFilename=MyCodex_v{#MyCodexVersion}_Setup
DisableProgramGroupPage=yes
DisableDirPage=no
CloseApplications=no
RestartApplications=no
ChangesAssociations=no
UsePreviousAppDir=yes
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=yes
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
english.InstallPathTooLong=The installation folder is too long for the bundled files. Choose a shorter path (at most %1 characters).
chinesesimp.InstallPathTooLong=安装目录过长，无法完整安装所带组件。请选择更短的路径（最多 %1 个字符）。
english.ResourceUsersRunning=A target or shared runtime is still using installation files. Close it and retry. Setup cannot replace files until all resource users have stopped.
chinesesimp.ResourceUsersRunning=目标或共享运行时仍在使用安装文件。请关闭后重试；相关进程退出前，安装程序不会替换文件。
english.ManagedProcessesStopFailed=Setup could not stop a backend process owned by this installation. Finish pending work and retry. Provide the Setup log if the problem persists.
chinesesimp.ManagedProcessesStopFailed=无法停止属于本安装目录的后台进程。请完成待处理工作后重试；若仍失败，请提供安装日志。
english.AuthenticationMaintenanceFailed=Authentication backend maintenance failed. Finish any pending sign-in or requests and retry. Before uninstalling, switch any converted provider to a direct provider.
chinesesimp.AuthenticationMaintenanceFailed=认证后台维护失败。如有登录或请求尚未完成，请等待完成后重试。卸载前请将转换供应商切换为直连配置。
english.AuthenticationInspectionFailed=Windows could not verify the authentication process for this installation. No backend was forcibly stopped. Close MyCodex and its authentication backend, then retry. If the problem persists, check Windows Management Instrumentation (WMI).
chinesesimp.AuthenticationInspectionFailed=Windows 无法核实本安装目录的认证后台进程。程序没有强制停止后台。请退出 MyCodex 和认证后台后重试。若仍失败，请检查 Windows 管理规范（WMI）。
english.LegacyAuthenticationRunning=The legacy authentication backend is running in this installation. Switch to a direct provider and exit the old backend before retrying.
chinesesimp.LegacyAuthenticationRunning=本安装目录的旧版认证后台仍在运行。请先切换为直连配置，退出旧版后台后重试。
english.AuthenticationRecoveryFailed=Authentication routing could not be restored. The previous backend package was retained for recovery. Check the authentication center before using a converted provider.
chinesesimp.AuthenticationRecoveryFailed=认证路由未能恢复，先前的后台包已保留用于恢复。使用转换供应商前请检查认证中心。
english.AuthenticationVerificationFailed=Installation did not complete: files are missing or damaged. MyCodex was not started. Retry installation. Setup log: %1
chinesesimp.AuthenticationVerificationFailed=安装未完成：安装文件缺失或损坏，未启动 MyCodex。请重新运行安装程序。安装日志：%1
english.VerifyingAuthentication=Checking installed authentication files...
chinesesimp.VerifyingAuthentication=正在检查认证组件文件……
english.AuthenticationRecoveryPending=MyCodex is installed. Authentication services could not start yet; MyCodex will retry when opened. Your accounts and settings have been kept.
chinesesimp.AuthenticationRecoveryPending=MyCodex 已安装。认证服务暂未启动，打开 MyCodex 后将自动重试。您的账号和设置已保留。
english.InstallationIncomplete=Installation incomplete
chinesesimp.InstallationIncomplete=安装未完成

english.ResourceInspectionFailed=Setup could not check whether the installation folder is in use. This does not mean MyCodex is running. Retry or provide the Setup log (/LOG) for diagnosis.
chinesesimp.ResourceInspectionFailed=安装程序无法检查安装目录是否正在使用，这不代表 MyCodex 正在运行。请重试，或提供安装日志（/LOG）协助排查。
english.PreparingCheckInstallation=Checking whether MyCodex is running from the installation folder...
chinesesimp.PreparingCheckInstallation=正在检查安装目录中的 MyCodex 是否正在运行……
english.PreparingAuthentication=Preparing the authentication backend for the update...
chinesesimp.PreparingAuthentication=正在准备更新认证后台……
english.PreparingBackgroundProcesses=Stopping background processes of this installation...
chinesesimp.PreparingBackgroundProcesses=正在停止本安装目录的后台进程……
english.ResourceDiagnosticLocation=Process diagnostics (can be copied and sent for support): %1
chinesesimp.ResourceDiagnosticLocation=进程诊断文件（可复制内容反馈）：%1
english.InstallationReservationFailed=Another installation or update is in progress, or the installation lock could not be acquired. Wait for it to finish and retry.
chinesesimp.InstallationReservationFailed=其他安装或更新正在进行，或无法取得安装锁。请等待其结束后重试。
english.PreparingTargetExit=Saving and exiting all targets using this installation. If MyCodex asks to exit or save, confirm or save to continue; cancelling will stop installation.
chinesesimp.PreparingTargetExit=正在保存并退出使用此安装目录的全部目标。若 MyCodex 显示退出确认或保存对话框，请完成确认或保存以继续；取消将中止安装。
english.TargetExitCancelled=MyCodex did not exit: exit was cancelled, saving failed, a dialog is still open, or exit was not confirmed in time. Installation was stopped; close any open MyCodex dialog, finish the save or pending operation, and retry.
chinesesimp.TargetExitCancelled=MyCodex 未能退出：可能是退出被取消、保存失败、仍有对话框打开，或未及时确认退出。安装已中止；请关闭 MyCodex 中打开的对话框，完成保存或待处理操作后重试。
english.ForceCloseTargets=MyCodex could not close normally. Force close all MyCodex windows and bundled runtime processes from this installation and continue?%n%nThis stops running tasks and may lose unsaved content. Other installation folders will not be affected.%n%nChoose No to cancel forced closure and keep the remaining processes running.
chinesesimp.ForceCloseTargets=MyCodex 无法正常退出。是否强制关闭本安装目录的全部 MyCodex 窗口和内置运行时，并继续？%n%n这会中断正在运行的任务，未保存的内容可能丢失。不会关闭其他安装目录的程序。%n%n选择“否”将取消强制关闭，保留尚在运行的进程。
english.PreparingForceClose=Force closing this installation's clients and runtimes after your confirmation...
chinesesimp.PreparingForceClose=正在按您的确认强制关闭本安装目录的客户端和运行时……

english.CheckingComponents=Checking installed components...
chinesesimp.CheckingComponents=正在检查已安装的组件……
english.InstallingApp=Installing MyCodex...
chinesesimp.InstallingApp=正在安装 MyCodex 主程序……
english.InstallingBrowser=Installing browser components...
chinesesimp.InstallingBrowser=正在安装浏览器组件……
english.InstallingCodex=Installing the Codex runtime...
chinesesimp.InstallingCodex=正在安装 Codex 运行时……
english.InstallingGit=Installing Git...
chinesesimp.InstallingGit=正在安装 Git 组件……
english.CheckingPayload=Verifying installed files...
chinesesimp.CheckingPayload=正在验证安装文件……
english.InstallerCheckFailed=Could not check or back up installed files. Check permissions and available disk space, then retry. Setup log: %1
chinesesimp.InstallerCheckFailed=无法检查或备份安装文件。请检查目录权限和磁盘空间后重试。安装日志：%1
english.PreviousBackup=A previous update left a backup in %1. It has been preserved. Recover the previous installation before retrying.
chinesesimp.PreviousBackup=上次更新留下的备份已保留在 %1。请先恢复上次的安装，再重试。
english.UnownedComponents=This folder contains runtime files from another installation. Choose an empty folder.
chinesesimp.UnownedComponents=这个目录中已有其他运行时文件。请选择空目录。
english.RestoringInstallation=Restoring the previous installation...
chinesesimp.RestoringInstallation=正在恢复原来的安装……
english.RestoreFailed=Some files could not be restored. Keep the backup at %1 for recovery.
chinesesimp.RestoreFailed=部分文件未能还原。请保留 %1 中的备份以便恢复。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[UninstallDelete]
Type: files; Name: "{app}\runtime\codex\.mycodex-verified"
Type: files; Name: "{app}\runtime\codex\.mutation.lock"
Type: dirifempty; Name: "{app}\runtime\codex"
Type: dirifempty; Name: "{app}\runtime"
Type: files; Name: "{app}\tools\installation-exit.version"

[Files]
; Setup helpers come first, in extraction order. With solid compression, extracting a file
; decompresses everything stored before it; placed after the payload, each helper cost
; several seconds of silent waiting before installation started. Duplicate sources share
; their first storage location, so the installed copies below reuse this small chunk.
Source: "{#InstallerInventory}"; DestDir: "{tmp}"; DestName: "payload.sha256"; Flags: dontcopy
Source: "InstallerImageGuard.cs"; DestDir: "{tmp}"; Flags: dontcopy
Source: "Test-MyCodexResourceUsers.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "Close-LegacyMyCodexTargets.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "LegacyTargetExit.cs"; DestDir: "{tmp}"; Flags: dontcopy
Source: "Stop-MyCodexManagedProcesses.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\MyCodex.exe"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\Infrastructure.dll"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\Application.dll"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\Domain.dll"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\Shared.dll"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\runtime\auth-core\mycodex-auth-host.manifest.json"; DestDir: "{tmp}"; DestName: "expected-authentication.json"; Flags: dontcopy
Source: "{#SourceDir}\runtime\auth-core\mycodex-auth-host.exe"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\runtime\auth-core\mycodex-auth-host.manifest.json"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\runtime\auth-core\LICENSE"; DestDir: "{tmp}"; Flags: dontcopy
Source: "InstallerImageGuard.cs"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "Test-MyCodexResourceUsers.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "Stop-MyCodexManagedProcesses.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "Close-LegacyMyCodexTargets.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "LegacyTargetExit.cs"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,\relay\*,\runtime\relay,\computer-use,\runtime\cua,\runtime\computer-use,\browser-use\host,\tts\byctrl,\runtime\browser,\runtime\browser-host,\runtime\codex,\runtime\git"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak; BeforeInstall: ShowComponent('InstallingApp')
Source: "{#SourceDir}\runtime\browser\*"; DestDir: "{app}\runtime\browser"; Excludes: "*.pdb,\*\bin\node_modules\@oai\sky\bin,\*\bin\node_modules\@oai\cua\bin"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak skipifsourcedoesntexist; Check: InstallComponent('browser'); BeforeInstall: ShowComponent('InstallingBrowser')
Source: "{#SourceDir}\runtime\browser-host\*"; DestDir: "{app}\runtime\browser-host"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak skipifsourcedoesntexist; Check: InstallComponent('browser-host'); BeforeInstall: ShowComponent('InstallingBrowser')
Source: "{#SourceDir}\runtime\codex\*"; DestDir: "{app}\runtime\codex"; Excludes: "{#CodexExcludes}"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak skipifsourcedoesntexist; Check: InstallComponent('codex'); BeforeInstall: ShowComponent('InstallingCodex')
Source: "{#SourceDir}\runtime\git\*"; DestDir: "{app}\runtime\git"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak skipifsourcedoesntexist; Check: InstallComponent('git'); BeforeInstall: ShowComponent('InstallingGit')
; Resolve the exit marker last. A failed source expansion aborts the file phase before Inno commits its uninstall log.
Source: "{code:VerifiedExitCapability}"; DestDir: "{app}\tools"; DestName: "installation-exit.version"; ExternalSize: 66; Flags: external ignoreversion

[Icons]
#ifndef AuthenticationInstallTest
Name: "{autoprograms}\MyCodex"; Filename: "{app}\MyCodex.exe"
Name: "{autodesktop}\MyCodex"; Filename: "{app}\MyCodex.exe"; Tasks: desktopicon
#endif

[Run]
#ifndef AuthenticationInstallTest
Filename: "{app}\MyCodex.exe"; Description: "{cm:LaunchProgram,MyCodex}"; Flags: nowait postinstall skipifsilent; Check: CanLaunchInstalledApplication
#endif

[Code]
const
  BM_CLICK = $00F5;
var
  AuthenticationPrepared: Boolean;
  AuthenticationInstalled: Boolean;
  AuthenticationFinalizationFailed: Boolean;
  AuthenticationRecoveryPending: Boolean;
  AuthenticationStatePath: String;
  ReusedComponents: TArrayOfString;
  TransactionStarted, ExpectedManifestChanged: Boolean;
  OnlineUpdateStarted: Boolean;
  CurrentComponent: String;
  ComponentStart: LongWord;

function CheckInstallPath(): String;
begin
  if Length(ExpandConstant('{app}')) > {#MaximumInstallRootLength} then
    Result := FmtMessage(CustomMessage('InstallPathTooLong'), ['{#MaximumInstallRootLength}'])
  else
    Result := '';
end;

function CanLaunchInstalledApplication(): Boolean;
begin
  Result := AuthenticationInstalled;
end;

function ExistingInstallation(): Boolean;
begin
  Result := (Length(WizardDirValue()) <= {#MaximumInstallRootLength}) and
    FileExists(AddBackslash(WizardDirValue()) + 'MyCodex.exe');
end;

function ConfirmedOnlineUpdate(): Boolean;
begin
  Result := not WizardSilent() and (ExpandConstant('{param:MYCODEXUPDATE|0}') = '1') and
    (CompareText(ExpandConstant('{param:DIR|}'), WizardDirValue()) = 0) and ExistingInstallation();
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := ((PageID = wpSelectDir) and ExistingInstallation()) or
    ((PageID = wpSelectTasks) and ConfirmedOnlineUpdate());
end;

#include "InstallationTargets.iss"
#include "InstallationPayload.iss"

function AuthenticationMaintenance(Action: String; StatePath: String): String;
var
  Started: Boolean;
  ResultCode: Integer;
  Arguments: String;
  Executable: String;
begin
  Arguments := '--authentication-maintenance ' + Action + ' "' + ExpandConstant('{app}') + '" "' + StatePath + '"';
  if IsUninstaller then Executable := ExpandConstant('{app}\MyCodex.exe')
  else Executable := ExpandConstant('{tmp}\MyCodex.exe');
  ResultCode := -1;
  Started := Exec(Executable, Arguments, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log(Format('Authentication maintenance: action=%s result=%d started=%d diagnostics=%s.log', [Action, ResultCode, Ord(Started), StatePath]));
  Result := CustomMessage('AuthenticationMaintenanceFailed');
  if not Started then Log('Authentication maintenance launch error: ' + SysErrorMessage(ResultCode))
  else case ResultCode of
    0: Result := '';
    3: Result := CustomMessage('AuthenticationInspectionFailed');
    4: Result := CustomMessage('LegacyAuthenticationRunning');
  end;
end;

procedure RecoverAuthentication();
begin
  if not AuthenticationPrepared then Exit;
  AuthenticationPrepared := False;
  if AuthenticationMaintenance('Resume', AuthenticationStatePath) <> '' then
    SuppressibleMsgBox(CustomMessage('AuthenticationRecoveryFailed'), mbError, MB_OK, IDOK);
end;

procedure SetPreparingStatus(const Text: String);
begin
  // Each preparation step can take a moment; say what is happening instead of a static page.
  WizardForm.PreparingLabel.Caption := Text;
  Log('Preparation step: ' + Text);
  WizardForm.Repaint;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  ScriptPath: String;
  Arguments: String;
begin
  Result := CheckInstallPath();
  if Result <> '' then Exit;
  SetPreparingStatus(CustomMessage('PreparingCheckInstallation'));
  SetArrayLength(ReusedComponents, 0);
  MaintenanceHelper('payload.sha256');
  MaintenanceHelper('InstallerImageGuard.cs');
  MaintenanceHelper('Test-MyCodexResourceUsers.ps1');
  MaintenanceHelper('MyCodex.exe');
  MaintenanceHelper('Infrastructure.dll');
  MaintenanceHelper('Application.dll');
  MaintenanceHelper('Domain.dll');
  MaintenanceHelper('Shared.dll');
  try
    Result := PrepareInstallationTargets();
    if Result <> '' then Exit;
    SetPreparingStatus(CustomMessage('CheckingComponents'));
    Result := PlanComponents();
    if Result <> '' then Exit;
    SetPreparingStatus(CustomMessage('PreparingAuthentication'));
    ExtractTemporaryFile('expected-authentication.json');
    ExtractTemporaryFile('mycodex-auth-host.exe');
    ExtractTemporaryFile('mycodex-auth-host.manifest.json');
    ExtractTemporaryFile('LICENSE');
    AuthenticationStatePath := ExpandConstant('{localappdata}\MyCodex\authentication-updates\') + GetMD5OfString(ExpandConstant('{app}')) + '\state.json';
    ForceDirectories(ExtractFileDir(AuthenticationStatePath));
    AuthenticationPrepared := True;
    Result := AuthenticationMaintenance('Prepare', AuthenticationStatePath);
    if Result <> '' then Exit;
    if not HasBundledRelay() then Exit;
    SetPreparingStatus(CustomMessage('PreparingBackgroundProcesses'));
    ExtractTemporaryFile('Stop-MyCodexManagedProcesses.ps1');
    ScriptPath := ExpandConstant('{tmp}\Stop-MyCodexManagedProcesses.ps1');
    Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '" -InstallRoot "' + ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      Result := CustomMessage('ManagedProcessesStopFailed')
    else if ResultCode <> 0 then
      Result := CustomMessage('ManagedProcessesStopFailed')
    else
      Result := '';
  finally
    if Result <> '' then
    begin
      RecoverAuthentication();
      ReleaseInstallationReservation();
    end;
  end;
end;

function AuthenticationFilesInstalled(): Boolean;
var
  Names: TArrayOfString;
  Index: Integer;
  Source, Destination: String;
begin
  Result := False;
  Names := ['mycodex-auth-host.exe', 'mycodex-auth-host.manifest.json', 'LICENSE'];
  try
    for Index := 0 to GetArrayLength(Names) - 1 do
    begin
      Source := ExpandConstant('{tmp}\') + Names[Index];
      Destination := ExpandConstant('{app}\runtime\auth-core\') + Names[Index];
      if not FileExists(Destination) then Exit;
      if GetSHA256OfFile(Destination) <> GetSHA256OfFile(Source) then Exit;
    end;
    Result := True;
  except
    Log('Authentication package integrity check failed.');
  end;
end;

function VerifiedExitCapability(Param: String): String;
begin
  Result := ExpandConstant('{tmp}\installation-exit.version');
  if not TransactionStarted or AuthenticationInstalled then Exit;
  ShowComponent('CheckingPayload');
  AuthenticationInstalled := AuthenticationFilesInstalled() and (RunInstallerMaintenance('verify') = 0);
  if not AuthenticationInstalled then
    RaiseException(FmtMessage(CustomMessage('AuthenticationVerificationFailed'), [ExpandConstant('{log}')]));
  if not SaveStringToFile(Result, '1:' + GetSHA256OfFile(ExpandConstant('{app}\MyCodex.exe')), False) then
    RaiseException(InstallerCheckError());
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  GuardError: String;
begin
  if CurStep = ssInstall then
  begin
    GuardError := ResourceGuardMessage(RunResourceGuard(' -IncludeManagedProcesses'));
    if GuardError <> '' then RaiseException(GuardError);
    TransactionStarted := True;
    if RunInstallerMaintenance('stage') <> 0 then RaiseException(InstallerCheckError());
    if FileExists(AuthenticationStatePath + '.installed') and
       not CopyFile(AuthenticationStatePath + '.installed', ExpandConstant('{app}\.mc-backup\previous-expected.json'), False) then
      RaiseException(InstallerCheckError());
    ExpectedManifestChanged := True;
    // Record the new identity before any files change, even if the helper cannot start afterwards.
    if not CopyFile(ExpandConstant('{tmp}\expected-authentication.json'), AuthenticationStatePath + '.installed.tmp', False) then
      RaiseException(InstallerCheckError());
    if FileExists(AuthenticationStatePath + '.installed') and not DeleteFile(AuthenticationStatePath + '.installed') then
      RaiseException(InstallerCheckError());
    if not RenameFile(AuthenticationStatePath + '.installed.tmp', AuthenticationStatePath + '.installed') then
      RaiseException(InstallerCheckError());
  end;
  if CurStep = ssPostInstall then
  begin
    try
      AuthenticationFinalizationFailed := not AuthenticationInstalled;
      if AuthenticationInstalled then
      begin
        TransactionStarted := False;
        AuthenticationPrepared := False;
        if RunInstallerMaintenance('commit') <> 0 then
          Log('Component cleanup incomplete. Check the installation backup before the next update.');
        AuthenticationRecoveryPending := AuthenticationMaintenance('Finalize', AuthenticationStatePath) <> '';
      end
      else
      begin
        RestoreInstallation();
        RecoverAuthentication();
      end;
      Log(Format('Installation verification and finalization elapsedMs=%d', [InstallationTicks() - ComponentStart]));
    finally
      ReleaseInstallationReservation();
    end;
  end;
end;

procedure DeinitializeSetup();
begin
  try
    RestoreInstallation();
    RecoverAuthentication();
  finally
    ReleaseInstallationReservation();
  end;
end;

function GetCustomSetupExitCode(): Integer;
begin
  if AuthenticationFinalizationFailed then Result := 10 else Result := 0;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  // Inno requires a Ready page if all earlier pages were skipped. Advance only once.
  if (CurPageID = wpReady) and not OnlineUpdateStarted and ConfirmedOnlineUpdate() then
  begin
    OnlineUpdateStarted := True;
    Log('Starting confirmed online update.');
    PostMessage(WizardForm.NextButton.Handle, BM_CLICK, 0, 0);
  end
  else if (CurPageID = wpFinished) and AuthenticationFinalizationFailed then
  begin
    WizardForm.FinishedHeadingLabel.Caption := CustomMessage('InstallationIncomplete');
    WizardForm.FinishedLabel.Caption := FmtMessage(CustomMessage('AuthenticationVerificationFailed'), [ExpandConstant('{log}')]);
    WizardForm.RunList.Visible := False;
  end
  else if (CurPageID = wpFinished) and AuthenticationRecoveryPending then
    WizardForm.FinishedLabel.Caption := CustomMessage('AuthenticationRecoveryPending');
end;

function InitializeUninstall(): Boolean;
begin
  // No shutdown or mutation until the user accepts Inno's uninstall confirmation.
  Result := True;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  ResultCode: Integer;
  Arguments: String;
  GuardError: String;
begin
  if Step <> usUninstall then Exit;
  // Exceptions here abort before Inno deletes any files; Deinitialize releases the gate.
  GuardError := PrepareInstallationTargets();
  if GuardError <> '' then RaiseException(GuardError);
  SetTargetMaintenanceStatus(CustomMessage('PreparingAuthentication'));
  AuthenticationStatePath := ExpandConstant('{tmp}\authentication-uninstall.json');
  AuthenticationPrepared := True;
  GuardError := AuthenticationMaintenance('PrepareUninstall', AuthenticationStatePath);
  if GuardError <> '' then RaiseException(GuardError);
  if HasBundledRelay() then
  begin
    SetTargetMaintenanceStatus(CustomMessage('PreparingBackgroundProcesses'));
    Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + MaintenanceHelper('Stop-MyCodexManagedProcesses.ps1') + '" -InstallRoot "' + ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then ResultCode := 2;
    if ResultCode <> 0 then RaiseException(CustomMessage('ManagedProcessesStopFailed'));
  end;
  GuardError := ResourceGuardMessage(RunResourceGuard(' -IncludeManagedProcesses'));
  if GuardError <> '' then RaiseException(GuardError);
  GuardError := AuthenticationMaintenance('FinalizeUninstall', AuthenticationStatePath);
  if GuardError <> '' then RaiseException(GuardError);
  AuthenticationPrepared := False;
end;

procedure DeinitializeUninstall();
begin
  try
    RecoverAuthentication();
  finally
    ReleaseInstallationReservation();
  end;
end;
