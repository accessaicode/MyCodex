using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    [NonParallelizable]
    public sealed partial class OfficialCloudFormKeyboardTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void FirstTabReverseTabAndEscapeWorkWithoutAMouse(bool signedIn)
        {
            var root = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N")));
            try
            {
                var cloud = new OfficialCloudClient(root.FullName, "http://127.0.0.1", true);
                if (signedIn)
                {
                    var session = Directory.CreateDirectory(Path.Combine(root.FullName, "cloud-v2", "development"));
                    var data = Encoding.UTF8.GetBytes("{\"AccountId\":\"test-account\"}");
                    File.WriteAllBytes(Path.Combine(session.FullName, "session.dpapi"),
                        ProtectedData.Protect(data, Encoding.UTF8.GetBytes("development"), DataProtectionScope.CurrentUser));
                }
                IWin32Window vaultOwner = null;
                using (var host = new OfficialRelayHost(cloud, null, root.FullName, null, null))
                using (var form = new OfficialCloudForm(host, owner => vaultOwner = owner))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-2400, -1800);
                    form.ShowInTaskbar = false;
                    var first = FormTestDriver.Field<Control>(form, signedIn ? "_summary" : "_email");
                    var second = FormTestDriver.Field<Control>(form, signedIn ? "_membership" : "_password");
                    bool initialFocus = false, tabMoved = false, reverseMoved = false, escapeCancelled = false;
                    Exception error = null;
                    form.Shown += (s, e) => form.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            initialFocus = first.Focused;
                            DispatchDialogKey(form, Keys.Tab);
                            tabMoved = second.Focused;
                            DispatchDialogKey(form, Keys.Shift | Keys.Tab);
                            reverseMoved = first.Focused;
                            if (signedIn)
                            {
                                Assert.That(((TextBox)first).ReadOnly, Is.True);
                                foreach (var field in new[] { "_membership", "_devices", "_vault", "_security", "_logout" })
                                {
                                    DispatchDialogKey(form, Keys.Tab);
                                    Assert.That(FormTestDriver.Field<Control>(form, field).Focused, Is.True, field);
                                }
                                var vault = FormTestDriver.Field<Button>(form, "_vault");
                                vault.PerformClick();
                                Assert.That(vaultOwner, Is.SameAs(form));
                                Assert.That(vault.Focused, Is.True);
                                var security = FormTestDriver.Field<Button>(form, "_security");
                                security.PerformClick();
                                Assert.That(FormTestDriver.Field<Control>(form, "_contacts").Focused, Is.True);
                                DispatchDialogKey(form, Keys.Escape);
                                Assert.That(security.Focused, Is.True);
                            }
                            else
                            {
                                foreach (var field in new[] { "_password", "_login", "_register", "_recover" })
                                {
                                    DispatchDialogKey(form, Keys.Tab);
                                    Assert.That(FormTestDriver.Field<Control>(form, field).Focused, Is.True, field);
                                }
                                foreach (var field in new[] { "_register", "_recover" })
                                {
                                    FormTestDriver.Field<Button>(form, field).PerformClick();
                                    Assert.That(FormTestDriver.Field<Control>(form, "_code").Visible, Is.True);
                                    FormTestDriver.Field<Button>(form, "_back").PerformClick();
                                    Assert.That(FormTestDriver.Field<Control>(form, field).Focused, Is.True);
                                    Assert.That(FormTestDriver.Field<Control>(form, "_code").Visible, Is.False);
                                }
                            }
                            escapeCancelled = DispatchDialogKey(form, Keys.Escape) && form.DialogResult == DialogResult.Cancel;
                        }
                        catch (Exception ex) { error = ex; }
                        finally { if (form.DialogResult == DialogResult.None) form.Close(); }
                    }));
                    form.ShowDialog();
                    Assert.That(error, Is.Null);
                    Assert.Multiple(() =>
                    {
                        Assert.That(initialFocus, Is.True, "initial keyboard focus");
                        Assert.That(tabMoved, Is.True, "first Tab");
                        Assert.That(reverseMoved, Is.True, "Shift+Tab");
                        Assert.That(escapeCancelled, Is.True, "Esc closes the dialog");
                    });
                }
            }
            finally { root.Delete(true); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DeviceConnectionsOpensFromItsCallerAndReturnsThere(bool fromSignedInAccount)
        {
            using (var fixture = new CloudFixture())
            using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
            {
                if (fromSignedInAccount) fixture.SignIn();
                fixture.Send = request =>
                {
                    switch (request.RequestUri.AbsolutePath)
                    {
                        case "/v2/auth/request": return Task.FromResult(JsonResponse(new { challengeId = "challenge" }));
                        case "/v2/auth/verify": return Task.FromResult(JsonResponse(new { accountId = Guid.NewGuid(), deviceId = Guid.NewGuid(), accessToken = "fixture" }));
                        case "/v2/account": return Task.FromResult(JsonResponse(new { email = "fixture@example.test" }));
                        case "/v2/peers": return Task.FromResult(JsonResponse(new { peers = new object[0] }));
                        default: throw new InvalidOperationException(request.RequestUri.AbsolutePath);
                    }
                };
                using (Form owner = fromSignedInAccount ? (Form)new OfficialCloudForm(host, w => { }) : new Form())
                using (var driver = new System.Windows.Forms.Timer { Interval = 20 })
                {
                    RunInDialog(owner, () =>
                    {
                        var entry = fromSignedInAccount ? FormTestDriver.Field<Button>(owner, "_devices") : null;
                        bool signedIn = false, opened = false;
                        var deadline = DateTime.UtcNow.AddSeconds(5);
                        driver.Tick += (s, e) =>
                        {
                            var child = owner.OwnedForms.FirstOrDefault(f => f.Visible);
                            if (child == null) return;
                            if (DateTime.UtcNow > deadline) { child.Close(); return; }
                            if (child is OfficialCloudForm && !signedIn)
                            {
                                signedIn = true;
                                FormTestDriver.Field<TextBox>(child, "_email").Text = "fixture@example.test";
                                FormTestDriver.Field<TextBox>(child, "_password").Text = "fixture-password";
                                FormTestDriver.Field<Button>(child, "_login").PerformClick();
                            }
                            else if (child is ComputerPairingForm)
                            {
                                opened = child.Text == UiLocalization.Text("Cloud.DeviceConnections");
                                DispatchDialogKey(child, Keys.Escape);
                            }
                        };
                        driver.Start();
                        if (fromSignedInAccount) entry.PerformClick();
                        else OfficialCloudForm.OpenDevices(owner, host);
                        driver.Stop();
                        Assert.That(signedIn, Is.EqualTo(!fromSignedInAccount));
                        Assert.That(opened, Is.True);
                        Assert.That(owner.Visible, Is.True);
                        if (fromSignedInAccount) Assert.That(entry.Focused, Is.True);
                        return Task.CompletedTask;
                    });
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AccountCanBindPhoneAfterSixDigitCodeAndKeepsLastContact(bool refreshFails)
        {
            using (var fixture = new CloudFixture())
            {
                fixture.SignIn();
                string phone = "";
                fixture.Send = async request => {
                    var path = request.RequestUri.AbsolutePath;
                    if (path == "/v2/account" && refreshFails && phone.Length > 0)
                        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    if (path == "/v2/account") return JsonResponse(new { email = "fixture@example.test", phone });
                    if (path == "/v2/account/contacts/request") return JsonResponse(new { challengeId = "fixture-challenge" });
                    Assert.That(path, Is.EqualTo("/v2/account/contacts"));
                    Assert.That(request.Method.Method, Is.EqualTo("PUT"));
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(await request.Content.ReadAsStringAsync());
                    Assert.That(body["code"], Is.EqualTo("012345"));
                    Assert.That(body["password"], Is.EqualTo("fixture-password"));
                    phone = body["identifier"];
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                };
                using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, owner => { }))
                {
                    RunInDialog(form, async () => {
                        FormTestDriver.Field<Button>(form,"_security").PerformClick();
                        FormTestDriver.Field<Button>(form,"_contacts").PerformClick();
                        var email = FormTestDriver.Field<Button>(form,"_emailAction");
                        var mobile = FormTestDriver.Field<Button>(form,"_phoneAction");
                        await WaitForAsync(() => mobile.Visible && mobile.Enabled);
                        Assert.That(email.Enabled, Is.False);
                        mobile.PerformClick();
                        FormTestDriver.Field<TextBox>(form,"_email").Text = "13800000001";
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(FormTestDriver.Field<Button>(form, "_request").Focused, Is.True);
                        FormTestDriver.Field<Button>(form,"_request").PerformClick();
                        await WaitForAsync(() => FormTestDriver.Field<TextBox>(form,"_code").Enabled);
                        FormTestDriver.Field<TextBox>(form,"_code").Text = "012345";
                        DispatchDialogKey(form, Keys.Tab);
                        var password = FormTestDriver.Field<TextBox>(form,"_password");
                        Assert.That(password.Focused, Is.True);
                        password.Text = "fixture-password";
                        FormTestDriver.Field<Button>(form,"_login").PerformClick();
                        if (refreshFails)
                        {
                            await WaitForAsync(() => FormTestDriver.Field<Button>(form, "_contacts").Focused);
                            Assert.That(FormTestDriver.Field<Label>(form, "_status").Text,
                                Is.EqualTo(UiLocalization.Text("Cloud.Bound") + " " + UiLocalization.Text("Cloud.ContactRefreshFailed")));
                            Assert.That(password.Text, Is.Empty);
                        }
                        else await WaitForAsync(() => mobile.Visible && email.Enabled);
                        Assert.That(phone,Is.EqualTo("13800000001"));
                        Assert.That(fixture.Client.GetSentCode(phone, "bindPhone", fixture.Client.ReadSession()), Is.Null);
                        Assert.That(fixture.Client.ResendSeconds(phone), Is.GreaterThan(0));
                    });
                }
            }
        }

        [Test]
        [SetUICulture("zh-CN")]
        public void AccountSummaryKeepsFocusAndPasswordCodesGoToTheSelectedBoundContact()
        {
            using (var fixture = new CloudFixture())
            {
                fixture.SignIn();
                var first = new TaskCompletionSource<HttpResponseMessage>();
                var account = new { email = "fixture@example.test", phone = "13800000001",
                    membership = new { active = true, expiresAt = "2028-01-10T12:00:00Z" } };
                int reads = 0;
                string recipient = null;
                fixture.Send = async request =>
                {
                    if (request.RequestUri.AbsolutePath == "/v2/account")
                        return ++reads == 1 ? await first.Task : JsonResponse(account);
                    Assert.That(request.RequestUri.AbsolutePath, Is.EqualTo("/v2/auth/request"));
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(await request.Content.ReadAsStringAsync());
                    recipient = body["identifier"];
                    Assert.That(body["purpose"], Is.EqualTo("reset"));
                    return JsonResponse(new { challengeId = "fixture-code" });
                };
                using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, owner => { }))
                {
                    RunInDialog(form, async () =>
                    {
                        var summary = FormTestDriver.Field<TextBox>(form, "_summary");
                        var membership = FormTestDriver.Field<Button>(form, "_membership");
                        Assert.That(summary.Focused && summary.ReadOnly && summary.Multiline, Is.True);
                        summary.Select(1, 2);
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(membership.Focused, Is.True);
                        first.SetResult(JsonResponse(account));
                        await WaitForAsync(() => membership.Text == "续费会员");
                        Assert.That(membership.Focused, Is.True);
                        Assert.That(summary.SelectionStart, Is.EqualTo(1));
                        Assert.That(summary.SelectionLength, Is.EqualTo(2));
                        Assert.That(summary.Text, Does.Contain("f***@example.test").And.Contain("138****0001").And.Contain("会员已开通"));
                        Assert.That(summary.Text, Does.Not.Contain(account.email).And.Not.Contain(account.phone));
                        FormTestDriver.Field<Button>(form, "_security").PerformClick();
                        var manage = FormTestDriver.Field<Button>(form, "_managePassword");
                        manage.PerformClick();
                        var delivery = FormTestDriver.Field<ComboBox>(form, "_delivery");
                        await WaitForAsync(() => delivery.Focused);
                        Assert.That(form.Text, Does.StartWith("修改登录密码"));
                        Assert.That(delivery.Items.Cast<string>(), Is.EqualTo(new[] { "f***@example.test", "138****0001" }));
                        delivery.SelectedIndex = 1;
                        FormTestDriver.Field<Button>(form, "_request").PerformClick();
                        await WaitForAsync(() => FormTestDriver.Field<TextBox>(form, "_code").Focused);
                        Assert.That(recipient, Is.EqualTo(account.phone));
                        DispatchDialogKey(form, Keys.Escape);
                        Assert.That(manage.Focused, Is.True);
                    });
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [SetUICulture("zh-CN")]
        public void CheckoutTabsThroughPaymentMethodAndTermsAfterPlansArrive(bool renewing)
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                var response = new TaskCompletionSource<HttpResponseMessage>();
                fixture.Send = request => response.Task;
                using (var form = new MembershipCheckoutForm(fixture.Client, session))
                {
                    RunInDialog(form, async () =>
                    {
                        var plans = FormTestDriver.Field<ComboBox>(form, "_plansBox");
                        var method = FormTestDriver.Field<ComboBox>(form, "_paymentMethod");
                        var terms = FormTestDriver.Field<CheckBox>(form, "_termsCheck");
                        var pay = FormTestDriver.Field<Button>(form, "_createOrderButton");
                        Assert.That(plans.Focused, Is.True, "before load");
                        response.SetResult(JsonResponse(new { paymentEnabled = true, termsVersion = "v1", termsText = "Terms",
                            membership = new { active = renewing },
                            plans = new[] {
                                new { code = "trial_3d", priceYuan = "1", durationDays = 3, eligible = !renewing },
                                new { code = "pro_yearly", priceYuan = "49", durationDays = 365, eligible = true } } }));
                        await WaitForAsync(() => terms.Enabled);
                        Assert.That(plans.Focused, Is.True, "after load");
                        if (!renewing) plans.SelectedIndex = 1;
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(method.Focused, Is.True);
                        Assert.That(method.AccessibleName, Is.EqualTo("支付方式"));
                        Assert.That(method.Items.Cast<string>(), Is.EqualTo(new[] { "微信支付", "支付宝" }));
                        Assert.That(method.SelectedIndex, Is.Zero);
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(terms.Focused, Is.True);
                        DispatchDialogKey(form, Keys.Shift | Keys.Tab);
                        Assert.That(method.Focused, Is.True);
                        DispatchDialogKey(form, Keys.Shift | Keys.Tab);
                        Assert.That(plans.Focused, Is.True);
                        DispatchDialogKey(form, Keys.Tab);
                        DispatchDialogKey(form, Keys.Tab);
                        FormTestDriver.Invoke(terms, "OnKeyDown", new KeyEventArgs(Keys.Space));
                        FormTestDriver.Invoke(terms, "OnKeyUp", new KeyEventArgs(Keys.Space));
                        Assert.That(terms.Checked, Is.True);
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(pay.Focused, Is.True);
                        Assert.That(DispatchDialogKey(form, Keys.Escape), Is.True);
                    });
                }
            }
        }

        [TestCase(true, true, false, "qr")]
        [TestCase(false, true, false, "alipay_qr")]
        [TestCase(true, false, false, "qr")]
        [TestCase(false, true, true, "alipay_qr")]
        [SetUICulture("zh-CN")]
        public void CheckoutUsesServerPricesAndRetiresTheQrCodeOnRefundOrEscape(bool trialEligible, bool hasQr, bool escape, string payMethod)
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                var reader = new FeedbackReader();
                var lookup = new TaskCompletionSource<HttpResponseMessage>();
                var now = DateTimeOffset.UtcNow;
                int orders = 0;
                fixture.Send = async request =>
                {
                    if (request.RequestUri.AbsolutePath == "/v2/billing/plans")
                        return JsonResponse(new { paymentEnabled = true, termsVersion = "fixture-v1", termsText = "会员服务条款",
                            plans = new[] {
                                new { code = "trial_3d", name = "云端会员 3 天体验", priceYuan = "1", durationDays = 3, eligible = trialEligible },
                                new { code = "pro_yearly", name = "云端会员年卡", priceYuan = "49", durationDays = 365, eligible = true },
                                new { code = "custom", name = "季卡", priceYuan = "9.9", durationDays = 90, eligible = true } } });
                    if (request.RequestUri.AbsolutePath == "/v2/billing/orders")
                    {
                        orders++;
                        var body = await request.Content.ReadAsStringAsync();
                        Assert.That(body, Does.Contain("fixture-v1").And.Contain(trialEligible ? "trial_3d" : "pro_yearly"));
                        Assert.That(body, Does.Contain("\"payMethod\":\"" + payMethod + "\""));
                        return JsonResponse(new { outTradeNo = "test-order", payMethod, amountYuan = trialEligible ? "1" : "49", qr = hasQr ? "https://example.test/pay" : "",
                            serverTime = now.ToString("o"), expiresAt = now.AddMinutes(10).ToString("o") });
                    }
                    Assert.That(request.RequestUri.AbsolutePath, Is.EqualTo("/v2/billing/orders/test-order"));
                    return await lookup.Task;
                };
                using (var form = new MembershipCheckoutForm(fixture.Client, session, reader))
                {
                    // The scan page moves to the active monitor even when the test starts off screen.
                    form.Opacity = 0;
                    var qr = FormTestDriver.Field<PictureBox>(form, "_qrPicture");
                    RunInDialog(form, async () =>
                    {
                        var plans = FormTestDriver.Field<ComboBox>(form, "_plansBox");
                        var expected = trialEligible ? new[] { "体验卡 — ¥1（3天）", "年卡 — ¥49（365天）", "季卡 — ¥9.9（90天）" } :
                            new[] { "年卡 — ¥49（365天）", "季卡 — ¥9.9（90天）" };
                        await WaitForAsync(() => plans.Items.Count == expected.Length);
                        Assert.That(plans.Items.Cast<object>().Select(p => p.ToString()), Is.EqualTo(expected));
                        var terms = FormTestDriver.Field<CheckBox>(form, "_termsCheck");
                        var generate = FormTestDriver.Field<Button>(form, "_createOrderButton");
                        var orderStatus = FormTestDriver.Field<TextBox>(form, "_orderStatus");
                        var status = hasQr ? FormTestDriver.Field<TextBox>(form, "_scanStatus") : orderStatus;
                        Assert.That(generate.AccessibleName, Is.EqualTo("立即开通"));
                        Assert.That(generate.Enabled, Is.False);
                        var method = FormTestDriver.Field<ComboBox>(form, "_paymentMethod");
                        if (payMethod == "alipay_qr") method.SelectedIndex = 1;
                        terms.Checked = true;
                        Assert.That(generate.Focus(), Is.True);
                        generate.PerformClick();
                        var expectedStatus = hasQr ? (trialEligible ? "待支付 1 元" : "待支付 49 元") : "付款码未能显示";
                        await WaitForAsync(() => status.Text.StartsWith(expectedStatus, StringComparison.Ordinal));
                        Assert.That(status.ReadOnly, Is.True);
                        var firstNotice = status.Text;
                        reader.Check(firstNotice);
                        Assert.That(status.Focused, Is.True, $"Order status visible={status.Visible}, selectable={status.CanSelect}, size={status.Size}, active={form.ActiveControl?.AccessibleName}");
                        Assert.That(qr.Visible, Is.EqualTo(hasQr));
                        Assert.That(status.Text.Contains("扫码支付"), Is.EqualTo(hasQr));
                        if (hasQr)
                        {
                            Assert.That(status.Text, Does.Contain("屏幕中间").And.Contain(payMethod == "alipay_qr" ? "请用支付宝扫码支付" : "请用微信扫码支付"));
                            Assert.That(method.Visible, Is.False);
                            Assert.That(status.AccessibleName, Is.EqualTo("付款状态"));
                            Assert.That(plans.Visible || terms.Visible || generate.Visible || orderStatus.Visible, Is.False);
                            Assert.That(qr.Width, Is.GreaterThan(240));
                            var screen = Screen.FromControl(form);
                            var center = qr.PointToScreen(new Point(qr.Width / 2, qr.Height / 2));
                            Assert.That(center.X, Is.EqualTo(screen.Bounds.Left + screen.Bounds.Width / 2).Within(1));
                            Assert.That(center.Y, Is.EqualTo(screen.Bounds.Top + screen.Bounds.Height / 2).Within(1));
                            form.MinimumSize = new Size(340, 430);
                            form.Size = form.MinimumSize;
                            Assert.That(qr.Parent.ClientRectangle.Contains(qr.Bounds), Is.True);
                            Assert.That(qr.Top, Is.GreaterThan(status.Bottom));
                            Assert.That(qr.Width, Is.EqualTo(qr.Height));
                            Assert.That(qr.Width, Is.LessThan(340));
                            Assert.That(qr.Image.Size, Is.EqualTo(qr.ClientSize));
                            Assert.That(status.Focused, Is.True);
                        }
                        generate.PerformClick();
                        Assert.That(orders, Is.EqualTo(1));
                        if (escape)
                        {
                            Assert.That(DispatchDialogKey(form, Keys.Escape), Is.True);
                            Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Cancel));
                            return;
                        }
                        lookup.SetResult(JsonResponse(new { order = new { status = "refund_pending" } }));
                        await WaitForAsync(() => orderStatus.Text.Contains("退款处理中"));
                        Assert.That(orderStatus.Focused && plans.Visible && terms.Visible && generate.Visible, Is.True);
                        Assert.That(terms.Checked || generate.Enabled, Is.False);
                        reader.Check(firstNotice, orderStatus.Text);
                        Assert.That(qr.Visible, Is.False);
                        Assert.That(qr.Image, Is.Null);
                    });
                    Assert.That(qr.Image, Is.Null);
                }
            }
        }

        [TestCase(24, 400)]
        [TestCase(213, 347)]
        public void CheckoutCodePreservesWholeModulesAndWhiteBorder(int bytes, int side)
        {
            var modules = QrCodeRenderer.Encode(new string('a', bytes));
            using (var code = QrCodeRenderer.RenderBitmap(modules, side))
            {
                int n = modules.GetLength(0);
                int scale = side / (n + 8);
                int offset = (side - n * scale) / 2;
                Assert.That(code.Size, Is.EqualTo(new Size(side, side)));
                for (int i = 0; i < side; i++)
                {
                    int column = (i - offset) / scale;
                    bool black = i >= offset && column < n && modules[0, column];
                    Assert.That(code.GetPixel(i, offset).ToArgb(), Is.EqualTo((black ? Color.Black : Color.White).ToArgb()));
                    Assert.That(code.GetPixel(i, offset - 1).ToArgb(), Is.EqualTo(Color.White.ToArgb()));
                }
            }
        }

        [Test]
        [SetUICulture("zh-CN")]
        public void MembershipAndOrderLabelsDistinguishUnknownActiveExpiredAndRefunded()
        {
            Assert.That(MembershipCheckoutForm.MembershipAction(null), Is.EqualTo("查看会员"));
            Assert.That(MembershipCheckoutForm.MembershipAction(new OfficialCloudClient.MembershipInfo()), Is.EqualTo("开通会员"));
            Assert.That(MembershipCheckoutForm.MembershipAction(new OfficialCloudClient.MembershipInfo { ExpiresAt = "2020-01-01" }), Is.EqualTo("续费会员"));
            Assert.That(MembershipCheckoutForm.MembershipAction(new OfficialCloudClient.MembershipInfo { ExpiresAt = "invalid" }), Is.EqualTo("查看会员"));
            Assert.That(MembershipCheckoutForm.FormatMembershipSummary(null), Does.Contain("暂未获取"));
            Assert.That(MembershipCheckoutForm.FormatMembershipSummary(new OfficialCloudClient.MembershipInfo { Active = true }), Is.EqualTo("会员已开通"));
            Assert.That(MembershipCheckoutForm.FormatMembershipSummary(new OfficialCloudClient.MembershipInfo { ExpiresAt = "2020-01-01" }), Does.Contain("到期"));
            Assert.That(MembershipCheckoutForm.OrderResult("expired"), Does.Contain("过期"));
            Assert.That(MembershipCheckoutForm.OrderResult("closed"), Does.Contain("已关闭"));
            Assert.That(MembershipCheckoutForm.OrderResult("refunded"), Does.Contain("已退款"));
            Assert.That(MembershipCheckoutForm.OrderResult("pending"), Is.Null);
        }

        [Test]
        public void ChangingAccountsWhileConfirmingDeletionCancelsTheRequest()
        {
            using (var fixture = new CloudFixture())
            {
                var accountA = fixture.SignIn();
                using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, owner => { }))
                {
                    OfficialCloudClient.Session accountB = null;
                    int requests = 0;
                    fixture.Send = r => { requests++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); };
                    Func<OfficialCloudClient.Session, bool> confirm = displayed =>
                    {
                        Assert.That(displayed.AccountId, Is.EqualTo(accountA.AccountId));
                        accountB = fixture.SignIn();
                        return true;
                    };
                    var deletion = FormTestDriver.Invoke<Task<Control>>(form, "ConfirmDeletionAsync", confirm);
                    Assert.That(Assert.ThrowsAsync<CloudRequestException>(async () => await deletion).Code, Is.EqualTo("session_changed"));
                    Assert.That(fixture.Client.ReadSession().AccountId, Is.EqualTo(accountB.AccountId));
                    Assert.That(requests, Is.Zero);
                }
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ACompletedAccountRequestKeepsTheNewerSession(bool delete)
        {
            using (var fixture = new CloudFixture())
            {
                var accountA = fixture.SignIn();
                var signedOut = false;
                fixture.Client.AccountChanging += () => signedOut = true;
                var sent = new TaskCompletionSource<string>();
                var response = new TaskCompletionSource<HttpResponseMessage>();
                fixture.Send = async request =>
                {
                    sent.SetResult(await request.Content.ReadAsStringAsync());
                    return await response.Task;
                };
                var operation = delete ? fixture.Client.DeleteAccountAsync(accountA, CancellationToken.None) :
                    fixture.Client.SignOutAsync(accountA, CancellationToken.None);
                var body = await sent.Task;
                if (delete) Assert.That(body, Does.Contain(accountA.AccountId));
                var accountB = fixture.SignIn();
                response.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                await operation;
                Assert.That(fixture.Client.ReadSession().AccountId, Is.EqualTo(accountB.AccountId));
                Assert.That(signedOut, Is.False);
            }
        }

        [TestCase("_register", true)]
        [TestCase("_recover", true)]
        [TestCase("_register", false)]
        public void EmailCodeReportsResultAndOnlyStartsCountdownOnSuccess(string openingButton, bool success)
        {
            var reader = new FeedbackReader();
            using (var fixture = new CloudFixture())
            using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, owner => { }, reader))
            {
                var response = new TaskCompletionSource<HttpResponseMessage>();
                fixture.Send = request => response.Task;
                RunInDialog(form, async () =>
                {
                    FormTestDriver.Field<Button>(form, openingButton).PerformClick();
                    FormTestDriver.Field<TextBox>(form, "_email").Text = "fixture@example.invalid";
                    FormTestDriver.Field<Button>(form, "_request").PerformClick();
                    var code = FormTestDriver.Field<TextBox>(form, "_code");
                    Assert.That(code.Enabled, Is.False);
                    response.SetResult(success ? JsonResponse(new { challengeId = Guid.NewGuid().ToString("D") })
                        : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") });
                    await WaitForAsync(() => code.Enabled);
                    var status = FormTestDriver.Field<Label>(form, "_status").Text;
                    if (success) Assert.That(status, Is.EqualTo(UiLocalization.Text("Cloud.CodeSent")));
                    else Assert.That(status, Does.StartWith(string.Format(UiLocalization.Text("Cloud.CodeSendFailed"), "")));
                    reader.Check(status);
                    var resend = FormTestDriver.Field<Button>(form, "_request");
                    Assert.That(resend.Enabled, Is.EqualTo(!success));
                    Assert.That(resend.AccessibleName, Is.EqualTo(resend.Text));
                    var sent = fixture.Client.GetSentCode("fixture@example.invalid", openingButton == "_register" ? "register" : "reset");
                    if (success) Assert.That(sent.ResendSeconds, Is.InRange(1, 60));
                    else Assert.That(sent, Is.Null);
                    Assert.That(success ? code.Focused : resend.Focused, Is.True);
                    Assert.That(DispatchDialogKey(form, Keys.Escape), Is.True);
                });
            }
        }

        [TestCase("_action", "accept", "approved", "Cloud.Paired")]
        [TestCase("_action", "accept", "revoked", "Cloud.PairChanged")]
        [TestCase("_remove", "revoke", "revoked", "Cloud.PairCancelled")]
        public void UserCanActDuringPollingAndKeepTheMostRecentSelection(string button, string action, string latest, string feedback)
        {
            using (var fixture = new CloudFixture())
            using (var reader = new FeedbackReader())
            using (var form = new ComputerPairingForm(fixture.Client, reader))
            {
                fixture.SignIn();
                var first = Phone("First");
                var second = Phone("Second");
                var slow = new TaskCompletionSource<HttpResponseMessage>();
                var mutation = new TaskCompletionSource<HttpResponseMessage>();
                int lists = 0;
                string path = null, body = null;
                fixture.Send = async request =>
                {
                    if (request.Method == HttpMethod.Get && ++lists == 2) return await slow.Task;
                    if (request.Method == HttpMethod.Post)
                    {
                        path = request.RequestUri.AbsolutePath;
                        body = await request.Content.ReadAsStringAsync();
                        return await mutation.Task;
                    }
                    return JsonResponse(new { peers = new[] { first, second } });
                };
                RunInDialog(form, async () =>
                {
                    var phones = FormTestDriver.Field<ComboBox>(form, "_phones");
                    await WaitForAsync(() => phones.Items.Count == 2);
                    var refresh = FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    phones.SelectedIndex = 1;
                    var command = FormTestDriver.Field<Button>(form, button);
                    Assert.That(command.Enabled, Is.True);
                    if (button == "_remove")
                    {
                        Assert.That(command.Text, Is.EqualTo(UiLocalization.Text("Cloud.RemovePair")));
                        Assert.That(command.AccessibleName, Is.EqualTo(command.Text));
                    }
                    command.PerformClick();
                    await WaitForAsync(() => body != null);
                    Assert.That(path, Is.EqualTo("/v2/peers/" + second.Device.Id));
                    Assert.That(body, Does.Contain("\"action\":\"" + action + "\""));
                    phones.SelectedIndex = 0;
                    first.Online = true;
                    second.State = latest;
                    mutation.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                    await WaitForAsync(() => !FormTestDriver.Field<bool>(form, "_applying"));
                    slow.SetResult(JsonResponse(new { peers = new[] { second } }));
                    await refresh;
                    Assert.That(((OfficialCloudClient.Grant)phones.SelectedItem).Device.Id, Is.EqualTo(first.Device.Id));
                    Assert.That(((OfficialCloudClient.Grant)phones.SelectedItem).Online, Is.True);
                    reader.Check(UiLocalization.Text(feedback));
                    if (action == "revoke") Assert.That(fixture.Client.LocalRevocation(fixture.Client.ReadSession(), second.Device.Id), Is.Not.Null);
                });
            }
        }

        [Test]
        public async Task StaleRevokeCannotUnpinANewerApprovedRequest()
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                var old = Phone("Phone");
                var current = new OfficialCloudClient.Grant { Device = old.Device, State = "incoming", BindingVersion = 2, RequestId = Guid.NewGuid().ToString("D") };
                var staleResponse = new TaskCompletionSource<HttpResponseMessage>();
                var sent = new TaskCompletionSource<bool>();
                fixture.Send = async request =>
                {
                    var body = await request.Content.ReadAsStringAsync();
                    if (body.Contains("\"action\":\"revoke\"")) { sent.TrySetResult(true); return await staleResponse.Task; }
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                };
                await fixture.Client.PairAsync(session, old, "accept", CancellationToken.None);
                var revoke = fixture.Client.PairAsync(session, old, "revoke", CancellationToken.None);
                Assert.That(await Task.WhenAny(sent.Task, revoke, Task.Delay(4000)), Is.SameAs(sent.Task));
                Assert.That(fixture.Client.TrustsPeer(session, old), Is.False);
                await fixture.Client.PairAsync(session, current, "accept", CancellationToken.None);
                Assert.That(fixture.Client.TrustsPeer(session, current), Is.True);
                staleResponse.SetResult(new HttpResponseMessage(HttpStatusCode.Conflict));
                try { await revoke; Assert.Fail("Expected the stale revoke to be rejected"); }
                catch (CloudRequestException error) { Assert.That(error.Status, Is.EqualTo(409)); }
                Assert.That(fixture.Client.TrustsPeer(session, old), Is.False);
                Assert.That(fixture.Client.TrustsPeer(session, current), Is.True);
                Assert.That(fixture.Client.LocalRevocation(session, current.Device.Id), Is.Null);
            }
        }

        [Test]
        public async Task LegacyHandshakeRequiresTheOriginalTargetGrantUntilAnUpgradeIsApproved()
        {
            using (var fixture = new CloudFixture())
            using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
            {
                var session = fixture.SignIn();
                var target = Guid.NewGuid().ToString("D");
                var grant = Phone("Legacy");
                grant.State = "approved";
                new JsonRemoteBindingStore(Path.Combine(fixture.Root, "cloud-v2-bindings.json")).ApproveCloudGrant(session.AccountId, target, grant);
                var peer = new OfficialCloudClient.Grant { Device = grant.Device, HasLegacyAccess = true, RequestId = Guid.NewGuid().ToString("D") };
                fixture.Send = request => Task.FromResult(JsonResponse(new { requests = new[] { grant } }));
                foreach (var state in new[] { "legacy", "incoming", "outgoing" })
                {
                    peer.State = state;
                    Assert.That(await Authorized(host, session, target, peer), Is.Not.Null, state);
                    Assert.That(await Authorized(host, session, Guid.NewGuid().ToString("D"), peer), Is.Null);
                }
                grant.RequestId = Guid.NewGuid().ToString("D");
                Assert.That(await Authorized(host, session, target, peer), Is.Null, "The server grant must match the pinned target grant");
                fixture.Send = request => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                Assert.ThrowsAsync<CloudRequestException>(async () => await fixture.Client.PairAsync(session, peer, "revoke", CancellationToken.None));
                Assert.That(await Authorized(host, session, target, peer), Is.Null, "A failed remote revoke still denies a local legacy handshake");
            }
        }

        [Test]
        public void PairedPhoneCanWakeATargetWithoutDesktopMessageProcessing()
        {
            using (var fixture = new CloudFixture())
            using (var owner = new Form())
            using (var stop = new CancellationTokenSource())
            using (var launched = new ManualResetEventSlim())
            {
                fixture.SignIn();
                var paths = new AppConfigService(Path.Combine(fixture.Root, "catalog"));
                new TargetDataMigration(paths).Run();
                var catalog = new TargetCatalogStore(paths);
                var localId = new JsonRemoteServiceConfigStore(catalog.GetPaths("windows")).LoadTargetIdentity().HostId;
                var peer = Phone("Pending phone");
                int prompts = 0, presence = 0;
                fixture.Send = request =>
                {
                    switch (request.RequestUri.AbsolutePath)
                    {
                        case "/v2/peers":
                            Interlocked.Increment(ref presence);
                            return Task.FromResult(JsonResponse(new { peers = new[] { peer } }));
                        case "/v2/computer/catalog": return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                        case "/v2/computer/wakes": return Task.FromResult(JsonResponse(new { localIds = new[] { localId } }));
                        default: throw new InvalidOperationException("Unexpected request");
                    }
                };
                var launcher = new TargetWindowLauncher(catalog, "dev", catalog.GetSharedRoot(), args => launched.Set(), 1);
                using (var coordinator = new ComputerDirectoryCoordinator(fixture.Client, catalog, launcher,
                    owner, _ => { }, _ => { prompts++; return DialogResult.No; }))
                {
                    try
                    {
                        var run = coordinator.RunAsync(stop.Token);
                        try
                        {
                            Assert.That(launched.Wait(TimeSpan.FromSeconds(5)), Is.True, "Wake must not require UI messages");
                            Assert.That(presence, Is.GreaterThan(0));
                            Assert.That(prompts, Is.Zero);
                        }
                        finally { stop.Cancel(); run.GetAwaiter().GetResult(); }
                        using (var lease = fixture.Client.TryCoordinate()) Assert.That(lease, Is.Not.Null);
                    }
                    finally { CloudFixture.DeleteIdentity(localId); }
                }
            }
        }

        [Test]
        public async Task CatalogFailureDoesNotBlockPresenceWakesOrRetryingAConfirmedInvitation()
        {
            using (var fixture = new CloudFixture())
            using (var owner = new Form())
            {
                var session = fixture.SignIn();
                var paths = new AppConfigService(Path.Combine(fixture.Root, "catalog"));
                new TargetDataMigration(paths).Run();
                var catalog = new TargetCatalogStore(paths);
                var name = new string('甲', 120);
                var settings = catalog.LoadRuntimeSettings("windows");
                settings.Name = name;
                catalog.SaveRuntimeSettings("windows", settings);
                var targetStore = new JsonRemoteServiceConfigStore(catalog.GetPaths("windows"));
                var hostId = targetStore.LoadTargetIdentity().HostId;
                int paired = 0, confirmations = 0, warnings = 0, lists = 0, decisions = 0, catalogs = 0, wakes = 0;
                string sentCatalog = null;
                var phone = Phone("Inviting phone");
                fixture.Send = async request =>
                {
                    switch (request.RequestUri.AbsolutePath)
                    {
                        case "/v2/peers":
                            lists++;
                            return JsonResponse(new { peers = new[] { phone } });
                        case "/v2/computer/catalog":
                            catalogs++;
                            sentCatalog = await request.Content.ReadAsStringAsync();
                            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                        case "/v2/computer/wakes":
                            wakes++;
                            return JsonResponse(new { localIds = Array.Empty<string>() });
                        default:
                            Assert.That(request.RequestUri.AbsolutePath, Is.EqualTo("/v2/peers/" + phone.Device.Id));
                            decisions++;
                            return new HttpResponseMessage(decisions == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent);
                    }
                };
                try
                {
                    using (var coordinator = new ComputerDirectoryCoordinator(fixture.Client, catalog, null, owner,
                        message => warnings++, peer => { confirmations++; return DialogResult.Yes; }, paired: () => paired++))
                    {
                        await coordinator.PollDirectoryAsync(CancellationToken.None);
                        await coordinator.CheckInvitationsAsync(CancellationToken.None);
                        await coordinator.PollDirectoryAsync(CancellationToken.None);
                        await coordinator.CheckInvitationsAsync(CancellationToken.None);
                        Assert.That(fixture.Client.TrustsPeer(session, phone), Is.True);
                        // The old decision must never re-pin the device after a different window revokes it.
                        await fixture.Client.PairAsync(session, phone, "revoke", CancellationToken.None);
                        await coordinator.PollDirectoryAsync(CancellationToken.None);
                        await coordinator.CheckInvitationsAsync(CancellationToken.None);
                    }
                    using (var host = new OfficialRelayHost(fixture.Client, targetStore, paths.GetConfigDirectory(), null, null, () => true, () => catalog.GetTarget("windows").Name))
                    {
                        var target = FormTestDriver.Invoke<MyCodex.Domain.Entities.RemoteServiceConfigSnapshot>(host, "Target");
                        Assert.That(target.ThisPcName, Is.EqualTo(name));
                    }
                    Assert.That(sentCatalog, Does.Contain(name));
                    Assert.That(confirmations, Is.EqualTo(1));
                    Assert.That(warnings, Is.EqualTo(1));
                    Assert.That(paired, Is.EqualTo(1), "Pairing that succeeds on the retry counts as well.");
                    Assert.That(decisions, Is.EqualTo(3));
                    Assert.That(lists, Is.EqualTo(3));
                    Assert.That(wakes, Is.EqualTo(3));
                    Assert.That(catalogs, Is.EqualTo(3));
                    Assert.That(fixture.Client.TrustsPeer(session, phone), Is.False);
                }
                finally { CloudFixture.DeleteIdentity(hostId); }
            }
        }

        [Test]
        public void AnUnansweredPromptAllowsAnotherWakeAndCannotOverrideALaterLocalRevoke()
        {
            using (var fixture = new CloudFixture())
            using (var owner = new Form())
            {
                var session = fixture.SignIn();
                var paths = new AppConfigService(Path.Combine(fixture.Root, "catalog"));
                new TargetDataMigration(paths).Run();
                var catalog = new TargetCatalogStore(paths);
                var linux = catalog.AddWsl("Linux", new MyCodex.Domain.Entities.WslAppServerConfigSnapshot { DistributionName = "Ubuntu" });
                var windowsPaths = catalog.GetPaths("windows");
                var windowsHost = new JsonRemoteServiceConfigStore(windowsPaths).LoadTargetIdentity().HostId;
                var linuxHost = new JsonRemoteServiceConfigStore(catalog.GetPaths(linux.Id)).LoadTargetIdentity().HostId;
                // Directory heartbeats need identities and sharing preferences only.
                File.WriteAllText(windowsPaths.GetAppStateFilePath(), "unreadable");
                File.WriteAllText(windowsPaths.GetAppStateFilePath() + ".bak", "unreadable");
                int wakes = 0, catalogs = 0, prompts = 0, decisions = 0;
                string[] launch = null;
                var phone = Phone("Phone");
                var launcher = new TargetWindowLauncher(catalog, "dev", catalog.GetSharedRoot(), args => launch = args, 1);
                fixture.Send = async request =>
                {
                    switch (request.RequestUri.AbsolutePath)
                    {
                        case "/v2/peers": return JsonResponse(new { peers = new[] { phone } });
                        case "/v2/computer/catalog":
                            catalogs++;
                            Assert.That(await request.Content.ReadAsStringAsync(), Does.Contain(windowsHost).And.Contain(linuxHost));
                            return new HttpResponseMessage(HttpStatusCode.NoContent);
                        case "/v2/computer/wakes":
                            wakes++;
                            return JsonResponse(new { localIds = wakes == 2 ? new[] { linuxHost } : Array.Empty<string>() });
                        default:
                            Assert.That(await request.Content.ReadAsStringAsync(), Does.Contain("\"action\":\"revoke\""));
                            decisions++;
                            return new HttpResponseMessage(HttpStatusCode.NoContent);
                    }
                };
                ComputerDirectoryCoordinator coordinator = null;
                try
                {
                    using (coordinator = new ComputerDirectoryCoordinator(fixture.Client, catalog, launcher, owner, text => { }, peer =>
                    {
                        prompts++;
                        using (var waiting = new Form()) RunInDialog(waiting, async () =>
                        {
                            await coordinator.PollDirectoryAsync(CancellationToken.None);
                            await coordinator.CheckInvitationsAsync(CancellationToken.None);
                            await fixture.Client.PairAsync(session, phone, "revoke", CancellationToken.None);
                        });
                        return DialogResult.Yes;
                    }))
                        RunInDialog(owner, async () =>
                        {
                            await coordinator.PollDirectoryAsync(CancellationToken.None);
                            await coordinator.CheckInvitationsAsync(CancellationToken.None);
                        }, modeless: true);
                    Assert.That(prompts, Is.EqualTo(1));
                    Assert.That(wakes, Is.EqualTo(2));
                    Assert.That(launch, Does.Contain(linux.Id));
                    Assert.That(catalogs, Is.EqualTo(1));
                    Assert.That(decisions, Is.EqualTo(1));
                    Assert.That(fixture.Client.TrustsPeer(session, phone), Is.False);
                }
                finally { CloudFixture.DeleteIdentity(windowsHost); CloudFixture.DeleteIdentity(linuxHost); }
            }
        }

        private static Task<MyCodex.Application.RemoteRelay.RemoteDeviceBinding> Authorized(OfficialRelayHost host,
            OfficialCloudClient.Session session, string target, OfficialCloudClient.Grant peer) =>
            FormTestDriver.Invoke<Task<MyCodex.Application.RemoteRelay.RemoteDeviceBinding>>(host, "GetAuthorizedBindingAsync", session, target, peer, CancellationToken.None);

        private static OfficialCloudClient.Grant Phone(string name) => new OfficialCloudClient.Grant
        {
            Device = new OfficialCloudClient.Device { Id = Guid.NewGuid().ToString("D"), Name = name, Platform = "android", Role = "controller", SigningKey = "sign", AgreementKey = "agree" },
            RequestId = Guid.NewGuid().ToString("D"), BindingVersion = 1, State = "incoming"
        };

        private static HttpResponseMessage JsonResponse(object data) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new JavaScriptSerializer().Serialize(data), Encoding.UTF8, "application/json")
        };

        private static async Task WaitForAsync(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.That(ready(), Is.True, "Timed out waiting for the dialog");
        }

        private static void RunInDialog(Form form, Func<Task> exercise, bool modeless = false)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-2400, -1800);
            form.ShowInTaskbar = false;
            Exception failure = null;
            form.Shown += (sender, args) => form.BeginInvoke(new Action(async () =>
            {
                try { await exercise(); }
                catch (Exception e) { failure = e; }
                finally { if (form.DialogResult == DialogResult.None) form.Close(); }
            }));
            if (modeless) System.Windows.Forms.Application.Run(form);
            else form.ShowDialog();
            Assert.That(failure, Is.Null);
        }

        [Test]
        public async Task RetriedTaskReminderPostsReadableTitleAndReply()
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                var target = Guid.NewGuid().ToString("D");
                var notice = new CloudTaskOutbox.Notice
                {
                    eventId = Guid.NewGuid().ToString("D"), sessionId = "session-a", kind = "completed",
                    mode = "coding", occurredAt = DateTime.UtcNow.ToString("o"), title = "测试会话", text = "任务已完成。"
                };
                new CloudTaskOutbox(fixture.Root).Enqueue(session.AccountId, notice);
                Dictionary<string, object> received = null;
                fixture.Send = async request =>
                {
                    Assert.That(request.RequestUri.AbsolutePath, Is.EqualTo("/v2/targets/" + target + "/events"));
                    received = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(await request.Content.ReadAsStringAsync());
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                };
                await new CloudTaskOutbox(fixture.Root).DrainAsync(session.AccountId,
                    pending => fixture.Client.ReportAsync(session, target, pending, true, CancellationToken.None), CancellationToken.None);
                Assert.That(received["title"], Is.EqualTo(notice.title));
                Assert.That(received["text"], Is.EqualTo(notice.text));
                Assert.That(received.ContainsKey("protectedPreview"), Is.False);
            }
        }

        [Test]
        public void SshSyncIsBoundToThePinnedServerAndUserEvenInSelectedMode()
        {
            using (var fixture = new CloudFixture())
            {
                fixture.SignIn();
                var ssh = new Domain.Entities.RemoteMacSshConfigSnapshot { HostName = "remote", UserName = "user", HostKeyFingerprint = "one" };
                bool Enabled() { using (var vault = new OfficialVault(fixture.Client, fixture.Root, ssh)) return vault.SyncEnabled; }
                using (var legacy = new OfficialVault(fixture.Client, fixture.Root)) legacy.UseSelectedMode();
                Assert.That(Enabled(), Is.False);
                using (var vault = new OfficialVault(fixture.Client, fixture.Root, ssh)) vault.UseSelectedMode();
                Assert.That(Enabled(), Is.True);
                ssh.HostKeyFingerprint = "two";
                Assert.That(Enabled(), Is.False);
                ssh.HostKeyFingerprint = "one";
                ssh.HostName = "new";
                Assert.That(Enabled(), Is.False);
                ssh.HostName = "remote";
                ssh.Port++;
                Assert.That(Enabled(), Is.False);
                ssh.Port--;
                ssh.UserName = "other";
                Assert.That(Enabled(), Is.False);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task VaultTombstonesPreventLegacyReuploadButAllowNewCopies(bool onlineWhenDeleted)
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                var key = fixture.Client.InstallationIdentity(new CngRemoteIdentityStore()).AgreementPublicKey;
                var state = new OfficialVault.State { VaultId = "vault", Trusted = true, EscrowKey = key };
                var row = new OfficialVault.LocalEntry { Id = "id", Name = "name", Type = "apiKey", Version = "v" };
                var host = new AuthenticationCenterClient("Test", (method, fields, token) =>
                {
                    IDictionary<string, object> reply = new Dictionary<string, object>();
                    switch (method)
                    {
                        case "status": reply.Add("vaultProtocolVersion", 1); reply.Add("guardedVaultWrites", true); break;
                        case "gui/vault/list": reply.Add("target", "t"); reply.Add("supportsSyncAll", true); reply.Add("entries", new[] { row }); break;
                        case "gui/vault/export": reply.Add("ciphertext", "test"); break;
                        case "gui/vault/describe":
                        case "gui/vault/preflight":
                            reply.Add("type", row.Type); reply.Add("id", row.Id); reply.Add("name", row.Name);
                            reply.Add("expectedVersion", row.Version); reply.Add("matchesLocal", true); reply.Add("baseUrl", null);
                            break;
                        default: Assert.Fail(method); break;
                    }
                    return Task.FromResult(reply);
                });
                var deleted = new OfficialVault.Entry { Id = "old", Version = 2, Deleted = true };
                var entries = new List<OfficialVault.Entry> { deleted };
                var writes = 0;
                fixture.Send = async req =>
                {
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(await req.Content.ReadAsStringAsync());
                    switch (body["action"])
                    {
                        case "state": return JsonResponse(state);
                        case "snapshot": return JsonResponse(new { state, entries });
                        case "write": writes++; throw new HttpRequestException("lost reply");
                        default: throw new AssertionException("unexpected request");
                    }
                };
                var token = CancellationToken.None;
                var previous = new OfficialVault.Link { EntryId = deleted.Id, Version = 1, LocalVersion = row.Version, Automatic = true };
                using (var legacy = new OfficialVault(fixture.Client))
                using (var v = new OfficialVault(fixture.Client, fixture.Root))
                {
                    await legacy.RefreshAsync(token);
                    await v.RefreshAsync(token);
                    FormTestDriver.Invoke<object>(legacy, "SaveLink", "t", row, previous);
                    await v.EnableAllAsync(host, token);
                    Assert.That((await v.SyncAllAsync(host, token)).Issues.Single().Reason, Is.EqualTo("deletedEdited"));
                    Assert.That(writes, Is.Zero);
                    FormTestDriver.Invoke<object>(v, "SaveLink", "t", row, previous);
                    if (onlineWhenDeleted) await v.SyncAllAsync(host, token);
                    var copy = new OfficialVault.Entry { Id = v.ReplacementId(deleted.Id), Version = 1, Ciphertext = "test" };
                    copy.DeviceWrap = VaultCrypto.Wrap(new byte[32], key,
                        VaultCrypto.Context("item-key", "development", session.AccountId, state.VaultId, copy.Id, "1", key));
                    entries.Add(copy);
                    Assert.That((await v.SyncAllAsync(host, token)).Issues, Is.Empty);
                    Assert.That(v.GetLink("t", row).EntryId, Is.EqualTo(copy.Id));
                    var pending = new OfficialVault.Link { EntryId = v.ReplacementId(copy.Id) };
                    try { await v.PushAsync(host, "t", row, true, token, destination: pending); Assert.Fail("Expected lost reply"); }
                    catch (HttpRequestException) { }
                    Assert.That(v.GetLink("t", row).EntryId, Is.EqualTo(pending.EntryId));
                    Assert.That(writes, Is.EqualTo(1));
                }
            }
        }

        internal sealed class CloudFixture : HttpMessageHandler
        {
            private readonly HttpClient _http;
            public string Root { get; } = Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N"));
            public OfficialCloudClient Client { get; }
            public Func<HttpRequestMessage, Task<HttpResponseMessage>> Send { get; set; }

            public CloudFixture()
            {
                _http = new HttpClient(this, false);
                Client = new OfficialCloudClient(Root, "http://127.0.0.1", true, _http);
            }

            public OfficialCloudClient.Session SignIn()
            {
                var session = new OfficialCloudClient.Session { AccountId = Guid.NewGuid().ToString("D"), DeviceId = Guid.NewGuid().ToString("D"), AccessToken = "fixture" };
                var directory = Directory.CreateDirectory(Path.Combine(Root, "cloud-v2", "development"));
                File.WriteAllBytes(Path.Combine(directory.FullName, "session.dpapi"), ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(session)), Encoding.UTF8.GetBytes("development"), DataProtectionScope.CurrentUser));
                return session;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Send(request);

            public static void DeleteIdentity(string id)
            {
                foreach (var name in new[] { CngRemoteIdentityStore.GetSigningKeyName(id), CngRemoteIdentityStore.GetAgreementKeyName(id) })
                    if (CngKey.Exists(name)) using (var key = CngKey.Open(name)) key.Delete();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _http.Dispose();
                    var idFile = Path.Combine(Root, "cloud-v2", "development", "installation.id");
                    if (File.Exists(idFile))
                        DeleteIdentity(File.ReadAllText(idFile));
                    if (Directory.Exists(Root)) Directory.Delete(Root, true);
                }
                base.Dispose(disposing);
            }
        }

        private static bool DispatchDialogKey(Form form, Keys key)
        {
            return FormTestDriver.Invoke<bool>(form.ActiveControl ?? form, "ProcessDialogKey", key);
        }

        [TestCase(HttpStatusCode.NoContent, "Vault.Create")]
        [TestCase(HttpStatusCode.OK, "Vault.SyncPin")]
        [TestCase(HttpStatusCode.ServiceUnavailable, "Vault.Refresh")]
        public void VaultFocusesReadableLoadingStatusThenFirstAction(HttpStatusCode status, string firstAction)
        {
            using (var fixture = new CloudFixture())
            {
                fixture.SignIn();
                var response = new TaskCompletionSource<HttpResponseMessage>();
                fixture.Send = request => response.Task;
                using (var vault = new OfficialVault(fixture.Client))
                using (var form = new CredentialVaultForm(vault, null, "WSL Ubuntu"))
                {
                    RunInDialog(form, async () =>
                    {
                        try
                        {
                            var loading = FormTestDriver.Field<TextBox>(form, "_status");
                            Assert.That(loading.ReadOnly && loading.Focused, Is.True);
                            Assert.That(loading.Text, Is.EqualTo(UiLocalization.Text("Vault.Loading")));
                            DispatchDialogKey(form, Keys.Tab);
                            DispatchDialogKey(form, Keys.Shift | Keys.Tab);
                            Assert.That(loading.Focused, Is.True);
                            response.SetResult(status == HttpStatusCode.OK
                                ? JsonResponse(new { vaultId = "fixture", trusted = false })
                                : status == HttpStatusCode.NoContent ? JsonResponse(new {vaultId=""}) : new HttpResponseMessage(status));
                            await WaitForAsync(() => !FormTestDriver.Field<bool>(form, "_busy"));
                            Assert.That(form.ActiveControl.Tag, Is.EqualTo(firstAction));
                            DispatchDialogKey(form, Keys.Escape);
                            Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Cancel));
                        }
                        finally { response.TrySetCanceled(); }
                    });
                }
            }
        }

        [Test]
        public void VaultEscapeDuringInitialLoadClosesAfterCancellingTheRequest()
        {
            using (var fixture = new CloudFixture())
            {
                fixture.SignIn();
                var pending = new TaskCompletionSource<HttpResponseMessage>();
                fixture.Send = request => pending.Task;
                using (var vault = new OfficialVault(fixture.Client))
                using (var form = new CredentialVaultForm(vault, null, "WSL Ubuntu"))
                {
                    RunInDialog(form, async () =>
                    {
                        try
                        {
                            Assert.That(DispatchDialogKey(form, Keys.Escape), Is.True);
                            await WaitForAsync(() => FormTestDriver.Field<CancellationTokenSource>(form, "_lifetime").IsCancellationRequested);
                        }
                        finally { pending.TrySetCanceled(); }
                    });
                    Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Cancel));
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SyncSetupRequiresMatchingPinAndDoesNotUploadByDefault(bool failRefresh)
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                OfficialVault.State state = null;
                int creates = 0, unexpectedRequests = 0;
                fixture.Send = async request =>
                {
                    var path = request.RequestUri.AbsolutePath;
                    if (path == "/v2/credential-sync") {
                        var req=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
                        switch ((string)req["action"]) {
                        case "state":
                            if (state != null && failRefresh) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                            return JsonResponse(state ?? new OfficialVault.State());
                        case "create":
                            creates++;
                            var fields=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>((string)req["payload"]);
                            Assert.That(fields["pin"],Is.EqualTo("012345"));
                            state=new OfficialVault.State { VaultId=Guid.NewGuid().ToString("D"),Trusted=true };
                            return new HttpResponseMessage(HttpStatusCode.NoContent);
                        case "snapshot":
                            var entry = new OfficialVault.Entry { Id = "legacy-entry", Version = 1, Ciphertext = "fixture" };
                            var deviceKey = fixture.Client.InstallationIdentity(new CngRemoteIdentityStore()).AgreementPublicKey;
                            entry.DeviceWrap = VaultCrypto.Wrap(new byte[32], deviceKey,
                                VaultCrypto.Context("item-key", "development", session.AccountId, state.VaultId, entry.Id, "1", deviceKey));
                            return JsonResponse(new { state, entries = new[] { entry }, members = new Dictionary<string,string>() });
                        }
                    }
                    if (path == "/v2/devices" && request.Method == HttpMethod.Get)
                        return JsonResponse(new { devices = new object[0] });
                    unexpectedRequests++;
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                };
                var auth = new AuthenticationCenterClient("Test", (method, fields, token) =>
                {
                    IDictionary<string, object> reply = new Dictionary<string, object>();
                    if (method == "status") { reply.Add("vaultProtocolVersion", 1); reply.Add("guardedVaultWrites", true); }
                    else if (method == "gui/vault/list")
                    {
                        reply.Add("target", "test");
                        reply.Add("entries", new[] {
                            new { type = "apiKey", id = "a", name = "test API", kind = "api" },
                            new { type = "oauthBackup", id = "b", name = "test login", kind = "oauth" }
                        });
                    }
                    else if (method == "gui/vault/describe")
                        reply = new Dictionary<string,object> { { "type", "oauthBackup" }, { "name", "test login" }, { "kind", "codex_oauth" } };
                    else unexpectedRequests++;
                    return Task.FromResult(reply);
                });
                using (var vault = new OfficialVault(fixture.Client))
                using (var reader = new FeedbackReader())
                using (var form = new CredentialVaultForm(vault, auth, "WSL Ubuntu", reader: reader))
                {
                    RunInDialog(form, async () =>
                    {
                        Func<bool> idle = () => !FormTestDriver.Field<bool>(form, "_busy");
                        await WaitForAsync(idle);
                        FormTestDriver.Field<Button>(form, "_create").PerformClick();
                        await WaitForAsync(idle);
                        var pin=FormTestDriver.Field<TextBox>(form,"_pin");
                        Assert.That(pin.Focused && pin.UseSystemPasswordChar,Is.True);
                        pin.Text = "42";
                        FormTestDriver.Field<Button>(form, "_applyPin").PerformClick();
                        await WaitForAsync(idle);
                        Assert.That(pin.Focused && pin.SelectionLength == 2, Is.True);
                        reader.Check(UiLocalization.Text("Vault.PinFormat"));
                        pin.Text="012345";
                        FormTestDriver.Field<TextBox>(form,"_repeat").Text=pin.Text;
                        FormTestDriver.Field<Button>(form,"_applyPin").PerformClick();
                        await WaitForAsync(idle);
                        var result = UiLocalization.Text("Vault.Enabled");
                        if (failRefresh)
                        {
                            result += " " + UiLocalization.Text("Vault.RefreshFailed");
                            Assert.That(FormTestDriver.Field<TextBox>(form, "_status").Text, Is.EqualTo(result));
                            Assert.That(pin.Text, Is.Empty);
                            Assert.That(creates, Is.EqualTo(1));
                            reader.Check(UiLocalization.Text("Vault.PinFormat"), result);
                            failRefresh = false;
                            FormTestDriver.Field<Button>(form, "_refresh").PerformClick();
                            await WaitForAsync(idle);
                        }
                        reader.Check(UiLocalization.Text("Vault.PinFormat"), result);
                        FormTestDriver.Field<Button>(form,"_openBackup").PerformClick();
                        await WaitForAsync(idle);
                        var local = FormTestDriver.Field<ComboBox>(form, "_local");
                        var automatic = FormTestDriver.Field<CheckBox>(form, "_automatic");
                        Assert.That(creates, Is.EqualTo(1));
                        Assert.That(local.Focused, Is.True);
                        Assert.That(local.AccessibleName, Does.Contain("WSL Ubuntu"));
                        Assert.That(local.Items.Count, Is.EqualTo(1));
                        Assert.That(local.SelectedItem.ToString(), Does.Contain("test API"));
                        Assert.That(automatic.Visible && !automatic.Checked, Is.True);
                        var advanced = FormTestDriver.Field<Button>(form, "_openSecurity");
                        var rotate = FormTestDriver.Field<Button>(form, "_changePin");
                        Assert.That(rotate.Visible, Is.False);
                        DispatchDialogKey(form,Keys.Escape);
                        await WaitForAsync(idle);
                        FormTestDriver.Field<Button>(form, "_openRestore").PerformClick();
                        await WaitForAsync(idle);
                        var downloads = FormTestDriver.Field<FlowLayoutPanel>(form, "_downloads");
                        Assert.That(downloads.Visible, Is.True);
                        var remote = FormTestDriver.Field<ComboBox>(form, "_remote");
                        Assert.That(remote.AccessibleName, Does.Contain("WSL Ubuntu"));
                        Assert.That(remote.SelectedItem.ToString(), Is.EqualTo(string.Format(UiLocalization.Text("Vault.LegacyBackup"), "test login")));
                        Assert.That(FormTestDriver.Field<Button>(form, "_restore").Enabled, Is.False);
                        Assert.That(FormTestDriver.Field<Button>(form, "_remove").Enabled, Is.True);
                        Assert.That(FormTestDriver.Field<CheckBox>(form, "_restoreAutomatic").Visible, Is.False);
                        DispatchDialogKey(form, Keys.Escape);
                        await WaitForAsync(idle);
                        Assert.That(local.SelectedIndex, Is.Zero);
                        Assert.That(FormTestDriver.Field<Button>(form, "_openRestore").Focused, Is.True);
                        advanced.PerformClick();
                        await WaitForAsync(idle);
                        Assert.That(rotate.Visible, Is.True);
                        Assert.That(unexpectedRequests, Is.Zero, "setup and navigation must never transfer credentials");
                    });
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SlowOpeningRefreshAllowsTabAndEscape(bool closeWhileLoading)
        {
            var root = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N")));
            var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            server.Start();
            try
            {
                int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
                var cloud = new OfficialCloudClient(root.FullName, "http://127.0.0.1:" + port, true);
                var session = Directory.CreateDirectory(Path.Combine(root.FullName, "cloud-v2", "development"));
                var data = Encoding.UTF8.GetBytes("{\"AccountId\":\"test-account\",\"AccessToken\":\"test-token\"}");
                File.WriteAllBytes(Path.Combine(session.FullName, "session.dpapi"),
                    ProtectedData.Protect(data, Encoding.UTF8.GetBytes("development"), DataProtectionScope.CurrentUser));
                var accepted = server.AcceptTcpClientAsync();
                using (var form = new ComputerPairingForm(cloud))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-2400, -1800);
                    form.ShowInTaskbar = false;
                    Exception error = null;
                    form.Shown += (s, e) => form.BeginInvoke(new Action(async () =>
                    {
                        try
                        {
                            Assert.That(await Task.WhenAny(accepted, Task.Delay(4000)), Is.SameAs(accepted));
                            using (var socket = await accepted)
                            {
                                var phones = FormTestDriver.Field<ComboBox>(form, "_phones");
                                Assert.That(phones.Focused, Is.True);
                                DispatchDialogKey(form, Keys.Tab);
                                var status = FormTestDriver.Field<TextBox>(form, "_status");
                                Assert.That(status.ReadOnly && status.Focused, Is.True);
                                Assert.That(status.Text, Is.EqualTo(UiLocalization.Text("Cloud.LoadingPhones")));
                                if (!closeWhileLoading)
                                {
                                    var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 12\r\nConnection: close\r\n\r\n{\"peers\":[]}");
                                    await socket.GetStream().WriteAsync(response, 0, response.Length);
                                    var deadline = DateTime.UtcNow.AddSeconds(3);
                                    while (FormTestDriver.Field<bool>(form, "_busy") && DateTime.UtcNow < deadline) await Task.Delay(20);
                                    Assert.That(FormTestDriver.Field<bool>(form,"_busy"),Is.False);
                                    Assert.That(status.Focused, Is.True);
                                    Assert.That(status.Text, Is.EqualTo(UiLocalization.Text("Cloud.NoPhones")));
                                    DispatchDialogKey(form, Keys.Shift | Keys.Tab);
                                    Assert.That(phones.Focused, Is.True);
                                }
                                DispatchDialogKey(form, Keys.Escape);
                                Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Cancel));
                            }
                        }
                        catch (Exception ex) { error = ex; }
                        finally { if (form.DialogResult == DialogResult.None) form.Close(); }
                    }));
                    form.ShowDialog();
                    Assert.That(error, Is.Null);
                }
            }
            finally { server.Stop(); root.Delete(true); }
        }
    }
}
