function InstallerCheckError(): String;
begin
  Result := FmtMessage(CustomMessage('InstallerCheckFailed'), [ExpandConstant('{log}')]);
end;

function PlanComponents(): String;
var
  Index: Integer;
begin
  Result := '';
  case RunInstallerMaintenance('plan') of
    0: begin
      if not LoadStringsFromFile(ExpandConstant('{tmp}\components.txt'), ReusedComponents) then
        Result := InstallerCheckError();
      for Index := 0 to GetArrayLength(ReusedComponents) - 1 do
        if ReusedComponents[Index] = 'keep-newer-codex' then
        begin
          ReusedComponents[Index] := 'codex';
          Log('Preserving newer Codex runtime without verification.');
        end
        else
          Log('Verified component reused: ' + ReusedComponents[Index]);
    end;
    13: Result := FmtMessage(CustomMessage('PreviousBackup'), [ExpandConstant('{app}\.mc-backup')]);
    14: Result := CustomMessage('UnownedComponents');
    else Result := InstallerCheckError();
  end;
end;

function InstallComponent(Name: String): Boolean;
var
  Index: Integer;
begin
  Result := False;
  for Index := 0 to GetArrayLength(ReusedComponents) - 1 do
    if ReusedComponents[Index] = Name then Exit;
  Result := True;
end;

procedure ShowComponent(Name: String);
begin
  if CurrentComponent = Name then Exit;
  if CurrentComponent <> '' then
    Log(Format('Installation step: %s elapsedMs=%d', [CurrentComponent, InstallationTicks() - ComponentStart]));
  CurrentComponent := Name;
  ComponentStart := InstallationTicks();
  Log('Installation step started: ' + Name);
  if WizardForm = nil then Exit;
  WizardForm.FilenameLabel.Visible := False;
  WizardForm.StatusLabel.Caption := CustomMessage(Name);
  WizardForm.Repaint;
end;

procedure RestoreInstallation();
var
  Restored: Boolean;
begin
  if not TransactionStarted then Exit;
  TransactionStarted := False;
  ShowComponent('RestoringInstallation');
  Restored := True;
  if ExpectedManifestChanged then
  begin
    if FileExists(ExpandConstant('{app}\.mc-backup\previous-expected.json')) then
      Restored := CopyFile(ExpandConstant('{app}\.mc-backup\previous-expected.json'), AuthenticationStatePath + '.installed', False)
    else if FileExists(AuthenticationStatePath + '.installed') then
      Restored := DeleteFile(AuthenticationStatePath + '.installed');
  end;
  if Restored then
    Restored := RunInstallerMaintenance('rollback') = 0
  else
    RunInstallerMaintenance('rollback-keep');
  if not Restored then
  begin
    AuthenticationPrepared := False;
    SuppressibleMsgBox(FmtMessage(CustomMessage('RestoreFailed'), [ExpandConstant('{app}\.mc-backup')]), mbError, MB_OK, IDOK);
  end;
end;
