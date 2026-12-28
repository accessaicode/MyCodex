using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class CredentialVaultForm : DismissibleDialog
    {
        private enum Page { Home, Setup, Backup, Restore, Security, Change, Issues }

        private readonly OfficialVault _vault;
        private readonly AuthenticationCenterClient _auth;
        private readonly string _targetName;
        private readonly SemaphoreSlim _syncGate;
        private readonly FlowLayoutPanel _issues;
        private readonly ComboBox _issueList;
        private readonly Button _manageLocal, _manageCloud, _all, _openIssues, _keepLocal, _useCloud, _pauseTarget, _selectedOnly, _removeEverywhere;
        private OfficialVault.SyncReport _report;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly TextBox _status;
        private readonly FlowLayoutPanel _setup, _home, _pinPanel, _unlock, _backup, _downloads, _security;
        private readonly ComboBox _local, _remote, _devices;
        private readonly CheckBox _automatic, _restoreAutomatic;
        private readonly Button _create, _upload, _pause, _restore, _remove, _approve, _revoke, _changePin, _openBackup, _applyPin, _refresh, _openRestore, _openSecurity, _back;
        private readonly TextBox _pin, _repeat;
        private readonly Label _repeatLabel;
        private string _target;
        private readonly CloudFeedback _dialog;
        private string _feedback;
        private bool _focusPin;
        private Page _page;
        private bool _busy, _known, _closing;

        private sealed class Option<TValue>
        {
            public string Label;
            public TValue Value;
            public bool IsApiKey;
            public bool Automatic;
            public bool IsTrusted;
            public override string ToString() => Label;
        }

        public CredentialVaultForm(OfficialVault vault, AuthenticationCenterClient auth, string targetName, SemaphoreSlim syncGate = null, IScreenReaderService reader = null)
        {
            _vault = vault;
            _dialog = new CloudFeedback(this, reader);
            _syncGate = syncGate;
            _auth = auth;
            _targetName = targetName;
            Text = UiLocalization.Text("Vault.Title");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(490, 400);
            Size = new Size(620, 560);
            UiTheme.ApplyForm(this);

            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, Padding = new Padding(12)
            };
            Controls.Add(layout);
            _status = new TextBox
            {
                Multiline = true, ReadOnly = true, Width = 440, Height = 65,
                BorderStyle = BorderStyle.None, BackColor = BackColor, ForeColor = ForeColor,
                AccessibleName = UiLocalization.Text("Vault.Status"), Text = UiLocalization.Text("Vault.Loading")
            };
            layout.Controls.Add(_status);

            _setup = Section(layout);
            _create = Add(_setup, "Vault.Create", t => OpenPage(Page.Setup, t));
            _home = Section(layout);
            _all = Add(_home, "Vault.EnableAll", SyncAllAsync);
            _openIssues = Add(_home, "Vault.NeedsAttention", t => OpenPage(Page.Issues,t));
            _openBackup = Add(_home, "Vault.OpenBackup", t => OpenPage(Page.Backup,t));
            _openRestore = Add(_home, "Vault.OpenRestore", t => OpenPage(Page.Restore,t));
            _openSecurity = Add(_home, "Vault.OpenSecurity", t => OpenPage(Page.Security,t));

            _pinPanel = Section(layout);
            _pin = PasswordBox(_pinPanel,"Vault.SyncPin",out _);
            _repeat = PasswordBox(_pinPanel,"Vault.RepeatPin",out _repeatLabel);
            _applyPin = Add(_pinPanel,"Vault.Done",ApplyPinAsync);
            _unlock = Section(layout);
            Add(_unlock,"Vault.OtherComputer",t => {
                _feedback = UiLocalization.Text("Vault.ApprovalHint");
                return Task.CompletedTask;
            });
            Add(_unlock,"Vault.Delete",ResetAsync);

            _backup = Section(layout);
            _local = List(_backup, string.Format(UiLocalization.Text("Vault.Local"), targetName));
            _automatic = Check(_backup, "Vault.Automatic");
            _upload = Add(_backup, "Vault.Upload", UploadAsync);
            _pause = Add(_backup, "Vault.Pause", t =>
            {
                var selected = (Option<OfficialVault.LocalEntry>)_local.SelectedItem;
                _vault.Pause(_target, selected.Value);
                selected.Automatic = false;
                _automatic.Checked = false;
                _feedback = UiLocalization.Text("Vault.Paused");
                return Task.CompletedTask;
            });
            _downloads = Section(layout);
            _remote = List(_downloads, string.Format(UiLocalization.Text("Vault.Remote"), targetName));
            _restoreAutomatic = Check(_downloads, "Vault.Automatic");
            _restore = Add(_downloads, "Vault.Restore", RestoreAsync);
            _remove = Add(_downloads, "Vault.Remove", async t =>
            {
                var item = (Option<OfficialVault.Entry>)_remote.SelectedItem;
                if (!Confirm(UiLocalization.Text("Vault.ConfirmRemove") + Environment.NewLine + item)) return;
                await _vault.RemoveAsync(item.Value, t);
                await RefreshAfterActionAsync(UiLocalization.Text("Vault.BackupRemoved"), t);
            });

            _removeEverywhere = Add(_downloads, "Vault.RemoveEverywhere", async t =>
            {
                var item = (Option<OfficialVault.Entry>)_remote.SelectedItem;
                if (!Confirm(string.Format(UiLocalization.Text("Vault.ConfirmEverywhere"), item))) return;
                await _vault.RemoveAsync(item.Value, t, everywhere: true);
                var result = UiLocalization.Text("Vault.RemovalRequested");
                if (await SyncAfterActionAsync(result, t)) await RefreshAfterActionAsync(result, t);
            });

            _issues = Section(layout);
            _issueList = List(_issues, UiLocalization.Text("Vault.NeedsAttention"));
            _keepLocal = Add(_issues, "Vault.UseLocal", t => ResolveIssueAsync(true,t));
            _useCloud = Add(_issues, "Vault.UseCloud", t => ResolveIssueAsync(false,t));
            _issueList.SelectedIndexChanged += (s,e) => UpdateActions();

            _security = Section(layout);
            _manageLocal = Add(_security, "Vault.OpenBackup", t => OpenPage(Page.Backup,t));
            _manageCloud = Add(_security, "Vault.OpenRestore", t => OpenPage(Page.Restore,t));
            _devices = List(_security, UiLocalization.Text("Vault.Computers"));
            _approve = Add(_security, "Vault.Approve", t => ChangeTrustAsync(true, t));
            _revoke = Add(_security, "Vault.Revoke", t => ChangeTrustAsync(false, t));
            _changePin = Add(_security, "Vault.ChangePin", t => OpenPage(Page.Change,t));
            _selectedOnly = Add(_security, "Vault.SelectedOnly", async t =>
            {
                _vault.UseSelectedMode();
                await RefreshAfterActionAsync(UiLocalization.Text("Vault.SelectedMode"), t, goHome: true);
            });
            _pauseTarget = Add(_security, "Vault.Stop", t =>
            {
                _vault.SetSelectedSync(false);
                _feedback = UiLocalization.Text("Vault.PausedTarget");
                return Task.CompletedTask;
            });
            Add(_security,"Vault.Delete",ResetAsync);
            _back = Add(layout, "Vault.Back", t => OpenPage(_page == Page.Change || _vault.AllEnabled && (_page == Page.Backup || _page == Page.Restore) ? Page.Security : Page.Home, t));
            _refresh = Add(layout, "Vault.Refresh", RefreshVault);

            _local.SelectedIndexChanged += (s, e) =>
            {
                _automatic.Checked = (_local.SelectedItem as Option<OfficialVault.LocalEntry>)?.Automatic == true;
                UpdateActions();
            };
            _remote.SelectedIndexChanged += (s, e) => { _restoreAutomatic.Checked = false; UpdateActions(); };
            _devices.SelectedIndexChanged += (s, e) => UpdateActions();
            UpdateView();
            Shown += async (s, e) => await Run(RefreshVault);
            FormClosing += (s, e) =>
            {
                if (!_busy) return;
                e.Cancel = true;
                _closing = true;
                _lifetime.Cancel();
            };
            FormClosed += (s, e) => _lifetime.Dispose();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape && _back?.Visible == true)
            {
                if (_back.Enabled) _back.PerformClick();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private static FlowLayoutPanel Section(FlowLayoutPanel parent)
        {
            var section = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown, WrapContents = false,
                TabIndex = parent.Controls.Count, TabStop = false
            };
            parent.Controls.Add(section);
            return section;
        }

        private static ComboBox List(FlowLayoutPanel parent, string label)
        {
            parent.Controls.Add(new Label { Text = label, AutoSize = true, TabStop = false });
            var box = new ThemedComboBox
            {
                AccessibleName = label, Width = 400, TabIndex = parent.Controls.Count,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            parent.Controls.Add(box);
            return box;
        }

        private static CheckBox Check(FlowLayoutPanel parent, string key)
        {
            var box = new ThemedCheckBox { Text = UiLocalization.Text(key), AutoSize = true, TabIndex = parent.Controls.Count };
            parent.Controls.Add(box);
            return box;
        }

        private Button Add(FlowLayoutPanel parent, string key, Func<CancellationToken, Task> action)
        {
            var button = UiControlFactory.CreateListActionButton(UiLocalization.Text(key), UiLocalization.Text(key), parent.Controls.Count);
            button.Tag = key;
            button.Click += async (s, e) => await Run(action);
            parent.Controls.Add(button);
            return button;
        }

        private void UpdateView()
        {
            var exists = _known && _vault.Current != null;
            var trusted = exists && _vault.Trusted;
            _setup.Visible = _known && !exists && _page != Page.Setup;
            _home.Visible = trusted && _page == Page.Home;
            bool unlocking = exists && !trusted;
            _pinPanel.Visible = _known && (unlocking || _page == Page.Setup || _page == Page.Change);
            _repeatLabel.Visible = _repeat.Visible = !unlocking;
            _applyPin.Text = _applyPin.AccessibleName = UiLocalization.Text(unlocking ? "Vault.Recover" : "Vault.Done");
            AcceptButton = _pinPanel.Visible && !_busy ? _applyPin : null;
            _unlock.Visible = unlocking;
            _backup.Visible = trusted && _page == Page.Backup;
            _downloads.Visible = trusted && _page == Page.Restore;
            _security.Visible = trusted && _page == Page.Security;
            _issues.Visible = trusted && _page == Page.Issues;
            var allEnabled = trusted && _vault.AllEnabled;
            _all.Text = _all.AccessibleName = allEnabled ? UiLocalization.Text("Vault.SyncNow") : UiLocalization.Text("Vault.EnableAll");
            _all.Enabled = trusted && !_vault.ReadOnly;
            _openIssues.Visible = allEnabled && _report?.Issues.Count > 0;
            _openBackup.Visible = _openRestore.Visible = !allEnabled;
            _manageLocal.Visible = _manageCloud.Visible = allEnabled;
            _selectedOnly.Visible = allEnabled;
            _pauseTarget.Visible = _vault.SyncEnabled;
            _back.Visible = _known && _page != Page.Home && !unlocking;
            _back.Enabled = !_busy;
            foreach (var section in new[] { _setup, _home, _pinPanel, _unlock, _backup, _downloads, _security, _issues })
                section.Enabled = !_busy;
            _refresh.Visible = !_known || unlocking || _page == Page.Security || _page == Page.Restore;
            _refresh.Enabled = !_busy;
            UpdateActions();
        }

        private void UpdateActions()
        {
            var local = _local.SelectedItem as Option<OfficialVault.LocalEntry>;
            var remote = _remote.SelectedItem as Option<OfficialVault.Entry>;
            var device = _devices.SelectedItem as Option<OfficialCloudClient.Device>;
            bool writable = _vault.Trusted && !_vault.ReadOnly;
            _automatic.Visible = local != null && !_vault.AllEnabled;
            _upload.Enabled = local != null && writable;
            _pause.Visible = local?.Automatic == true && !_vault.AllEnabled;
            _restoreAutomatic.Visible = remote?.IsApiKey == true && !_vault.AllEnabled;
            _restore.Enabled = remote?.IsApiKey == true;
            _remove.Enabled = remote != null && writable;
            _removeEverywhere.Visible = _vault.AllEnabled && _vault.Current.SupportsRemoveEverywhere && remote?.IsApiKey == true;
            _removeEverywhere.Enabled = writable;
            var issue = (_issueList.SelectedItem as Option<OfficialVault.SyncIssue>)?.Value;
            _useCloud.Enabled = writable && issue?.CanChoose == true;
            _keepLocal.Enabled = writable && (_useCloud.Enabled || issue?.Reason == "deletedEdited");
            _keepLocal.Text = _keepLocal.AccessibleName = UiLocalization.Text(issue?.Reason == "deletedEdited" ? "Vault.OnlyLocal" : "Vault.UseLocal");
            _approve.Enabled = device != null && !device.IsTrusted && writable;
            _revoke.Enabled = device != null && device.IsTrusted;
        }

        private Control FirstAction()
        {
            if (_create.CanSelect) return _create;
            if (_pin.CanSelect) return _pin;
            if (_all.CanSelect) return _all;
            if (_issues.Visible && _issueList.CanSelect) return _issueList;
            if (_openBackup.CanSelect) return _openBackup;
            if (_security.Visible && _manageLocal.CanSelect) return _manageLocal;
            if (_backup.Visible && _local.CanSelect) return _local;
            if (_downloads.Visible && _remote.CanSelect) return _remote;
            if (_security.Visible) return _changePin;
            return _refresh;
        }

        private async Task Run(Func<CancellationToken, Task> action)
        {
            if (_busy || _closing) return;
            _feedback = null;
            var previous = ActiveControl;
            var previousPage = _page;
            bool opening = !_known;
            _busy = true;
            _status.Select();
            UpdateView();
            bool acquired = false;
            try
            {
                if (_syncGate != null)
                {
                    await _syncGate.WaitAsync(_lifetime.Token);
                    acquired = true;
                }
                await action(_lifetime.Token);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (CloudRequestException e)
            {
                var code = e.Code ?? "";
                var suffix = code.Split('_').Last();
                if (code.StartsWith("sync_wrong_",StringComparison.Ordinal) || code.StartsWith("sync_wait_",StringComparison.Ordinal))
                    ShowPinError(string.Format(UiLocalization.Text(code.StartsWith("sync_wait_",StringComparison.Ordinal) ? "Vault.PinWait" : "Vault.PinWrong"), suffix));
                else if (code == "vault_scope_changed") _feedback = UiLocalization.Text("Vault.TargetChanged");
                else if (code == "sync_locked") ShowPinError(UiLocalization.Text("Vault.PinLocked"));
                else if (code == "membership_required") _feedback = OfficialCloudForm.ErrorText(e);
                else if ((_page == Page.Change || _pinPanel.Visible) && e.Status == 401) ShowPinError(UiLocalization.Text("Vault.AccountWrong"));
                else _feedback = UiLocalization.Text(e.Status == 409 ? "Vault.Conflict" : e.Status == 401 || e.Status == 403 ? "Vault.Denied" : "Vault.CloudError");
            }
            catch (MyCodex.Application.Interfaces.AuthenticationCenterException e) when (e.Code == "vault_backend_update_required")
            { _feedback = UiLocalization.Text("Vault.BackendUpgrade"); }
            catch (MyCodex.Application.Interfaces.AuthenticationCenterException e) when (e.Code == "runtime_busy" || e.Code == "operation_unknown")
            { _feedback = AuthenticationCenterUiText.Error(e); }
            catch (CryptographicException) { _feedback = UiLocalization.Text("Vault.WrongKey"); }
            catch (Exception) { _feedback = UiLocalization.Text("Vault.LocalError"); }
            finally
            {
                if (acquired) _syncGate.Release();
                _busy = false;
                if (_closing)
                    BeginInvoke(new Action(() => { DialogResult = DialogResult.Cancel; Close(); }));
                else
                {
                    bool restoreFocus = _status.Focused || ActiveControl == null;
                    UpdateView();
                    if (restoreFocus || _focusPin)
                    {
                        var next = !opening && previousPage == _page && previous != _status && previous?.CanSelect == true
                            ? previous : FirstAction();
                        if (_focusPin && _pin.CanSelect) { next = _pin; _focusPin = false; }
                        else if (previousPage != Page.Home && _page == Page.Home && _home.Visible)
                            next = previousPage == Page.Issues ? (_openIssues.CanSelect ? _openIssues : _all) :
                                previousPage == Page.Security ? _openSecurity : previousPage == Page.Restore ? _openRestore :
                                previousPage == Page.Backup ? _openBackup : FirstAction();
                        else if (_page == Page.Security && (previousPage == Page.Backup || previousPage == Page.Restore))
                            next = previousPage == Page.Backup ? _manageLocal : _manageCloud;
                        else if (previous == _remove && _remote.CanSelect) next = _remote;
                        if (!next.CanSelect && _back.CanSelect) next = _back;
                        _dialog.Focus(next);
                        if (next == _pin) _pin.SelectAll();
                    }
                    if (_feedback != null)
                    {
                        _status.Text = _feedback;
                        _dialog.Announce(_feedback);
                    }
                }
            }
        }

        private static TextBox PasswordBox(FlowLayoutPanel panel,string key,out Label label)
        {
            label = new Label { Text=UiLocalization.Text(key),AutoSize=true,TabStop=false };
            panel.Controls.Add(label);
            var box=UiControlFactory.CreateFillTextBox(label.Text,panel.Controls.Count);
            box.Dock=DockStyle.None;
            box.Width=310;
            box.UseSystemPasswordChar=true;
            box.Tag=key;
            panel.Controls.Add(box);
            return box;
        }
        private void ShowPinError(string message)
        {
            _focusPin = true;
            _feedback = message;
        }

        private async Task ResetAsync(CancellationToken token)
        {
            if (!Confirm(UiLocalization.Text("Vault.ConfirmDelete"))) return;
            var password = AccountPassword();
            if (password == null) return;
            await _vault.DeleteAsync(password,token);
            _pin.Clear(); _repeat.Clear();
            _vault.SetSelectedSync(false);
            await RefreshAfterActionAsync(UiLocalization.Text("Vault.Cleared"), token, goHome: true);
        }
        private async Task ApplyPinAsync(CancellationToken token)
        {
            var pin = _pin.Text;
            if (!OfficialVault.ValidPin(pin)) { ShowPinError(UiLocalization.Text("Vault.PinFormat")); return; }
            if (_repeat.Visible && pin != _repeat.Text) { ShowPinError(UiLocalization.Text("Vault.PinMismatch")); return; }
            if (_page == Page.Setup) await _vault.CreateAsync(pin,token);
            else if (_page == Page.Change)
            {
                var password = AccountPassword();
                if (password == null) return;
                await _vault.ChangePinAsync(pin,password,token);
            }
            else
            {
                try { await _vault.RecoverAsync(pin,null,token); }
                catch (CloudRequestException e) when (e.Code == "recent_login_required")
                {
                    var password = AccountPassword();
                    if (password == null) return;
                    await _vault.RecoverAsync(pin,password,token);
                }
            }
            var result = UiLocalization.Text(_page == Page.Change ? "Vault.PinChanged" :
                _page == Page.Setup ? "Vault.Enabled" : "Vault.AccessRestored");
            await RefreshAfterActionAsync(result, token, goHome: true);
        }

        private async Task RefreshAfterActionAsync(string result, CancellationToken token, bool goHome = false)
        {
            try
            {
                if (goHome) await OpenPage(Page.Home, token);
                else await RefreshVault(token);
                _feedback = result;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                _known = false;
                _feedback = result + " " + UiLocalization.Text("Vault.RefreshFailed");
            }
        }

        private Task OpenPage(Page page, CancellationToken token)
        {
            _pin.Clear(); _repeat.Clear();
            _page = page;
            return RefreshVault(token);
        }

        private async Task RefreshVault(CancellationToken token)
        {
            _known = false;
            _status.Text = UiLocalization.Text("Vault.Loading");
            await _vault.RefreshAsync(token);
            _known = true;
            if (!_vault.Trusted)
            {
                if (_vault.Current != null || _page != Page.Setup) _page = Page.Home;
                _status.Text = UiLocalization.Text(_vault.Current == null ? "Vault.Inactive" : "Vault.AwaitTrust");
                return;
            }

            if (_page == Page.Setup) _page = Page.Home;
            _status.Text = _vault.ReadOnly
                ? UiLocalization.Text("Vault.ReadOnlyMember", "Membership has expired. You can restore or clear backups. Renew to upload or resume automatic sync.")
                : UiLocalization.Text("Vault.Ready");
            if (_page == Page.Home || _page == Page.Change || _page == Page.Issues)
            {
                _report = _vault.LastReport();
                if (_vault.AllEnabled && !_vault.ReadOnly) _status.Text = SyncSummary();
                if (_page == Page.Issues) ShowIssues();
                return;
            }
            if (_page == Page.Security)
            {
                var selectedId = (_devices.SelectedItem as Option<OfficialCloudClient.Device>)?.Value.Id;
                _devices.Items.Clear();
                var snapshot = await _vault.SnapshotAsync(token);
                foreach (var d in await _vault.ComputersAsync(token))
                {
                    bool trusted = snapshot.Members.ContainsKey(d.Id);
                    _devices.Items.Add(new Option<OfficialCloudClient.Device>
                    {
                        Value = d, IsTrusted = trusted, Label = d.Name + " · " + (trusted ? UiLocalization.Text("Vault.Trusted") : UiLocalization.Text("Vault.NotTrusted"))
                    });
                }
                SelectItem<OfficialCloudClient.Device>(_devices, d => d.Id == selectedId);
                return;
            }

            var localSelection = (_local.SelectedItem as Option<OfficialVault.LocalEntry>)?.Value;
            var remoteId = (_remote.SelectedItem as Option<OfficialVault.Entry>)?.Value.Id;
            if (_page == Page.Backup) _local.Items.Clear();
            else _remote.Items.Clear();
            var local = await _vault.LocalEntriesAsync(_auth, token);
            _target = local.Target;
            if (_page == Page.Backup)
            {
                foreach (var item in local.Entries)
                {
                    _local.Items.Add(new Option<OfficialVault.LocalEntry>
                    {
                        Value = item, Label = item.ToString(),
                        Automatic = _vault.GetLink(_target, item)?.Automatic == true
                    });
                }
                SelectItem<OfficialVault.LocalEntry>(_local, item => item.Id == localSelection?.Id && item.Type == localSelection?.Type);
                if (_local.Items.Count == 0) _status.Text = UiLocalization.Text("Vault.NoLocal");
                return;
            }
            var snap = await _vault.SnapshotAsync(token);
            foreach (var entry in snap.Entries.Where(e => !e.Deleted))
            {
                var desc = await _vault.InspectAsync(_auth, _target, entry, false, token);
                bool apiKey = Equals(desc["type"], "apiKey");
                _remote.Items.Add(new Option<OfficialVault.Entry>
                {
                    Value = entry, IsApiKey = apiKey, Label = apiKey ? desc["name"] + " (" + desc["kind"] + ")"
                        : string.Format(UiLocalization.Text("Vault.LegacyBackup"), desc["name"])
                });
            }
            SelectItem<OfficialVault.Entry>(_remote, e => e.Id == remoteId);
            if (_remote.Items.Count == 0) _status.Text = UiLocalization.Text("Vault.NoRemote");
        }

        private static void SelectItem<TValue>(ComboBox box, Func<TValue, bool> matches)
        {
            if (box.Items.Count > 0)
                box.SelectedItem = box.Items.Cast<Option<TValue>>().FirstOrDefault(option => matches(option.Value)) ?? box.Items[0];
        }

        private async Task SyncAllAsync(CancellationToken token)
        {
            if (!_vault.AllEnabled)
            {
                if (!Confirm(string.Format(UiLocalization.Text("Vault.ConfirmAll"), _targetName))) return;
                await _vault.EnableAllAsync(_auth, token);
            }
            _report = await _vault.SyncAllAsync(_auth, token);
            _feedback = SyncSummary();
        }

        private string SyncSummary()
        {
            if (_report?.RetryPending == true) return string.Format(UiLocalization.Text("Vault.AllRetry"), _targetName);
            if (string.IsNullOrEmpty(_report?.CompletedUtc)) return string.Format(UiLocalization.Text("Vault.AllWaiting"), _targetName);
            var time = DateTimeOffset.Parse(_report.CompletedUtc, System.Globalization.CultureInfo.InvariantCulture).LocalDateTime;
            return string.Format(UiLocalization.Text("Vault.AllStatus"), _targetName, time,
                _report.Uploaded, _report.Downloaded, _report.Removed, _report.Unchanged, _report.Issues.Count);
        }

        private void ShowIssues()
        {
            _issueList.Items.Clear();
            if (_report == null) return;
            foreach (var issue in _report.Issues)
            {
                string reason;
                switch (issue.Reason)
                {
                    case "conflict": reason = string.Format(UiLocalization.Text("Vault.DifferentCopies"), issue.LocalEndpoint, issue.RemoteEndpoint); break;
                    case "sameName": reason = UiLocalization.Text("Vault.SameName"); break;
                    case "duplicate": reason = UiLocalization.Text("Vault.Duplicate"); break;
                    case "endpoint": reason = UiLocalization.Text("Vault.InvalidEndpoint"); break;
                    case "quota": reason = UiLocalization.Text("Vault.Full"); break;
                    case "inUse": reason = UiLocalization.Text("Vault.InUse"); break;
                    case "deletedEdited": reason = UiLocalization.Text("Vault.RemovedEdited"); break;
                    default: reason = UiLocalization.Text("Vault.ItemRetry"); break;
                }
                _issueList.Items.Add(new Option<OfficialVault.SyncIssue> { Value = issue, Label = issue.Name + " · " + reason });
            }
            if (_issueList.Items.Count > 0) _issueList.SelectedIndex = 0;
        }

        private async Task<bool> SyncAfterActionAsync(string result, CancellationToken token)
        {
            try
            {
                _report = await _vault.SyncAllAsync(_auth, token);
                return true;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                _known = false;
                _feedback = result + " " + UiLocalization.Text("Vault.FollowUpFailed");
                return false;
            }
        }

        private async Task ResolveIssueAsync(bool keepLocal, CancellationToken token)
        {
            var item = (Option<OfficialVault.SyncIssue>)_issueList.SelectedItem;
            if (!Confirm((keepLocal ? _keepLocal.Text : _useCloud.Text) + Environment.NewLine + item)) return;
            await _vault.ResolveAsync(_auth, _report, item.Value, keepLocal, token);
            if (!await SyncAfterActionAsync(UiLocalization.Text("Vault.ConflictResolved"), token)) return;
            if (_report.Issues.Count == 0) await RefreshAfterActionAsync(SyncSummary(), token, goHome: true);
            else
            {
                ShowIssues();
                _feedback = SyncSummary();
            }
        }

        private async Task UploadAsync(CancellationToken token)
        {
            var item = ((Option<OfficialVault.LocalEntry>)_local.SelectedItem).Value;
            bool automatic = _automatic.Checked;
            if (!Confirm(UiLocalization.Text("Vault.ConfirmApiBackup") + Environment.NewLine + item)) return;
            var link = _vault.GetLink(_target, item);
            OfficialVault.Entry conflict = null;
            OfficialVault.Link destination = null;
            if (link != null)
            {
                var snap = await _vault.SnapshotAsync(token);
                var remote = snap.Entries.FirstOrDefault(e => e.Id == link.EntryId);
                if (remote?.Deleted == true)
                {
                    if (!Confirm(string.Format(UiLocalization.Text("Vault.NewCopy"), item.Name))) return;
                    destination = new OfficialVault.Link { EntryId = _vault.ReplacementId(remote.Id) };
                }
                else if (remote != null && remote.Version != link.Version)
                {
                    if (!Confirm(string.Format(UiLocalization.Text("Vault.KeepLocal"), item.Name, link.Version, remote.Version))) return;
                    conflict = remote;
                }
            }
            await _vault.PushAsync(_auth, _target, item, automatic, token, conflict, destination);
            if (automatic) _vault.SetSelectedSync(true);
            await RefreshAfterActionAsync(UiLocalization.Text("Vault.BackedUp"), token);
        }

        private async Task RestoreAsync(CancellationToken token)
        {
            var item = ((Option<OfficialVault.Entry>)_remote.SelectedItem).Value;
            var preview = await _vault.InspectAsync(_auth, _target, item, true, token);
            var name = preview.TryGetValue("name", out var display) ? display : preview["id"];
            var endpoint = preview.TryGetValue("baseUrl", out var url) ? url : "";
            bool exists = preview.TryGetValue("exists", out var found) && Equals(found, true);
            if (!Confirm(UiLocalization.Text(exists ? "Vault.ConfirmReplace" : "Vault.ConfirmRestore") + Environment.NewLine + name + Environment.NewLine + endpoint)) return;
            bool automatic = _restoreAutomatic.Checked && Equals(preview["type"], "apiKey");
            if (_vault.AllEnabled)
                automatic = _vault.GetLink(_target, new OfficialVault.LocalEntry { Type = "apiKey", Id = (string)preview["id"] })?.Automatic == true;
            await _vault.RestoreAsync(_auth, _target, item, preview, automatic, token, _vault.AllEnabled);
            if (automatic) _vault.SetSelectedSync(true);
            await RefreshAfterActionAsync(UiLocalization.Text("Vault.Restored"), token);
        }

        private async Task ChangeTrustAsync(bool approve, CancellationToken token)
        {
            var device = ((Option<OfficialCloudClient.Device>)_devices.SelectedItem).Value;
            if (!Confirm(UiLocalization.Text(approve ? "Vault.ConfirmTrust" : "Vault.ConfirmRevoke") + Environment.NewLine + device.Name + Environment.NewLine + device.Id)) return;
            if (approve) await _vault.TrustAsync(device, token);
            else await _vault.RevokeAsync(device, token);
            await RefreshAfterActionAsync(UiLocalization.Text(approve ? "Vault.PermissionGranted" : "Vault.PermissionRevoked"), token);
        }

        private bool Confirm(string text) => !_closing && MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private string AccountPassword()
        {
            using (var dlg = new Form { Text=UiLocalization.Text("Vault.VerifyAccount"),StartPosition=FormStartPosition.CenterParent,
                MinimumSize=new Size(420,230),Size=new Size(480,260) })
            {
                UiTheme.ApplyForm(dlg);
                var panel=new FlowLayoutPanel { FlowDirection=FlowDirection.TopDown,WrapContents=false };
                panel.Dock=DockStyle.Fill;
                panel.Padding=new Padding(12);
                dlg.Controls.Add(panel);
                var password=PasswordBox(panel,"Vault.AccountPassword",out _);
                var ok=UiControlFactory.CreateListActionButton(UiLocalization.Text("Common.OK", "&OK"), UiLocalization.Text("Common.Accessible.OK", "OK"), 2);
                ok.DialogResult=DialogResult.OK; ok.Enabled=false;
                password.TextChanged+=(s,e)=>ok.Enabled=password.Text.Length>0;
                var cancel=UiControlFactory.CreateListActionButton(UiLocalization.Text("Common.Cancel", "&Cancel"), UiLocalization.Text("Common.Accessible.Cancel", "Cancel"), 3);
                cancel.DialogResult=DialogResult.Cancel;
                panel.Controls.Add(ok);panel.Controls.Add(cancel);
                dlg.AcceptButton=ok;dlg.CancelButton=cancel;
                dlg.Shown+=(s,e)=>password.Select();
                return dlg.ShowDialog(this)==DialogResult.OK ? password.Text : null;
            }
        }
    }
}
