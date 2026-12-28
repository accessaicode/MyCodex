// Shared with target startup; held by Setup until all files have been replaced.
var
  InstallationMutex: THandle;
  InstallationMutexRoot: String;
  ResourceDiagnosticPath: String;
  ResourceDiagnosticDetails: String;

function OpenInstallationMutex(Attributes: Integer; InitialOwner: Boolean; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function WaitInstallationMutex(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function ReleaseInstallationMutex(Handle: THandle): Boolean;
  external 'ReleaseMutex@kernel32.dll stdcall';
function CloseInstallationMutex(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function MaintenanceHelper(Name: String): String;
begin
  if IsUninstaller() then Result := ExpandConstant('{app}\tools\') + Name
  else
  begin
    Result := ExpandConstant('{tmp}\') + Name;
    if not FileExists(Result) then ExtractTemporaryFile(Name);
  end;
end;

function UninstallerGuardArguments(): String;
begin
  Result := '';
  if IsUninstaller() then Result := ' -UninstallerPath "' + ExpandConstant('{uninstallexe}') + '"';
end;

function HasBundledRelay(): Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\runtime\relay\mycodex-relay.exe')) or
            FileExists(ExpandConstant('{app}\relay\mycodex-relay.exe'));
end;

procedure SetTargetMaintenanceStatus(Text: String);
begin
  Log('Target maintenance: ' + Text);
  if IsUninstaller() then
  begin
    UninstallProgressForm.StatusLabel.Caption := Text;
    UninstallProgressForm.Repaint;
  end
  else
  begin
    WizardForm.PreparingLabel.Caption := Text;
    WizardForm.Repaint;
  end;
end;

// The exit step ended this helper, which waits for paired phones. Bring it back even after a cancelled update.
// Only versions that know the option register it, and uninstalling removes the registration first.
procedure ResumePhoneWakeHelper(Root: String);
var
  Names: TArrayOfString;
  Command, Name, Prefix: String;
  Index, ResultCode: Integer;
begin
  // A committed backup may still be awaiting cleanup. The helper validates its marker too.
  if DirExists(AddBackslash(Root) + '.mc-backup') and
    (FileExists(AddBackslash(Root) + '.mc-backup\id') or
     not FileExists(AddBackslash(Root) + '.mc-backup\cleanup.id')) then Exit;
  if not RegGetValueNames(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', Names) then Exit;
  for Index := 0 to GetArrayLength(Names) - 1 do
  begin
    if Pos('MyCodex.PhoneWake.', Names[Index]) <> 1 then Continue;
    if not RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', Names[Index], Command) then Continue;
    // Both editions can share one directory.
    Name := 'MyCodex.exe';
    if Pos('MyCodex.Dev.exe"', Command) > 0 then Name := 'MyCodex.Dev.exe';
    Prefix := '"' + AddBackslash(Root) + Name + '" ';
    if CompareText(Copy(Command, 1, Length(Prefix)), Prefix) = 0 then
      if not Exec(AddBackslash(Root) + Name, Copy(Command, Length(Prefix) + 1, Length(Command)) + ' --after-installation', Root, SW_HIDE, ewNoWait, ResultCode) then
        Log(Format('Phone wake helper could not be restarted: %d', [ResultCode]));
  end;
end;

procedure ReleaseInstallationReservation();
begin
  if InstallationMutex <> 0 then
  begin
    ReleaseInstallationMutex(InstallationMutex);
    CloseInstallationMutex(InstallationMutex);
    InstallationMutex := 0;
    ResumePhoneWakeHelper(InstallationMutexRoot);
    InstallationMutexRoot := '';
  end;
end;

#ifdef InstallerInventory
function InstallationTicks(): LongWord;
  external 'GetTickCount@kernel32.dll stdcall';

#if Ver < EncodeVer(6, 4, 0)
function CopyFile(const ExistingFile, NewFile: String; const FailIfExists: Boolean): Boolean;
begin
  Result := FileCopy(ExistingFile, NewFile, FailIfExists);
end;
#endif

function RunInstallerMaintenance(Action: String): Integer;
var
  Started: LongWord;
  Details: AnsiString;
begin
  Started := InstallationTicks();
  DeleteFile(ExpandConstant('{tmp}\installer-error.txt'));
  if not Exec(ExpandConstant('{tmp}\MyCodex.exe'), '--installer-maintenance ' + Action +
      ' "' + ExpandConstant('{app}') + '"', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Result) then Result := 2;
  Log(Format('Installer maintenance: action=%s result=%d elapsedMs=%d', [Action, Result, InstallationTicks() - Started]));
  if LoadStringFromFile(ExpandConstant('{tmp}\installer-error.txt'), Details) then
    Log('Installer maintenance failed: ' + String(Details));
end;
#endif

function RunResourceGuard(ExtraArguments: String): Integer;
var
  Arguments: String;
  Lines: TArrayOfString;
  Index: Integer;
begin
  ResourceDiagnosticDetails := '';
  ResourceDiagnosticPath := ExpandConstant('{localappdata}\MyCodex\installer-diagnostics\') + GetMD5OfString(ExpandConstant('{app}')) + '\resource-users.txt';
  DeleteFile(ResourceDiagnosticPath);
#ifdef InstallerInventory
  if not IsUninstaller() then
  begin
    DeleteFile(ExpandConstant('{tmp}\resource-users.txt'));
    if Pos(' -MutexNamePath ', ExtraArguments) = 1 then Result := RunInstallerMaintenance('mutex')
    else if ExtraArguments = ' -IncludeManagedProcesses' then Result := RunInstallerMaintenance('final')
    else if ExtraArguments = ' -AllowLegacyNodeCleanup' then Result := RunInstallerMaintenance('drain')
    else Result := RunInstallerMaintenance('initial');
    if (Result = 1) and ForceDirectories(ExtractFileDir(ResourceDiagnosticPath)) then
      CopyFile(ExpandConstant('{tmp}\resource-users.txt'), ResourceDiagnosticPath, False);
  end
  else
#endif
  begin
    MaintenanceHelper('InstallerImageGuard.cs');
    Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + MaintenanceHelper('Test-MyCodexResourceUsers.ps1') + '" -InstallRoot "' + ExpandConstant('{app}') + '"' + ExtraArguments + UninstallerGuardArguments();
    if ForceDirectories(ExtractFileDir(ResourceDiagnosticPath)) then
      Arguments := Arguments + ' -DiagnosticPath "' + ResourceDiagnosticPath + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, Result) then
      Result := 2;
  end;
  Log(Format('Installation resource guard: result=%d', [Result]));
  if LoadStringsFromFile(ResourceDiagnosticPath, Lines) then
    for Index := 0 to GetArrayLength(Lines) - 1 do
    begin
      Log('Resource owner: ' + Lines[Index]);
      if Index < 3 then ResourceDiagnosticDetails := ResourceDiagnosticDetails + #13#10 + Lines[Index];
    end;
end;

function ResourceGuardMessage(Code: Integer): String;
var
  DiagnosticLocation: String;
begin
  if Code = 0 then Result := ''
#ifdef InstallerInventory
  else if Code = 13 then Result := FmtMessage(CustomMessage('PreviousBackup'), [ExpandConstant('{app}\.mc-backup')])
#endif
  else if Code = 1 then Result := CustomMessage('ResourceUsersRunning')
  else Result := CustomMessage('ResourceInspectionFailed');
  if Code <> 0 then
  begin
    if FileExists(ResourceDiagnosticPath) then DiagnosticLocation := ResourceDiagnosticPath
    else DiagnosticLocation := ExpandConstant('{log}');
    Result := Result + ResourceDiagnosticDetails + #13#10 + FmtMessage(CustomMessage('ResourceDiagnosticLocation'), [DiagnosticLocation]);
  end;
end;

function ReserveInstallation(): Boolean;
var
  Name: AnsiString;
  WaitResult: LongWord;
begin
  Result := False;
  if (InstallationMutex <> 0) and (InstallationMutexRoot = ExpandConstant('{app}')) then
  begin Result := True; Exit; end;
  ReleaseInstallationReservation();
  if RunResourceGuard(' -MutexNamePath "' + ExpandConstant('{tmp}\installation-mutex.txt') + '"') <> 0 then Exit;
  if not LoadStringFromFile(ExpandConstant('{tmp}\installation-mutex.txt'), Name) then Exit;
  InstallationMutex := OpenInstallationMutex(0, False, String(Name));
  if InstallationMutex = 0 then Exit;
  WaitResult := WaitInstallationMutex(InstallationMutex, 1000);
  Result := (WaitResult = 0) or (WaitResult = $80);
  if Result then InstallationMutexRoot := ExpandConstant('{app}')
  else begin CloseInstallationMutex(InstallationMutex); InstallationMutex := 0; end;
end;

function ConfirmForceClose(): Boolean;
begin
  if (not IsUninstaller() and WizardSilent()) or (IsUninstaller() and UninstallSilent()) then
    Result := ExpandConstant('{param:MYCODEXFORCECLOSE|0}') = '1'
  else
    Result := SuppressibleMsgBox(CustomMessage('ForceCloseTargets'), mbConfirmation,
      MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

function TryForceInstallationTargets(): Boolean;
var
  Code: Integer;
  Arguments: String;
begin
  Result := False;
  if not ConfirmForceClose() then Exit;
  SetTargetMaintenanceStatus(CustomMessage('PreparingForceClose'));
  Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + MaintenanceHelper('Stop-MyCodexManagedProcesses.ps1') + '" -InstallRoot "' + ExpandConstant('{app}') + '" -ForceClients' + UninstallerGuardArguments();
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := 2;
  Log(Format('Explicit installation force-close: result=%d', [Code]));
  Result := Code = 0;
end;

function PrepareInstallationTargets(): String;
var
  Code, ExitCode: Integer;
  Attempt: Integer;
  Capability: AnsiString;
  SupportsExit: Boolean;
  Arguments: String;
begin
  Result := CustomMessage('InstallationReservationFailed');
  if not ReserveInstallation() then Exit;
  Code := RunResourceGuard('');
  Result := ResourceGuardMessage(Code);
  if Code <> 1 then Exit;
  SupportsExit := False;
  // A downgrade or manual executable replacement must not retain stale capability.
  if LoadStringFromFile(ExpandConstant('{app}\tools\installation-exit.version'), Capability) and
      FileExists(ExpandConstant('{app}\MyCodex.exe')) then
    SupportsExit := CompareText(Trim(String(Capability)), '1:' + GetSHA256OfFile(ExpandConstant('{app}\MyCodex.exe'))) = 0;
  SetTargetMaintenanceStatus(CustomMessage('PreparingTargetExit'));
  if SupportsExit then
  begin
    if not Exec(ExpandConstant('{app}\MyCodex.exe'), '--exit-for-install', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then ExitCode := 2;
  end
  else
  begin
    MaintenanceHelper('LegacyTargetExit.cs');
    Log('Installation target exit: legacy normal-close compatibility');
    Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + MaintenanceHelper('Close-LegacyMyCodexTargets.ps1') + '" -InstallRoot "' + ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then ExitCode := 2;
  end;
  Log(Format('Installation target exit: result=%d', [ExitCode]));
  // A save/cancel refusal must stop maintenance, even when recovery was requested.
  if ExitCode = 3 then begin Result := CustomMessage('TargetExitCancelled'); Exit; end;
  if (ExitCode <> 0) and (ExitCode <> 4) then
  begin
    Code := RunResourceGuard('');
    // Only 5 confirms all remaining targets were blocked. Older clients also
    // return 2 for mixed owners, including windows that never got to save.
    if ExitCode <> 5 then begin Result := ResourceGuardMessage(Code); Exit; end;
  end
  else
  // Code 4 means exit was committed. Allow slow targets and their children to finish.
#ifdef InstallerInventory
  if not IsUninstaller() then Code := RunResourceGuard(' -AllowLegacyNodeCleanup')
  else
#endif
  for Attempt := 1 to 10 do
  begin
    Code := RunResourceGuard(' -AllowLegacyNodeCleanup');
    if Code <> 1 then Break;
    Sleep(250);
  end;
  if Code = 1 then
    if TryForceInstallationTargets() then Code := RunResourceGuard(' -AllowLegacyNodeCleanup');
  Result := ResourceGuardMessage(Code);
  if (Code <> 0) or not DirExists(ExpandConstant('{app}\runtime\node')) then Exit;
  // The drain check excludes legacy Node. Confirm before stopping any remaining process.
  Code := RunResourceGuard('');
  Result := ResourceGuardMessage(Code);
  if Code <> 1 then Exit;
  if not ConfirmForceClose() then Exit;
  SetTargetMaintenanceStatus(CustomMessage('PreparingForceClose'));
  Arguments := '-NoProfile -ExecutionPolicy Bypass -File "' + MaintenanceHelper('Stop-MyCodexManagedProcesses.ps1') + '" -InstallRoot "' + ExpandConstant('{app}') + '" -LegacyNodeOnly' + UninstallerGuardArguments();
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := 2;
  Log(Format('Legacy bundled Node cleanup: result=%d', [Code]));
  if Code <> 0 then
  begin
    Result := CustomMessage('ManagedProcessesStopFailed');
    Exit;
  end;
  Result := ResourceGuardMessage(RunResourceGuard(''));
end;

procedure WriteInstallationExitCapability();
begin
  if FileExists(ExpandConstant('{app}\MyCodex.exe')) then
  begin
    ForceDirectories(ExpandConstant('{app}\tools'));
    if not SaveStringToFile(ExpandConstant('{app}\tools\installation-exit.version'),
        '1:' + GetSHA256OfFile(ExpandConstant('{app}\MyCodex.exe')), False) then
      Log('Could not record automatic target exit support.');
  end;
end;
