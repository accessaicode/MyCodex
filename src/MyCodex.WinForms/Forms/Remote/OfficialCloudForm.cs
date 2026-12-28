using System;
using System.Collections.Generic;
using System.Drawing;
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
    internal sealed class OfficialCloudForm : Form
    {
        private readonly OfficialRelayHost _host;
        private readonly CloudFeedback _dialog;
        private string _feedback;
        private bool _sendingCode;
        private readonly TextBox _email, _password, _code, _summary;
        private readonly Label _summaryLabel, _deliveryLabel;
        private readonly ComboBox _delivery;
        private readonly Button _devices, _security;
        private readonly bool _finishAfterSignIn;
        private bool _loadingAccount;
        private int _summaryRequest;
        private bool ChangingPassword => _page == "reset" && SignedIn;
        private bool SingleDelivery => ChangingPassword && _delivery.Items.Count == 1;
        private bool NeedsCode => Binding || _page == "register" || _page == "reset";
        private string Address => ChangingPassword
            ? (_delivery.SelectedIndex == 0 && !string.IsNullOrEmpty(_info?.Email) ? _info.Email : _info?.Phone) ?? ""
            : _email.Text.Trim();
        private readonly Label _emailLabel, _passwordLabel, _codeLabel;
        private readonly Button _register, _recover, _back, _contacts, _emailAction, _phoneAction;
        private OfficialCloudClient.AccountInfo _info;
        private bool Binding => _page == "bindEmail" || _page == "bindPhone";
        private bool Unbinding => _page == "unbindEmail" || _page == "unbindPhone";
        private string _page = "login";

        private readonly Button _request, _login, _membership, _vault, _logout, _delete, _managePassword;
        private readonly Label _status;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer _resendTimer = new System.Windows.Forms.Timer { Interval = 250 };
        private bool _busy;
        private OfficialCloudClient.Session _displayedSession;
        private bool SignedIn => _displayedSession != null;

        public OfficialCloudForm(OfficialRelayHost host, Action<IWin32Window> openVault, IScreenReaderService reader = null, bool finishAfterSignIn = false,
            PhoneWakeStartup phoneWake = null)
        {
            _host = host;
            _finishAfterSignIn = finishAfterSignIn;
            _dialog = new CloudFeedback(this, reader);
            _displayedSession = host.Cloud.ReadSession();
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(440, 360);
            Size = new Size(520, 450);
            UiTheme.ApplyForm(this);
            var layout = new TableLayoutPanel {Dock=DockStyle.Fill, ColumnCount=2, Padding=new Padding(16), AutoScroll=true};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            Controls.Add(layout);

            _emailLabel = UiControlFactory.CreateMutedLabel(UiLocalization.Text("Cloud.Email", "Email"));
            _passwordLabel = UiControlFactory.CreateMutedLabel(UiLocalization.Text("Cloud.LoginPassword", "Password"));
            _codeLabel = UiControlFactory.CreateMutedLabel(UiLocalization.Text("Cloud.Code","Six-digit verification code"));
            _email = UiControlFactory.CreateFillTextBox(_emailLabel.Text,0);
            _password = UiControlFactory.CreateFillTextBox(_passwordLabel.Text,3);
            _password.UseSystemPasswordChar = true;
            _code = UiControlFactory.CreateFillTextBox(_codeLabel.Text,2);
            _code.MaxLength = 6;
            _code.UseSystemPasswordChar = true;
            _summaryLabel = UiControlFactory.CreateFillAutoSizeLabel(UiLocalization.Text("Cloud.AccountInfo"));
            _summary = new TextBox
            {
                AccessibleName = _summaryLabel.Text, Dock = DockStyle.Fill, Multiline = true,
                ReadOnly = true, ScrollBars = ScrollBars.Vertical, MinimumSize = new Size(0, 82), TabIndex = 0
            };
            UiTheme.ApplyTextBox(_summary, false, false);
            _deliveryLabel = UiControlFactory.CreateMutedLabel(UiLocalization.Text("Cloud.VerificationContact"));
            _delivery = UiControlFactory.CreateDropDownList(_deliveryLabel.Text, 0, DockStyle.Fill);
            _delivery.SelectedIndexChanged += (s, e) =>
            {
                _email.Text = _delivery.SelectedItem as string ?? "";
                _code.Clear();
                UpdateRequestButton();
            };
            _request = ButtonFor("Cloud.RequestCode", 1, RequestCodeAsync);
            _login = ButtonFor("Cloud.SignIn",4,SubmitAsync);
            _register = ButtonFor("Cloud.Register",5,() => ShowPage("register"));
            _recover = ButtonFor("Cloud.Reset",6,() => ShowPage("reset"));
            _back = ButtonFor("Cloud.Back", 18, GoBack);
            _membership = ButtonFor("Membership.View", 7, OpenMembershipAsync);
            _devices = ButtonFor("Cloud.DeviceConnections", 8, () =>
            {
                OpenDevices(this, host, _dialog.Reader, phoneWake);
                return Task.FromResult<Control>(_devices);
            });
            _vault = ButtonFor("Vault.Title", 9, () => { openVault(this); return Task.FromResult<Control>(_vault); });
            _security = ButtonFor("Cloud.Security", 10, () => ShowPage("security", _contacts));
            _logout = ButtonFor("Cloud.SignOut", 11, async () =>
            {
                await host.Cloud.SignOutAsync(_displayedSession, _lifetime.Token);
                _feedback = UiLocalization.Text("Cloud.SignedOut");
                return await ShowCurrentAccount();
            });
            _contacts = ButtonFor("Cloud.Contacts", 12, ShowContacts);
            _managePassword = ButtonFor("Cloud.ManagePassword", 13, async () =>
            {
                _info = await FetchAccountAsync();
                _delivery.Items.Clear();
                if (!string.IsNullOrEmpty(_info.Email)) _delivery.Items.Add(MaskedContact(_info.Email));
                if (!string.IsNullOrEmpty(_info.Phone)) _delivery.Items.Add(MaskedContact(_info.Phone));
                _email.Clear();
                if (_delivery.Items.Count > 0) _delivery.SelectedIndex = 0;
                var first = _delivery.Items.Count > 1 ? (Control)_delivery : _request;
                return await ShowPage("reset", first);
            });
            _delete = ButtonFor("Cloud.DeleteAccount", 14, () => ConfirmDeletionAsync(session => MessageBox.Show(this,
                string.Format(UiLocalization.Text("Cloud.ConfirmDeletion"), MaskedContact(!string.IsNullOrEmpty(_info?.Email) ? _info.Email : !string.IsNullOrEmpty(_info?.Phone) ? _info.Phone : session.Email)), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes));
            _emailAction = ButtonFor("Cloud.BindEmail", 15, () => OpenContact(false));
            _phoneAction = ButtonFor("Cloud.BindPhone", 16, () => OpenContact(true));
            _emailAction.Dock = _phoneAction.Dock = DockStyle.Top;
            layout.Controls.Add(_summaryLabel, 0, 0);
            layout.SetColumnSpan(_summaryLabel, 2);
            layout.Controls.Add(_summary, 0, 1);
            layout.SetColumnSpan(_summary, 2);
            layout.Controls.Add(_emailLabel, 0, 2);
            layout.Controls.Add(_deliveryLabel, 0, 3);
            layout.Controls.Add(_passwordLabel, 0, 6);
            layout.Controls.Add(_codeLabel, 0, 5);
            int row = 2;
            foreach (Control c in new Control[] { _email, _delivery, _request, _code, _password, _login, _register, _recover,
                _membership, _devices, _vault, _security, _logout, _contacts, _managePassword, _delete, _emailAction, _phoneAction, _back })
                layout.Controls.Add(c, 1, row++);
            foreach (var label in new[] { _emailLabel, _deliveryLabel, _passwordLabel, _codeLabel })
            {
                label.AutoSize = true;
                label.MaximumSize = new Size(UiTheme.Scale(185), 0);
            }
            _status = UiControlFactory.CreateFillAutoSizeLabel("");
            layout.Controls.Add(_status, 0, row);
            layout.SetColumnSpan(_status, 2);
            _resendTimer.Tick += (s,e) => UpdateRequestButton();
            _email.TextChanged += (s,e) => { _code.Clear(); _status.Text = ""; UpdateRequestButton(); };
            _page = SignedIn ? "account" : "login";
            UpdateControls();
            Shown += async (s,e) => { ActiveControl = _page=="account" ? (Control)_summary : _email; ActiveControl.Focus(); await RefreshAccountSummaryAsync(); };
            FormClosed += (s,e) => _lifetime.Cancel();
            Disposed += (s,e) => _resendTimer.Dispose();
        }

        internal static void OpenDevices(IWin32Window owner, OfficialRelayHost host, IScreenReaderService reader = null, PhoneWakeStartup phoneWake = null)
        {
            if (host.Cloud.ReadSession() == null)
            {
                using (var login = new OfficialCloudForm(host, null, reader, finishAfterSignIn: true))
                {
                    if (!login.SignedIn && login.ShowDialog(owner) != DialogResult.OK) return;
                }
            }
            using (var devices = new ComputerPairingForm(host.Cloud, reader, phoneWake)) devices.ShowDialog(owner);
        }

        private async Task<Control> ConfirmDeletionAsync(Func<OfficialCloudClient.Session, bool> confirm)
        {
            var session = _displayedSession;
            _host.Cloud.RequireCurrentSession(session);
            if (!confirm(session)) return _delete;
            await _host.Cloud.DeleteAccountAsync(session, _lifetime.Token);
            _feedback = UiLocalization.Text("Cloud.AccountDeleted");
            return await ShowCurrentAccount();
        }

        private async Task<Control> OpenMembershipAsync()
        {
            _host.Cloud.RequireCurrentSession(_displayedSession);
            using (var dlg = new MembershipCheckoutForm(_host.Cloud, _displayedSession, _dialog.Reader))
            {
                dlg.ShowDialog(this);
                _ = RefreshAccountSummaryAsync();
                if (dlg.MembershipActivated)
                {
                    _status.Text = UiLocalization.Text("Membership.Activated");
                    try { await _host.RefreshConfigurationAsync(_lifetime.Token); } catch (Exception) { }
                }
            }
            return _membership;
        }

        private async Task<OfficialCloudClient.AccountInfo> FetchAccountAsync()
        {
            var session = _displayedSession;
            var info = await _host.Cloud.GetAccountAsync(session, _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            _host.Cloud.RequireCurrentSession(session);
            return info;
        }

        private async Task RefreshAccountSummaryAsync()
        {
            var session = _displayedSession;
            var previous = _info;
            var request = ++_summaryRequest;
            if (string.IsNullOrEmpty(session?.AccessToken) || _lifetime.IsCancellationRequested) return;
            _loadingAccount = true;
            if (_page == "account") UpdateControls();
            try
            {
                var info = await FetchAccountAsync();
                if (request == _summaryRequest && _displayedSession == session && _info == previous) _info = info;
            }
            catch (Exception)
            {
                if (request == _summaryRequest && _displayedSession == session && _info == previous) _info = null;
            }
            finally
            {
                if (!_lifetime.IsCancellationRequested && request == _summaryRequest && _displayedSession == session)
                {
                    _loadingAccount = false;
                    if (_page == "account") UpdateControls();
                }
            }
        }

        private async Task<Control> ShowCurrentAccount()
        {
            _info = null;
            _loadingAccount = false;
            _email.Clear();
            _displayedSession = _host.Cloud.ReadSession();
            var next = await ShowPage(SignedIn ? "account" : "login");
            if (SignedIn) _ = RefreshAccountSummaryAsync();
            return next;
        }

        private async Task<Control> ShowContacts()
        {
            _info = await FetchAccountAsync();
            await ShowPage("contacts");
            return string.IsNullOrEmpty(_info.Phone) ? _phoneAction : _emailAction;
        }

        private Task<Control> OpenContact(bool phone)
        {
            var address = phone ? _info.Phone : _info.Email;
            var page = (string.IsNullOrEmpty(address) ? "bind" : "unbind") + (phone ? "Phone" : "Email");
            _email.Text = MaskedContact(address);
            return ShowPage(page);
        }

        private Task<Control> GoBack()
        {
            if (Binding || Unbinding)
                return ShowPage("contacts", _page.EndsWith("Phone", StringComparison.Ordinal) ? _phoneAction : _emailAction);
            if (_page == "contacts" || ChangingPassword)
                return ShowPage("security", ChangingPassword ? _managePassword : _contacts);
            if (_page == "security") return ShowPage("account", _security);
            return ShowPage("login", _page == "register" ? _register : _recover);
        }

        private Task<Control> ShowPage(string page, Control focus = null)
        {
            if (ChangingPassword && page != "reset") _email.Clear();
            _page = page;
            _password.Clear();
            _code.Clear();
            _status.Text = "";
            return Task.FromResult(focus ?? (page == "account" ? _summary : Unbinding ? _password : _email));
        }

        private static string MaskedContact(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            int at = value.IndexOf('@');
            if (at > 0) return value.Substring(0, 1) + "***" + value.Substring(at);
            if (value.Length < 8) return "***";
            return value.Substring(0, value.Length - 8) + "****" + value.Substring(value.Length - 4);
        }

        private Control ContactFocus => ChangingPassword ? (SingleDelivery ? (Control)_request : _delivery) : _email;

        private Control Reject(Control field, string message)
        {
            _feedback = message;
            if (field is TextBox box) box.SelectAll();
            return field;
        }

        private bool ValidContact()
        {
            if (Unbinding) return true;
            var address = Address;
            bool email = address.Contains("@");
            if (Binding && email != (_page == "bindEmail")) return false;
            if (!email)
                return System.Text.RegularExpressions.Regex.IsMatch(address, @"^(?:\+86|0086|86)?1[3-9][0-9]{9}$");
            if (address.Length > 254) return false;
            try { return new System.Net.Mail.MailAddress(address).Address == address; }
            catch (FormatException) { return false; }
        }

        private async Task<Control> RequestCodeAsync()
        {
            if (!ValidContact()) return Reject(ContactFocus, UiLocalization.Text("Cloud.InvalidContact"));
            _sendingCode = true;
            UpdateRequestButton();
            await _host.Cloud.RequestCodeAsync(Address, _lifetime.Token, _page, _displayedSession);
            _lifetime.Token.ThrowIfCancellationRequested();
            if (SignedIn) _host.Cloud.RequireCurrentSession(_displayedSession);
            _code.Clear();
            _feedback = UiLocalization.Text("Cloud.CodeSent");
            return _code;
        }

        private async Task<Control> SubmitAsync()
        {
            if (!ValidContact()) return Reject(ContactFocus, UiLocalization.Text("Cloud.InvalidContact"));
            var address = Address;
            var proof = NeedsCode ? _host.Cloud.GetSentCode(address, _page, Binding ? _displayedSession : null) : null;
            if (NeedsCode)
            {
                if (proof == null)
                {
                    int seconds = _host.Cloud.ResendSeconds(address);
                    if (seconds > 0)
                        return Reject(ContactFocus, string.Format(UiLocalization.Text("Cloud.WaitForCode"), seconds));
                    return Reject(_request, UiLocalization.Text("Cloud.NeedCode"));
                }
                if (!System.Text.RegularExpressions.Regex.IsMatch(_code.Text, @"^[0-9]{6}$"))
                    return Reject(_code, UiLocalization.Text("Cloud.EnterCode"));
            }
            if (_page == "register" || _page == "reset")
            {
                var password = _password.Text;
                // Match Cloud's Unicode code point minimum and UTF-8 byte limit.
                int characters = System.Text.Encoding.UTF32.GetByteCount(password) / 4;
                if (characters < 8)
                    return Reject(_password, UiLocalization.Text("Cloud.PasswordTooShort"));
                if (System.Text.Encoding.UTF8.GetByteCount(password) > 256)
                    return Reject(_password, UiLocalization.Text("Cloud.PasswordLength"));
            }
            else if (_password.TextLength == 0)
                return Reject(_password, UiLocalization.Text("Cloud.EnterPassword"));

            if (Binding || Unbinding)
            {
                var wasPhone = _page.EndsWith("Phone", StringComparison.Ordinal);
                if (Unbinding) address = wasPhone ? _info.Phone : _info.Email;
                await _host.Cloud.ChangeContactAsync(_displayedSession, address, _password.Text, proof?.ChallengeId, _code.Text, _lifetime.Token);
                _lifetime.Token.ThrowIfCancellationRequested();
                var result = UiLocalization.Text(Binding ? "Cloud.Bound" : "Cloud.Unbound");
                _password.Clear();
                _code.Clear();
                Control next;
                try { next = await ShowContacts(); }
                catch (Exception) when (!_lifetime.IsCancellationRequested)
                {
                    // The mutation is complete. Never ask the user to resubmit a consumed code.
                    _host.Cloud.RequireCurrentSession(_displayedSession);
                    _feedback = result + " " + UiLocalization.Text("Cloud.ContactRefreshFailed");
                    return await ShowPage("security", _contacts);
                }
                _feedback = result;
                return !string.IsNullOrEmpty(_info.Phone) && !string.IsNullOrEmpty(_info.Email)
                    ? (wasPhone ? _phoneAction : _emailAction) : next;
            }

            var challenge = proof?.ChallengeId ?? await _host.Cloud.RequestCodeAsync(address, _lifetime.Token, "login");
            await _host.Cloud.LoginAsync(challenge, _code.Text, _lifetime.Token, _password.Text, address);
            _lifetime.Token.ThrowIfCancellationRequested();
            _feedback = UiLocalization.Text(_page == "register" ? "Cloud.Registered" :
                _page == "reset" ? "Cloud.PasswordChanged" : "Cloud.SignedIn");
            if (_finishAfterSignIn)
            {
                DialogResult = DialogResult.OK;
                return null;
            }
            return await ShowCurrentAccount();
        }

        private Control FailureFocus(Exception ex, Control button)
        {
            if (!(ex is CloudRequestException error)) return button;
            switch (error.Code)
            {
                case "invalid_contact":
                case "contact_in_use":
                case "contact_already_bound":
                case "account_exists":
                case "not_found": return ContactFocus;
                case "incorrect_password":
                case "invalid_password": return _password;
                case "invalid_code": return _code;
            }
            if (error.Status == 401 && button == _login)
            {
                if (_page == "login") return _password;
                if (_page == "register" || _page == "reset") return _code;
            }
            return button;
        }

        private Button ButtonFor(string key, int index, Func<Task<Control>> action)
        {
            var label = UiLocalization.Text(key);
            var button = UiControlFactory.CreateRaisedActionButton(label, label, index, 190);
            button.Click += async (s, e) =>
            {
                if (_busy) return;
                _busy = true;
                _feedback = null;
                _status.Text = "";
                Control focus = button;
                try
                {
                    UpdateControls();
                    if (SignedIn) _host.Cloud.RequireCurrentSession(_displayedSession);
                    focus = await action();
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (!IsDisposed && !_lifetime.IsCancellationRequested)
                    {
                        if (ex is CloudRequestException error && error.Code == "session_changed")
                            focus = await ShowCurrentAccount();
                        else
                            focus = FailureFocus(ex, button);
                        var message = ErrorText(ex, _page);
                        if (button == _request && focus == _request)
                            message = string.Format(UiLocalization.Text("Cloud.CodeSendFailed"), message);
                        Reject(focus, message);
                    }
                }
                finally
                {
                    _busy = _sendingCode = false;
                    if (!IsDisposed && !_lifetime.IsCancellationRequested)
                    {
                        UpdateControls();
                        if (focus == _request && !_request.Enabled) focus = _code;
                        _dialog.Focus(focus);
                        if (_feedback != null)
                        {
                            _status.Text = _page == "contacts" ? (_feedback + " " + _status.Text).TrimEnd() : _feedback;
                            _dialog.Announce(_feedback);
                        }
                    }
                }
            };
            return button;
        }

        internal static string ErrorText(Exception e, string page = null)
        {
            var cloud=e as CloudRequestException;
            if (cloud != null) {
                switch (cloud.Code) {
                    case "last_contact": return UiLocalization.Text("Cloud.KeepOne");
                    case "incorrect_password": return UiLocalization.Text("Cloud.WrongPassword");
                    case "invalid_contact": return UiLocalization.Text("Cloud.InvalidContact");
                    case "contact_in_use": case "contact_already_bound": return UiLocalization.Text("Cloud.ContactInUse");
                    case "invalid_code": return UiLocalization.Text("Cloud.InvalidCode");
                    case "rate_limited": return UiLocalization.Text("Cloud.TooFrequent");
                    case "email_unavailable": return UiLocalization.Text("Cloud.EmailFailed");
                    case "sms_unavailable": return UiLocalization.Text("Cloud.SmsFailed");
                    case "membership_required": return UiLocalization.Text("Cloud.MembershipRequired", "This feature requires membership. Open Account and Cloud Services to subscribe or renew.");
                    case "trial_payment_pending": return UiLocalization.Text("Membership.TrialPaymentPending");
                    case "trial_already_used": return UiLocalization.Text("Membership.TrialAlreadyUsed", "This account or bound contact has already used the 1-yuan trial.");
                    case "terms_required": return UiLocalization.Text("Membership.TermsRequired", "Please confirm the non-refundable digital service terms before paying.");
                    case "payment_unavailable": return UiLocalization.Text("Membership.PaymentUnavailable", "Online payment is currently unavailable.");
                    case "payment_method_unavailable": return UiLocalization.Text("Membership.MethodUnavailable", "This payment method is not enabled yet.");
                    case "payment_gateway_error": return UiLocalization.Text("Membership.OrderCreationFailed", "Could not create payment order. Please try again shortly.");
                }
            }
            if(cloud?.Code=="account_exists")return UiLocalization.Text("Cloud.AccountExists","This email is already registered.");
            if (cloud?.Code == "invalid_password") return UiLocalization.Text("Cloud.PasswordLength");
            if (cloud?.Code == "session_changed") return UiLocalization.Text("Cloud.SessionChanged", "The signed-in account changed. Review the current account and try again.");
            if(cloud?.Code=="recent_login_required")return UiLocalization.Text("Cloud.FreshLogin");
            if (cloud?.Status == 401)
            {
                if (page == "login") return UiLocalization.Text("Cloud.InvalidLogin", "Check your email or mobile number and login password.");
                if (page == "register" || page == "reset") return UiLocalization.Text("Cloud.InvalidCode", "The email code is incorrect or expired. Request a new code.");
                return UiLocalization.Text("Cloud.LoginAgain", "Sign in again with your email and password.");
            }
            if (cloud?.Code == "not_found" && page == "reset") return UiLocalization.Text("Cloud.NoAccount", "This email has no account. Choose Register to create one.");
            return UiLocalization.Text("Cloud.Failed","Could not complete the cloud request.")+(cloud==null?"":" (HTTP "+cloud.Status+")");
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
            if (_back.Visible)
            {
                if (!_busy) _back.PerformClick();
                return true;
            }
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        private void UpdateRequestButton()
        {
            var seconds = NeedsCode ? _host.Cloud.ResendSeconds(Address) : 0;
            var sent = NeedsCode ? _host.Cloud.GetSentCode(Address, _page, Binding ? _displayedSession : null) : null;
            var text = _sendingCode ? UiLocalization.Text("Cloud.SendingCode") :
                seconds > 0 ? string.Format(UiLocalization.Text("Cloud.ResendCountdown"), seconds) :
                sent != null ? UiLocalization.Text("Cloud.ResendCode") : UiLocalization.Text("Cloud.RequestCode");
            if (_request.Text != text) _request.Text = _request.AccessibleName = text;
            _request.Enabled = NeedsCode && !_busy && seconds == 0 && !string.IsNullOrWhiteSpace(Address);
            _resendTimer.Enabled = seconds > 0;
        }

        private void UpdateControls()
        {
            var account = _page=="account";
            var security = _page == "security";
            var login = _page=="login";
            var contacts = _page == "contacts";
            var verify = NeedsCode;
            var contactKey = _page.EndsWith("Email", StringComparison.Ordinal)
                ? (Binding ? "Cloud.BindEmail" : "Cloud.UnbindEmail")
                : (Binding ? "Cloud.BindPhone" : "Cloud.UnbindPhone");
            var actionText = UiLocalization.Text(security ? "Cloud.Security" : ChangingPassword ? "Cloud.ManagePassword" : contacts ? "Cloud.Contacts" : Binding || Unbinding ? contactKey :
                login ? "Cloud.SignIn" : _page=="register" ? "Cloud.Register" : "Cloud.Reset");
            Text = account ? UiLocalization.Text("Cloud.AccountServices") : login ? UiLocalization.Text("Cloud.SignInTitle")
                : actionText + " · " + UiLocalization.Text("Cloud.GlobalAccount");
            _summaryLabel.Visible = _summary.Visible = account;
            _deliveryLabel.Visible = _delivery.Visible = ChangingPassword && !SingleDelivery;
            _passwordLabel.Visible = _password.Visible = _login.Visible = !account && !contacts && !security;
            _emailLabel.Visible = _email.Visible = !account && !contacts && !security && (!ChangingPassword || SingleDelivery);
            _email.TabStop = !SingleDelivery && !Unbinding;
            _codeLabel.Visible = _code.Visible = _request.Visible = verify;
            _back.Visible = verify || security || contacts || Unbinding;
            _register.Visible = _recover.Visible = login;
            _membership.Visible = _devices.Visible = _vault.Visible = _security.Visible = _logout.Visible = account;
            _managePassword.Visible = _delete.Visible = _contacts.Visible = security;
            _emailAction.Visible = _phoneAction.Visible = contacts;
            _email.ReadOnly = _page == "reset" && SignedIn || Unbinding;
            _emailLabel.Text = _email.AccessibleName = SingleDelivery ? _deliveryLabel.Text : UiLocalization.Text(Binding || Unbinding ?
                (_page.EndsWith("Email", StringComparison.Ordinal) ? "Cloud.EmailOnly" : "Cloud.Phone") : "Cloud.Email");
            _passwordLabel.Text = _password.AccessibleName = login || Binding || Unbinding ? UiLocalization.Text("Cloud.LoginPassword", "Password") :
                _page == "register" ? UiLocalization.Text("Cloud.Password", "Password (at least eight characters)") :
                UiLocalization.Text("Cloud.NewPassword", "New password (at least eight characters)");
            _login.Text = _login.AccessibleName = _page == "reset" && !SignedIn ? UiLocalization.Text("Cloud.ResetPassword") : actionText;
            if (account)
            {
                UpdateSummary();
                _membership.Text = _membership.AccessibleName = MembershipCheckoutForm.MembershipAction(_info?.Membership);
            }
            foreach (Control c in new Control[]{_email,_delivery,_security,_password,_code,_login,_back,_register,_recover,_membership,_devices,_vault,_logout,_managePassword,_delete,_contacts,_emailAction,_phoneAction})
                c.Enabled = !_busy;
            if (contacts) {
                bool hasEmail = !string.IsNullOrEmpty(_info.Email), hasPhone = !string.IsNullOrEmpty(_info.Phone);
                _emailAction.Text = _emailAction.AccessibleName = hasEmail
                    ? UiLocalization.Text("Cloud.UnbindEmail") + "  " + MaskedContact(_info.Email) : UiLocalization.Text("Cloud.BindEmail");
                _phoneAction.Text = _phoneAction.AccessibleName = hasPhone
                    ? UiLocalization.Text("Cloud.UnbindPhone") + "  " + MaskedContact(_info.Phone) : UiLocalization.Text("Cloud.BindPhone");
                _emailAction.Enabled = !_busy && (!hasEmail || hasPhone);
                _phoneAction.Enabled = !_busy && (!hasPhone || hasEmail);
                _status.Text = !hasPhone ? UiLocalization.Text("Cloud.BindPhoneFirst") :
                    !hasEmail ? UiLocalization.Text("Cloud.BindEmailFirst") : "";
            }
            UpdateRequestButton();
            AcceptButton = _busy || account || security || contacts ? null : _login;
        }

        private void UpdateSummary()
        {
            var lines = new List<string>();
            var saved = _displayedSession?.Email;
            var email = _info == null && saved?.Contains("@") == true ? saved : _info?.Email;
            var phone = _info == null && saved?.Contains("@") == false ? saved : _info?.Phone;
            if (!string.IsNullOrEmpty(email)) lines.Add(UiLocalization.Text("Cloud.EmailOnly") + "  " + MaskedContact(email));
            if (!string.IsNullOrEmpty(phone)) lines.Add(UiLocalization.Text("Cloud.Phone") + "  " + MaskedContact(phone));
            lines.Add(_loadingAccount && _info == null ? UiLocalization.Text("Membership.LoadingStatus") :
                MembershipCheckoutForm.FormatMembershipSummary(_info?.Membership));
            var summary = string.Join(Environment.NewLine, lines);
            if (_summary.Text == summary) return;
            var start = _summary.SelectionStart;
            var length = _summary.SelectionLength;
            _summary.Text = summary;
            _summary.Select(Math.Min(start, summary.Length), length);
        }
    }
}
