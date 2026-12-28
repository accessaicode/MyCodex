using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MembershipCheckoutForm : DismissibleDialog
    {
        private static readonly HttpClient ImageHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        private readonly CloudFeedback _dialog;
        private readonly OfficialCloudClient _cloud;
        private readonly OfficialCloudClient.Session _session;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private CancellationTokenSource _pollCts;

        private readonly TableLayoutPanel _planPage;
        private readonly Label _membershipLabel;
        private readonly ComboBox _plansBox;
        private readonly ComboBox _paymentMethod;
        private readonly CheckBox _termsCheck;
        private readonly Button _createOrderButton;
        private readonly TextBox _orderStatus;
        private readonly Panel _scanPage;
        private readonly TextBox _scanStatus;
        private readonly PictureBox _qrPicture;
        private bool[,] _qrModules;

        private OfficialCloudClient.BillingPlansResponse _plansResponse;
        private OfficialCloudClient.BillingOrder _activeOrder;
        private bool _busy;

        public bool MembershipActivated { get; private set; }

        private sealed class PlanOption
        {
            public OfficialCloudClient.BillingPlan Plan { get; set; }
            public override string ToString()
            {
                var name = Plan.Code == "trial_3d" ? UiLocalization.Text("Membership.TrialPlan") :
                    Plan.Code == "pro_yearly" ? UiLocalization.Text("Membership.AnnualPlan") : Plan.Name;
                return string.Format(
                    UiLocalization.Text("Membership.PlanItem", "{0} — ¥{1} ({2} days)"),
                    name, Plan.PriceYuan, Plan.DurationDays);
            }
        }

        public MembershipCheckoutForm(OfficialCloudClient cloud, OfficialCloudClient.Session session, IScreenReaderService reader = null)
        {
            _dialog = new CloudFeedback(this, reader);
            _cloud = cloud;
            _session = session;
            Text = UiLocalization.Text("Membership.Title", "MyCodex Membership");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(500, 560);
            Size = new Size(540, 620);
            UiTheme.ApplyForm(this);

            _planPage = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(16),
                AutoScroll = true
            };
            _planPage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(_planPage);

            _membershipLabel = UiControlFactory.CreateMutedLabel(UiLocalization.Text("Membership.Loading", "Loading membership plans..."));
            _membershipLabel.AutoSize = true;
            _planPage.Controls.Add(_membershipLabel);

            var planTitle = UiLocalization.Text("Membership.ChoosePlan", "Choose a plan");
            _planPage.Controls.Add(UiControlFactory.CreateMutedLabel(planTitle));
            _plansBox = UiControlFactory.CreateDropDownList(planTitle, 0, DockStyle.Fill);
            _planPage.Controls.Add(_plansBox);

            var methodTitle = UiLocalization.Text("Membership.PaymentMethod", "Payment method");
            _planPage.Controls.Add(UiControlFactory.CreateMutedLabel(methodTitle));
            _paymentMethod = UiControlFactory.CreateDropDownList(methodTitle, 1, DockStyle.Fill);
            _paymentMethod.Items.Add(UiLocalization.Text("Membership.WeChatPay", "WeChat Pay"));
            _paymentMethod.Items.Add(UiLocalization.Text("Membership.Alipay", "Alipay"));
            _paymentMethod.SelectedIndex = 0;
            _planPage.Controls.Add(_paymentMethod);

            _termsCheck = new ThemedCheckBox
            {
                AutoSize = true,
                MaximumSize = new Size(480, 0),
                Text = UiLocalization.Text("Membership.NoRefundTerms", "I understand that membership is a virtual digital service and is non-refundable once activated."),
                AccessibleName = UiLocalization.Text("Membership.NoRefundTerms", "I understand that membership is a virtual digital service and is non-refundable once activated."),
                TabIndex = 2,
                Margin = new Padding(0, 10, 0, 10)
            };
            _planPage.Controls.Add(_termsCheck);

            var payText = UiLocalization.Text("Membership.SubscribeNow", "Subscribe now");
            _createOrderButton = UiControlFactory.CreateActionButton(payText, payText, 3, 260);
            _planPage.Controls.Add(_createOrderButton);

            _orderStatus = CreateOrderStatus();
            _orderStatus.Dock = DockStyle.Fill;
            _orderStatus.TabIndex = 4;
            _orderStatus.Visible = false;
            _planPage.Controls.Add(_orderStatus);

            _scanPage = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), Visible = false };
            _scanStatus = CreateOrderStatus();
            _scanStatus.Dock = DockStyle.Top;
            _scanStatus.TextAlign = HorizontalAlignment.Center;
            _scanStatus.ScrollBars = ScrollBars.None;
            _scanPage.Controls.Add(_scanStatus);
            _qrPicture = new PictureBox
            {
                BackColor = Color.White,
                TabStop = false,
                AccessibleName = UiLocalization.Text("Membership.QrAccessible", "Payment QR code")
            };
            _scanPage.Controls.Add(_qrPicture);
            Controls.Add(_scanPage);
            _scanPage.SizeChanged += (s, e) => LayoutPaymentCode();

            // Loading selects the first plan while busy. Disabling the focused combo here would lose Tab navigation.
            _plansBox.SelectedIndexChanged += (s, e) => { if (!_busy) UpdateButtons(); };
            _termsCheck.CheckedChanged += (s, e) => UpdateButtons();
            _createOrderButton.Click += async (s, e) => await CreateOrderAsync();

            Shown += async (s, e) =>
            {
                var area = Screen.FromControl(this).WorkingArea;
                MinimumSize = MainFormLayoutPlanner.ConstrainMinimumSize(MinimumSize, area);
                Size = MainFormLayoutPlanner.ConstrainMinimumSize(Size, area);
                _plansBox.Select();
                await LoadPlansAsync();
            };
            FormClosed += (s, e) =>
            {
                StopPolling();
                _lifetime.Cancel();
                _qrPicture.Image?.Dispose();
                _qrPicture.Image = null;
            };
            UpdateButtons();
        }

        private static TextBox CreateOrderStatus()
        {
            var status = new TextBox
            {
                AccessibleName = UiLocalization.Text("Membership.OrderStatus"), ReadOnly = true, Multiline = true,
                ScrollBars = ScrollBars.Vertical, Height = 52
            };
            UiTheme.ApplyTextBox(status, false, true);
            return status;
        }

        private OfficialCloudClient.BillingPlan SelectedPlan => (_plansBox.SelectedItem as PlanOption)?.Plan;

        private bool PaymentReady => _plansResponse?.PaymentEnabled == true &&
            !string.IsNullOrWhiteSpace(_plansResponse.TermsVersion) && !string.IsNullOrWhiteSpace(_plansResponse.TermsText);

        private void UpdateButtons()
        {
            var plan = SelectedPlan;
            _createOrderButton.Enabled = !_busy && _activeOrder == null && PaymentReady && plan != null && plan.Eligible && _termsCheck.Checked;
            bool choosing = !_busy && _activeOrder == null;
            _plansBox.Enabled = choosing || _plansResponse == null;
            _paymentMethod.Enabled = choosing && PaymentReady && plan != null;
            _termsCheck.Enabled = choosing && PaymentReady && plan != null;
        }

        private async Task LoadPlansAsync()
        {
            _busy = true;
            UpdateButtons();
            try
            {
                _plansResponse = await _cloud.GetBillingPlansAsync(_session, _lifetime.Token);
                if (IsDisposed || _lifetime.IsCancellationRequested) return;
                if (!string.IsNullOrWhiteSpace(_plansResponse.TermsText))
                    _termsCheck.Text = _termsCheck.AccessibleName = _plansResponse.TermsText.Replace("云端会员", "会员");
                _membershipLabel.Text = FormatMembershipSummary(_plansResponse.Membership);
                _plansBox.BeginUpdate();
                try
                {
                    _plansBox.Items.Clear();
                    foreach (var p in _plansResponse.Plans ?? Array.Empty<OfficialCloudClient.BillingPlan>())
                    {
                        if (p.Eligible) _plansBox.Items.Add(new PlanOption { Plan = p });
                    }
                    if (_plansBox.Items.Count > 0) _plansBox.SelectedIndex = 0;
                }
                finally { _plansBox.EndUpdate(); }
                if (!PaymentReady)
                    ShowOrderStatus(UiLocalization.Text("Membership.PaymentUnavailable", "Online payment is currently unavailable."));
                else if (_plansBox.Items.Count == 0)
                    ShowOrderStatus(UiLocalization.Text("Membership.NoPlans"));
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _membershipLabel.Text = FormatMembershipSummary(null);
                    ShowOrderStatus(OfficialCloudForm.ErrorText(ex));
                }
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) UpdateButtons();
            }
        }

        private void ShowOrderStatus(string message)
        {
            if (IsDisposed || _lifetime.IsCancellationRequested) return;
            _orderStatus.Visible = true;
            _dialog.Focus(_orderStatus);
            _orderStatus.Text = message;
            _dialog.Announce(message);
        }

        private async Task CreateOrderAsync()
        {
            var plan = SelectedPlan;
            if (_busy || _activeOrder != null || !PaymentReady || plan == null || !plan.Eligible || !_termsCheck.Checked) return;
            var payMethod = _paymentMethod.SelectedIndex == 1 ? "alipay_qr" : "qr";
            StopPolling();
            _busy = true;
            _orderStatus.Clear();
            _orderStatus.Visible = false;
            UseWaitCursor = true;
            UpdateButtons();
            try
            {
                var order = await _cloud.CreateBillingOrderAsync(_session, plan.Code, payMethod, _plansResponse.TermsVersion, _lifetime.Token);
                if (IsDisposed || _lifetime.IsCancellationRequested) return;
                if (!string.Equals(order.PayMethod, payMethod, StringComparison.Ordinal))
                {
                    ShowOrderStatus(UiLocalization.Text("Membership.OrderCreationFailed"));
                    return;
                }
                var elapsedSinceReceipt = Stopwatch.StartNew();
                _activeOrder = order;
                await DisplayQrAsync(order);
                if (IsDisposed || _lifetime.IsCancellationRequested) return;
                StartPolling(order, elapsedSinceReceipt);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    ShowOrderStatus(OfficialCloudForm.ErrorText(ex));
                }
            }
            finally
            {
                _busy = false;
                if (!IsDisposed)
                {
                    UseWaitCursor = false;
                    UpdateButtons();
                }
            }
        }

        private async Task DisplayQrAsync(OfficialCloudClient.BillingOrder order)
        {
            Bitmap bmp = null;
            if (!string.IsNullOrEmpty(order.Qr))
            {
                try { _qrModules = QrCodeRenderer.Encode(order.Qr); }
                catch (Exception) { _qrModules = null; }
            }
            if (_qrModules == null && !string.IsNullOrEmpty(order.QrImgUrl))
            {
                try
                {
                    var bytes = await ImageHttp.GetByteArrayAsync(order.QrImgUrl);
                    using (var ms = new MemoryStream(bytes))
                    using (var img = Image.FromStream(ms))
                        bmp = new Bitmap(img);
                }
                catch (Exception) { bmp = null; }
            }
            if (IsDisposed || _lifetime.IsCancellationRequested) { bmp?.Dispose(); return; }
            if (_qrModules == null && bmp == null)
            {
                ShowOrderStatus(UiLocalization.Text("Membership.QrUnavailable"));
                return;
            }
            _qrPicture.SizeMode = _qrModules == null ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
            _qrPicture.Image = bmp;
            _scanStatus.Clear();
            var screen = Screen.FromControl(this);
            if (WindowState == FormWindowState.Normal)
            {
                var area = screen.WorkingArea;
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            }
            _planPage.Visible = false;
            _scanPage.Visible = true;
            // Account for the title bar and taskbar when aiming at the physical screen centre.
            var middle = new Point(screen.Bounds.Left + screen.Bounds.Width / 2, screen.Bounds.Top + screen.Bounds.Height / 2);
            LayoutPaymentCode(_scanPage.PointToClient(middle));
            _dialog.Focus(_scanStatus);
            var prompt = order.PayMethod == "alipay_qr" ? UiLocalization.Text("Membership.WaitingScanAlipay") :
                UiLocalization.Text("Membership.WaitingScan");
            _scanStatus.Text = string.Format(prompt, order.AmountYuan);
            _dialog.Announce(_scanStatus.Text);
        }

        private void LayoutPaymentCode(Point? initialCenter = null)
        {
            if (!_scanPage.Visible || WindowState == FormWindowState.Minimized) return;
            var area = _scanPage.DisplayRectangle;
            int top = _scanStatus.Bottom + UiTheme.Scale(8);
            var center = initialCenter ?? new Point(_scanPage.Width / 2, (top + area.Bottom) / 2);
            int halfWidth = Math.Min(center.X - area.Left, area.Right - center.X);
            int halfHeight = Math.Min(center.Y - top, area.Bottom - center.Y);
            int side = Math.Min(UiTheme.Scale(400), 2 * Math.Min(halfWidth, halfHeight));
            if (side <= 0 || (_qrModules != null && side < _qrModules.GetLength(0) + 8)) return;
            _qrPicture.SetBounds(center.X - side / 2, center.Y - side / 2, side, side);
            if (_qrModules == null || _qrPicture.Image?.Width == side) return;
            var previous = _qrPicture.Image;
            _qrPicture.Image = QrCodeRenderer.RenderBitmap(_qrModules, side);
            previous?.Dispose();
        }

        private void StopPolling()
        {
            if (_pollCts == null) return;
            try { _pollCts.Cancel(); } catch (ObjectDisposedException) { }
            _pollCts.Dispose();
            _pollCts = null;
        }

        /// <summary>
        /// Strictly follows the specified polling schedule:
        /// start 5s after order creation -> every 3s for first 2 minutes -> every 5s after 2 minutes -> stop immediately upon payment result -> stop after 15 minutes max.
        /// </summary>
        private void StartPolling(OfficialCloudClient.BillingOrder order, Stopwatch elapsed)
        {
            StopPolling();
            _pollCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _ = PollOrderAsync(order, elapsed, _pollCts.Token);
        }

        private async Task PollOrderAsync(OfficialCloudClient.BillingOrder order, Stopwatch elapsed, CancellationToken token)
        {
            var receivedAt = DateTimeOffset.TryParse(order.ServerTime, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var serverTime) ? serverTime : DateTimeOffset.UtcNow - elapsed.Elapsed;
            var remaining = DateTimeOffset.TryParse(order.ExpiresAt, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var expiresAt) ? expiresAt - receivedAt : TimeSpan.Zero;
            var lifetime = TimeSpan.FromMinutes(15);
            if (remaining > lifetime) remaining = lifetime;
            var initialAge = lifetime - remaining;
            try
            {
                var delay = TimeSpan.FromSeconds(5) - initialAge - elapsed.Elapsed;
                while (elapsed.Elapsed < remaining)
                {
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, token);
                    if (elapsed.Elapsed >= remaining) break;
                    OfficialCloudClient.BillingOrderStatusResponse res = null;
                    try { res = await _cloud.GetBillingOrderAsync(_session, order.OutTradeNo, token); }
                    catch (Exception) when (!token.IsCancellationRequested) { }
                    token.ThrowIfCancellationRequested();
                    if (res?.Order?.Status == "paid")
                    {
                        OnPaymentSucceeded(res.Membership);
                        return;
                    }
                    var result = OrderResult(res?.Order?.Status);
                    if (result != null)
                    {
                        EndOrder(result);
                        return;
                    }
                    delay = TimeSpan.FromSeconds(initialAge + elapsed.Elapsed < TimeSpan.FromMinutes(2) ? 3 : 5);
                    if (delay > remaining - elapsed.Elapsed) delay = remaining - elapsed.Elapsed;
                }
                token.ThrowIfCancellationRequested();
                EndOrder(UiLocalization.Text("Membership.PollTimeout"));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private void EndOrder(string message)
        {
            _activeOrder = null;
            _termsCheck.Checked = false;
            _scanPage.Visible = false;
            _planPage.Visible = true;
            _qrModules = null;
            _qrPicture.Image?.Dispose();
            _qrPicture.Image = null;
            UpdateButtons();
            ShowOrderStatus(message);
        }

        internal static string OrderResult(string status)
        {
            switch (status)
            {
                case "expired": return UiLocalization.Text("Membership.OrderExpired");
                case "closed": return UiLocalization.Text("Membership.OrderClosed");
                case "refund_pending": return UiLocalization.Text("Membership.RefundPending");
                case "refunded": return UiLocalization.Text("Membership.Refunded");
                default: return null;
            }
        }

        private void OnPaymentSucceeded(OfficialCloudClient.MembershipInfo membership)
        {
            if (IsDisposed) return;
            StopPolling();
            MembershipActivated = true;
            _membershipLabel.Text = FormatMembershipSummary(membership);
            _dialog.Announce(UiLocalization.Text("Membership.Activated"));
            DialogResult = DialogResult.OK;
            Close();
        }

        internal static string MembershipAction(OfficialCloudClient.MembershipInfo info)
        {
            if (info == null) return UiLocalization.Text("Membership.View");
            if (info.Active || TryGetExpiry(info, out _)) return UiLocalization.Text("Membership.Renew");
            return string.IsNullOrEmpty(info.ExpiresAt) ? UiLocalization.Text("Membership.Subscribe") : UiLocalization.Text("Membership.View");
        }

        private static bool TryGetExpiry(OfficialCloudClient.MembershipInfo info, out DateTimeOffset expiry) =>
            DateTimeOffset.TryParse(info.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out expiry);

        internal static string FormatMembershipSummary(OfficialCloudClient.MembershipInfo info)
        {
            if (info == null) return UiLocalization.Text("Membership.StatusUnknown");
            if (TryGetExpiry(info, out var expiry))
                return string.Format(info.Active ? UiLocalization.Text("Membership.StatusActive") : UiLocalization.Text("Membership.StatusExpired"),
                    expiry.LocalDateTime.ToString("d", CultureInfo.CurrentCulture));
            if (info.Active) return UiLocalization.Text("Membership.StatusActiveNoDate");
            return string.IsNullOrEmpty(info.ExpiresAt) ? UiLocalization.Text("Membership.StatusFree") : UiLocalization.Text("Membership.StatusUnknown");
        }
    }
}
