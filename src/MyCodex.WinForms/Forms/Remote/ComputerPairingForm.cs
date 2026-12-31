using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.Instances;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ComputerPairingForm : DismissibleDialog
    {
        private readonly ComboBox _phones;
        private readonly Button _action, _remove;
        private readonly TextBox _status;
        private readonly CloudFeedback _dialog;
        private readonly OfficialCloudClient _cloud;
        private readonly CancellationTokenSource _life = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 4000 };
        private readonly PhoneWakeStartup _phoneWake;
        private readonly string _wakeAccountId;
        private readonly CheckBox _phoneWakeCheckBox;
        private bool _busy, _applying, _refreshFailed, _updatingPhoneWake;
        private int _revision;
        private OfficialCloudClient.Session _session;

        public ComputerPairingForm(OfficialCloudClient cloud, IScreenReaderService reader = null, PhoneWakeStartup phoneWake = null)
        {
            _phoneWake = phoneWake;
            if (phoneWake != null) _wakeAccountId = cloud.ReadSession()?.AccountId;
            _dialog = new CloudFeedback(this, reader);
            _cloud = cloud;
            Text = UiLocalization.Text("Cloud.DeviceConnections", "Device Connections");
            MinimumSize = new Size(460, 310);
            StartPosition = FormStartPosition.CenterParent;
            UiTheme.ApplyForm(this);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), AutoScroll = true, ColumnCount = 1 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(layout);

            var title = UiLocalization.Text("Cloud.PeerList", "Phones on this account");
            layout.Controls.Add(UiControlFactory.CreateMutedLabel(title));
            _phones = UiControlFactory.CreateDropDownList(title, 0, DockStyle.Fill);
            _phones.FormattingEnabled = true;
            _phones.Format += (s, e) =>
            {
                if (e.ListItem is OfficialCloudClient.Grant peer)
                    e.Value = peer + " · " + StateText(peer) + " · " + (peer.Online
                        ? UiLocalization.Text("Cloud.PeerOnline", "Online") : UiLocalization.Text("Cloud.PeerOffline", "Offline"));
            };
            _action = UiControlFactory.CreateActionButton(title, title, 1, 200);
            var remove = UiLocalization.Text("Cloud.RemovePair", "Cancel pairing");
            _remove = UiControlFactory.CreateActionButton(remove, remove, 2, 200);
            _status = new TextBox
            {
                ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                BackColor = BackColor, ForeColor = ForeColor, TabIndex = 4,
                AccessibleName = UiLocalization.Text("Cloud.PhoneListStatus", "Phone list status"),
                Text = UiLocalization.Text("Cloud.LoadingPhones", "Loading phones…")
            };
            _status.TextChanged += (s, e) =>
            {
                if (_status.TextLength == 0 && _status.Focused) _phones.Focus();
                _status.Visible = _status.TextLength > 0;
            };
            var wakeText = UiLocalization.Text("Cloud.PhoneWake", "Let phones open MyCodex after it is closed");
            _phoneWakeCheckBox = new ThemedCheckBox
            {
                AutoSize = true, Dock = DockStyle.Top, Text = wakeText, AccessibleName = wakeText, TabIndex = 3,
                Margin = new Padding(0, 6, 0, 6), Visible = phoneWake != null, Checked = phoneWake?.Enabled == true
            };
            UiTheme.ApplyCheckBox(_phoneWakeCheckBox);
            _phoneWakeCheckBox.CheckedChanged += (s, e) => ApplyPhoneWake();
            foreach (var control in new Control[] { _phones, _action, _remove, _phoneWakeCheckBox, _status }) layout.Controls.Add(control);

            _phones.SelectedIndexChanged += (s, e) => UpdateActions();
            _action.Click += async (s, e) => await ApplyAsync(Selected?.State == "incoming" ? "accept" : "invite");
            _remove.Click += async (s, e) => await ApplyAsync("revoke");
            _timer.Tick += async (s, e) => await RefreshAsync();
            Shown += async (s, e) =>
            {
                ActiveControl = _phones;
                _phones.Focus();
                _timer.Start();
                await RefreshAsync();
            };
            FormClosed += (s, e) => { _timer.Dispose(); _life.Cancel(); };
            UpdateActions();
        }

        /// <summary>Asked once per installation, after the first phone is paired. Null leaves the choice as it is.</summary>
        internal static void AskPhoneWakeOnce(IWin32Window owner, OfficialCloudClient cloud, PhoneWakeStartup phoneWake)
        {
            if (phoneWake == null || phoneWake.Enabled != null) return;
            var account = cloud.ReadSession()?.AccountId;
            var allow = MessageBox.Show(owner, UiLocalization.Text("Cloud.PhoneWakeAsk",
                    "Let your paired phones open MyCodex on this computer after it is closed?\n\nA small background process will start when you sign in to Windows. The computer must be on and signed in. You can change this in Device Connections."),
                UiLocalization.Text("Cloud.DeviceConnections", "Device Connections"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            // Another window may have settled it, or signed in to another account, meanwhile.
            if (phoneWake.Enabled == null && account != null) SavePhoneWake(owner, cloud, phoneWake, allow, account);
        }

        private static void SavePhoneWake(IWin32Window owner, OfficialCloudClient cloud, PhoneWakeStartup phoneWake, bool enabled, string accountId)
        {
            try
            {
                if (!cloud.TryForCurrentAccount(accountId, () => phoneWake.SetEnabled(enabled, accountId)) &&
                    owner is ComputerPairingForm devices) devices.Close();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Phone wake setting was not saved ({0}).", ex.GetType().Name);
                MessageBox.Show(owner, UiLocalization.Text("Cloud.PhoneWakeFailed", "This setting could not be saved or started. Try again in Device Connections."),
                    UiLocalization.Text("Cloud.DeviceConnections", "Device Connections"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ApplyPhoneWake()
        {
            if (_updatingPhoneWake) return;
            if (_wakeAccountId == null) { Close(); return; }
            SavePhoneWake(this, _cloud, _phoneWake, _phoneWakeCheckBox.Checked, _wakeAccountId);
            if (!IsDisposed) ShowPhoneWake();
        }

        private void ShowPhoneWake()
        {
            _updatingPhoneWake = true;
            try { _phoneWakeCheckBox.Checked = _phoneWake?.Enabled == true; }
            finally { _updatingPhoneWake = false; }
        }

        private void OfferPhoneWake()
        {
            AskPhoneWakeOnce(this, _cloud, _phoneWake);
            ShowPhoneWake();
        }

        private OfficialCloudClient.Grant Selected => _phones.SelectedItem as OfficialCloudClient.Grant;

        private static string StateText(OfficialCloudClient.Grant p)
        {
            string state;
            switch (p.State)
            {
                case "approved": return UiLocalization.Text("Cloud.Approved", "Approved");
                case "incoming": state = UiLocalization.Text("Cloud.Incoming", "Waiting for your approval"); break;
                case "outgoing": state = UiLocalization.Text("Cloud.Outgoing", "Waiting for the phone"); break;
                case "legacy": return UiLocalization.Text("Cloud.Legacy", "Access to previously approved targets only");
                case "revoked": return UiLocalization.Text("Cloud.Revoked", "Revoked");
                default: return UiLocalization.Text("Cloud.Unpaired", "Not paired");
            }
            return p.HasLegacyAccess ? state + " · " + UiLocalization.Text("Cloud.Legacy", "Access to previously approved targets only") : state;
        }

        private void UpdateActions()
        {
            var p = Selected;
            _action.Enabled = !_applying && p != null && (p.State == "new" || p.State == "revoked" ||
                p.State == "legacy" || p.State == "incoming" || (p.State == "approved" || p.State == "outgoing") && !_cloud.TrustsPeer(_session, p));
            _action.Text = _action.AccessibleName = p?.State == "legacy"
                ? UiLocalization.Text("Cloud.InviteAll", "Invite phone to all shared targets")
                : p?.State == "incoming" && p.HasLegacyAccess ? UiLocalization.Text("Cloud.ApproveAll", "Approve phone for all shared targets")
                : p?.State == "incoming" || p?.State == "approved" ? UiLocalization.Text("Cloud.Approve", "Approve selected phone")
                : UiLocalization.Text("Cloud.Invite", "Invite selected phone");
            _remove.Enabled = !_applying && !string.IsNullOrEmpty(p?.RequestId) && p.State != "revoked";
            _remove.Text = _remove.AccessibleName = p?.HasLegacyAccess == true
                ? UiLocalization.Text("Cloud.RevokeAll", "Remove all access for selected phone")
                : UiLocalization.Text("Cloud.RemovePair", "Cancel pairing");
        }

        private async Task ApplyAsync(string action)
        {
            var selected = Selected;
            if (_applying || selected == null) return;
            var previous = ActiveControl;
            bool applied = false;
            bool checkoutOpened = false;
            _applying = true;
            _revision++;
            UpdateActions();
            try
            {
                var session = _cloud.ReadSession();
                if (session == null || session.AccessToken != _session?.AccessToken) { Close(); return; }
                await _cloud.PairAsync(session, selected, action, _life.Token);
                applied = true;
                _life.Token.ThrowIfCancellationRequested();
                var peers = await _cloud.ListPeersAsync(session, _life.Token);
                _life.Token.ThrowIfCancellationRequested();
                _cloud.RequireCurrentSession(session);
                if (!_phones.DroppedDown) DisplayPeers(session, peers);
                var peer = peers.FirstOrDefault(p => p.Device.Id == selected.Device.Id);
                if (action == "revoke")
                    _status.Text = UiLocalization.Text("Cloud.PairCancelled");
                else if (peer?.State == "approved" && _cloud.TrustsPeer(session, peer))
                    _status.Text = UiLocalization.Text("Cloud.Paired");
                else if (action == "invite" && peer?.State == "outgoing" && _cloud.TrustsPeer(session, peer))
                    _status.Text = UiLocalization.Text("Cloud.Invited");
                else
                    _status.Text = UiLocalization.Text("Cloud.PairChanged");
                _dialog.Announce(_status.Text);
                if (action != "revoke" && peer?.State == "approved" && _cloud.TrustsPeer(session, peer)) OfferPhoneWake();
            }
            catch (OperationCanceledException) when (_life.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!_life.IsCancellationRequested)
                {
                    if (applied)
                    {
                        if (_cloud.ReadSession()?.AccessToken != _session.AccessToken) { Close(); return; }
                        _refreshFailed = true;
                        _status.Text = UiLocalization.Text("Cloud.PairRefreshFailed");
                        _dialog.Announce(_status.Text);
                        return;
                    }
                    if (ex is CloudRequestException invitation && invitation.Code == "invitation_unconfirmed")
                    {
                        _refreshFailed = true;
                        _status.Text = UiLocalization.Text("Cloud.InvitationUnconfirmed");
                        _dialog.Announce(_status.Text);
                        return;
                    }
                    _status.Text = OfficialCloudForm.ErrorText(ex);
                    if (ex is CloudRequestException cre && cre.Code == "membership_required" && _session != null)
                    {
                        if (MessageBox.Show(this, _status.Text + Environment.NewLine + UiLocalization.Text("Membership.PromptOpen", "Open membership options?"),
                            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        {
                            checkoutOpened = true;
                            using (var dlg = new MembershipCheckoutForm(_cloud, _session, _dialog.Reader))
                            {
                                dlg.ShowDialog(this);
                                if (dlg.MembershipActivated) _status.Text = UiLocalization.Text("Membership.Activated");
                            }
                        }
                    }
                    else
                    {
                        _dialog.Announce(_status.Text);
                    }
                }
            }
            finally
            {
                _applying = false;
                if (!_life.IsCancellationRequested)
                {
                    UpdateActions();
                    if (checkoutOpened)
                    {
                        var next = previous?.CanSelect == true ? previous : _phones;
                        _dialog.Focus(next);
                    }
                }
            }
        }

        private async Task RefreshAsync()
        {
            if (_busy || _applying || _phones.DroppedDown) return;
            _busy = true;
            int revision = _revision;
            try
            {
                var session = _cloud.ReadSession();
                if (session == null || _session != null && session.AccessToken != _session.AccessToken) { Close(); return; }
                var peers = await _cloud.ListPeersAsync(session, _life.Token);
                if (!_life.IsCancellationRequested && revision == _revision && !_phones.DroppedDown) DisplayPeers(session, peers);
            }
            catch (OperationCanceledException) when (_life.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!_life.IsCancellationRequested && revision == _revision)
                {
                    _status.Text = OfficialCloudForm.ErrorText(ex);
                    if (_session == null && !_refreshFailed) _dialog.Announce(_status.Text);
                    _refreshFailed = true;
                }
            }
            finally { _busy = false; }
        }

        private void DisplayPeers(OfficialCloudClient.Session session, OfficialCloudClient.Grant[] peers)
        {
            _session = session;
            var selectedId = Selected?.Device.Id;
            bool paired = !_applying && _phones.Items.Cast<OfficialCloudClient.Grant>().Any(old =>
                old.State == "outgoing" && peers.Any(p => p.Device.Id == old.Device.Id &&
                    p.RequestId == old.RequestId && p.State == "approved" && _cloud.TrustsPeer(session, p)));
            bool changed = !_phones.Items.Cast<OfficialCloudClient.Grant>().Select(PeerDetails).SequenceEqual(peers.Select(PeerDetails));
            if (changed)
            {
                _phones.BeginUpdate();
                try
                {
                    _phones.Items.Clear();
                    _phones.Items.AddRange(peers);
                    if (peers.Length > 0) _phones.SelectedIndex = Math.Max(0, Array.FindIndex(peers, x => x.Device.Id == selectedId));
                }
                finally { _phones.EndUpdate(); }
            }
            if (paired)
            {
                _status.Text = UiLocalization.Text("Cloud.Paired");
                _dialog.Announce(_status.Text);
            }
            else if (peers.Length == 0)
                _status.Text = UiLocalization.Text("Cloud.NoPhones", "Sign in on your phone to see it here.");
            else if (changed || _refreshFailed)
                _status.Clear();
            _refreshFailed = false;
            UpdateActions();
            if (paired) OfferPhoneWake();
            else ShowPhoneWake();
        }

        private static object PeerDetails(OfficialCloudClient.Grant p)
        {
            return new { p.Device.Id, p.Device.Name, p.Device.Platform, p.Device.SigningKey, p.Device.AgreementKey,
                p.RequestId, p.State, p.BindingVersion, p.Online, p.HasLegacyAccess };
        }
    }
}
