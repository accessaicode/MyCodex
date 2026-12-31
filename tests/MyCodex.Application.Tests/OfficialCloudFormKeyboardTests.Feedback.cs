using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class OfficialCloudFormKeyboardTests
    {
        internal sealed class FeedbackReader : IScreenReaderService
        {
            private readonly List<string> _spoken = new List<string>();
            private bool _interrupted;

            public bool IsAvailable => true;
            public bool IsInitialized => true;
            public string LastError => null;
            public bool IsReaderRunning() => true;
            public int GetReaderState() => 4;
            public bool EnsureInitialized() => true;
            public bool Stop(bool useSlave) => _interrupted = true;
            public void Dispose() { }

            public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
            {
                _interrupted |= !useSlave || !append || !allowBreak;
                _spoken.Add(text);
                return true;
            }

            public void Check(params string[] expected)
            {
                Assert.That(_interrupted, Is.False);
                Assert.That(_spoken, Is.EqualTo(expected));
            }
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void CheckoutStaysQuietUntilResultAndReturnsOnlyAfterConfirmedPayment(bool paid, bool wrongMethod)
        {
            using (var fixture = new CloudFixture())
            using (var reader = new FeedbackReader())
            using (var form = new MembershipCheckoutForm(fixture.Client, fixture.SignIn(), reader))
            {
                var created = new TaskCompletionSource<HttpResponseMessage>();
                var lookup = new TaskCompletionSource<HttpResponseMessage>();
                var scan = FormTestDriver.Field<TextBox>(form, "_scanStatus");
                int orderRequests = 0;
                fixture.Send = request =>
                {
                    if (request.RequestUri.AbsolutePath == "/v2/billing/plans")
                        return Task.FromResult(JsonResponse(new { paymentEnabled = true, termsVersion = "test", termsText = "Terms",
                            plans = new[] { new { code = "test", priceYuan = "49", durationDays = 365, eligible = true } } }));
                    if (request.RequestUri.AbsolutePath != "/v2/billing/orders") return lookup.Task;
                    orderRequests++;
                    return created.Task;
                };
                string notice = null;
                RunInDialog(form, async () =>
                {
                    var terms = FormTestDriver.Field<CheckBox>(form, "_termsCheck");
                    var pay = FormTestDriver.Field<Button>(form, "_createOrderButton");
                    await WaitForAsync(() => terms.Enabled);
                    terms.Checked = true;
                    pay.PerformClick();
                    pay.PerformClick();
                    reader.Check();
                    Assert.That(orderRequests, Is.EqualTo(1));
                    if (!paid)
                    {
                        created.SetResult(wrongMethod
                            ? JsonResponse(new { payMethod = "alipay_qr", qr = "https://example.test/wrong" })
                            : new HttpResponseMessage(HttpStatusCode.BadGateway)
                            { Content = JsonResponse(new { error = "payment_gateway_error" }).Content });
                        var error = FormTestDriver.Field<TextBox>(form, "_orderStatus");
                        await WaitForAsync(() => error.Focused && pay.Enabled);
                        Assert.That(error.Text, Is.Not.Empty);
                        Assert.That(scan.Visible, Is.False);
                        Assert.That(form.MembershipActivated, Is.False);
                        reader.Check(error.Text);
                        return;
                    }

                    var now = DateTimeOffset.UtcNow;
                    created.SetResult(JsonResponse(new { outTradeNo = "fixture", payMethod = "qr", amountYuan = "49", qr = "https://example.test/qr",
                        serverTime = now.ToString("o"), expiresAt = now.AddMinutes(10).ToString("o") }));
                    await WaitForAsync(() => scan.Focused);
                    notice = scan.Text;
                    reader.Check(notice);
                    lookup.SetResult(JsonResponse(new { order = new { status = "paid" }, membership = new { active = true } }));
                    await WaitForAsync(() => form.MembershipActivated);
                });
                if (paid)
                {
                    Assert.That(form.DialogResult, Is.EqualTo(DialogResult.OK));
                    reader.Check(notice, UiLocalization.Text("Membership.Activated"));
                }
            }
        }

        [Test]
        public void ResetCannotReuseRegistrationCodeOrSendDuringTheSameCooldown()
        {
            using (var fixture = new CloudFixture())
            using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
            using (var reader = new FeedbackReader())
            using (var form = new OfficialCloudForm(host, null, reader))
            {
                int requests = 0;
                fixture.Send = request =>
                {
                    requests++;
                    return Task.FromResult(JsonResponse(new { challengeId = "registration" }));
                };
                RunInDialog(form, async () =>
                {
                    FormTestDriver.Field<Button>(form, "_register").PerformClick();
                    var contact = FormTestDriver.Field<TextBox>(form, "_email");
                    var request = FormTestDriver.Field<Button>(form, "_request");
                    var code = FormTestDriver.Field<TextBox>(form, "_code");
                    contact.Text = "fixture@example.test";
                    request.PerformClick();
                    await WaitForAsync(() => code.Focused);
                    DispatchDialogKey(form, Keys.Escape);
                    FormTestDriver.Field<Button>(form, "_recover").PerformClick();
                    Assert.That(request.Enabled, Is.False);
                    request.PerformClick();
                    code.Text = "012345";
                    FormTestDriver.Field<TextBox>(form, "_password").Text = "fixture-password";
                    FormTestDriver.Field<Button>(form, "_login").PerformClick();
                    Assert.That(contact.Focused, Is.True);
                    Assert.That(requests, Is.EqualTo(1));
                    reader.Check(UiLocalization.Text("Cloud.CodeSent"), FormTestDriver.Field<Label>(form, "_status").Text);
                });
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InvitationRequiresVerifiedGrantBeforeTrustingDevice(bool confirmGrant)
        {
            using (var fixture = new CloudFixture())
            using (var reader = new FeedbackReader())
            using (var form = new ComputerPairingForm(fixture.Client, reader))
            {
                var session = fixture.SignIn();
                var phone = Phone("test");
                phone.RequestId = null;
                phone.State = "new";
                int invitations = 0;
                fixture.Send = request =>
                {
                    if (request.Method == HttpMethod.Post)
                    {
                        invitations++;
                        phone.RequestId = Guid.NewGuid().ToString("D");
                        phone.State = "outgoing";
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                    }
                    if (invitations > 0 && !confirmGrant)
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                    return Task.FromResult(JsonResponse(new { peers = new[] { phone } }));
                };
                RunInDialog(form, async () =>
                {
                    var action = FormTestDriver.Field<Button>(form, "_action");
                    await WaitForAsync(() => action.Enabled);
                    action.PerformClick();
                    await WaitForAsync(() => !FormTestDriver.Field<bool>(form, "_applying"));
                    Assert.That(invitations, Is.EqualTo(1));
                    Assert.That(fixture.Client.TrustsPeer(session, phone), Is.EqualTo(confirmGrant));
                    var message = UiLocalization.Text(confirmGrant ? "Cloud.Invited" : "Cloud.InvitationUnconfirmed");
                    reader.Check(message);
                    if (!confirmGrant) return;
                    phone.State = "approved";
                    await FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    await FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    reader.Check(message, UiLocalization.Text("Cloud.Paired"));
                });
            }
        }

        [Test]
        public void ConnectionRefreshRecoversWithoutRepeatingAnAcceptedRequest()
        {
            using (var fixture = new CloudFixture())
            using (var reader = new FeedbackReader())
            using (var form = new ComputerPairingForm(fixture.Client, reader))
            {
                fixture.SignIn();
                var phone = Phone("test");
                bool fail = true;
                int mutations = 0;
                fixture.Send = request =>
                {
                    if (request.Method == HttpMethod.Post)
                    {
                        mutations++;
                        phone.State = "approved";
                        fail = true;
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                    }
                    if (fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                    return Task.FromResult(JsonResponse(new { peers = new[] { phone } }));
                };
                RunInDialog(form, async () =>
                {
                    var status = FormTestDriver.Field<TextBox>(form, "_status");
                    await WaitForAsync(() => FormTestDriver.Field<bool>(form, "_refreshFailed"));
                    var firstError = status.Text;
                    await FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    reader.Check(firstError);
                    fail = false;
                    await FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    Assert.That(status.Text, Is.Empty);
                    FormTestDriver.Field<Button>(form, "_action").PerformClick();
                    await WaitForAsync(() => !FormTestDriver.Field<bool>(form, "_applying"));
                    var message = UiLocalization.Text("Cloud.PairRefreshFailed");
                    Assert.That(status.Text, Is.EqualTo(message));
                    fail = false;
                    await FormTestDriver.Invoke<Task>(form, "RefreshAsync");
                    Assert.That(status.Text, Is.Empty);
                    Assert.That(mutations, Is.EqualTo(1));
                    reader.Check(firstError, message);
                });
            }
        }

        [TestCase("zh-CN")]
        [TestCase("en-US")]
        public void SmallAccountDialogKeepsLabelsAndErrorTextVisible(string language)
        {
            var culture = System.Threading.Thread.CurrentThread.CurrentUICulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(language);
                using (var fixture = new CloudFixture())
                using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, null))
                {
                    RunInDialog(form, () =>
                    {
                        form.Size = form.MinimumSize;
                        FormTestDriver.Field<Button>(form, "_register").PerformClick();
                        var contact = FormTestDriver.Field<TextBox>(form, "_email");
                        contact.Text = "invalid";
                        DispatchDialogKey(form, Keys.Tab);
                        var request = FormTestDriver.Field<Button>(form, "_request");
                        Assert.That(request.Focused, Is.True);
                        request.PerformClick();
                        Assert.That(contact.Focused, Is.True);
                        var label = FormTestDriver.Field<Label>(form, "_passwordLabel");
                        var password = FormTestDriver.Field<TextBox>(form, "_password");
                        var code = FormTestDriver.Field<TextBox>(form, "_code");
                        Assert.That(code.UseSystemPasswordChar, Is.False, "Screen readers must be able to review the verification code.");
                        Assert.That(code.PasswordChar, Is.EqualTo('\0'));
                        Assert.That(password.UseSystemPasswordChar, Is.True);
                        Assert.That(label.Right, Is.LessThanOrEqualTo(password.Left));
                        Assert.That(label.Text, Is.EqualTo(password.AccessibleName));
                        var status = FormTestDriver.Field<Label>(form, "_status");
                        Assert.That(status.Text, Is.EqualTo(UiLocalization.Text("Cloud.InvalidContact")));
                        Assert.That(status.Visible && status.Parent.ClientRectangle.Contains(status.Bounds), Is.True);
                        return Task.CompletedTask;
                    });
                }
            }
            finally { System.Threading.Thread.CurrentThread.CurrentUICulture = culture; }
        }

        [TestCase("_register")]
        [TestCase("_recover")]
        public void ContactCodePasswordOrderMatchesValidationAndPreservesInput(string entry)
        {
            using (var fixture = new CloudFixture())
            using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
            using (var reader = new FeedbackReader())
            using (var form = new OfficialCloudForm(host, null, reader))
            {
                int requests = 0;
                fixture.Send = request =>
                {
                    requests++;
                    return Task.FromResult(request.RequestUri.AbsolutePath.EndsWith("/request", StringComparison.Ordinal)
                        ? JsonResponse(new { challengeId = "challenge" })
                        : new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") });
                };
                RunInDialog(form, async () =>
                {
                    FormTestDriver.Field<Button>(form, entry).PerformClick();
                    var contact = FormTestDriver.Field<TextBox>(form, "_email");
                    var request = FormTestDriver.Field<Button>(form, "_request");
                    var code = FormTestDriver.Field<TextBox>(form, "_code");
                    var password = FormTestDriver.Field<TextBox>(form, "_password");
                    var submit = FormTestDriver.Field<Button>(form, "_login");
                    Assert.That(contact.Focused, Is.True);
                    contact.Text = "fixture@example.test";
                    foreach (var control in new Control[] { request, code, password, submit })
                    {
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(control.Focused, Is.True, control.AccessibleName);
                    }
                    Assert.That(contact.Top < request.Top && request.Top < code.Top && code.Top < password.Top, Is.True);
                    submit.PerformClick();
                    Assert.That(request.Focused, Is.True);
                    Assert.That(requests, Is.Zero);
                    request.PerformClick();
                    await WaitForAsync(() => code.Focused);
                    code.Text = "12345x";
                    submit.PerformClick();
                    Assert.That(code.Focused && code.SelectionLength == 6, Is.True);
                    code.Text = "012345";
                    submit.PerformClick();
                    Assert.That(password.Focused, Is.True);
                    password.Text = "fixture-password";
                    DispatchDialogKey(form, Keys.Enter);
                    await WaitForAsync(() => requests == 2 && code.Focused);
                    Assert.That(code.SelectionLength, Is.EqualTo(6));
                    Assert.That(password.Text, Is.EqualTo("fixture-password"));
                    reader.Check(UiLocalization.Text("Cloud.NeedCode"), UiLocalization.Text("Cloud.CodeSent"),
                        UiLocalization.Text("Cloud.EnterCode"), UiLocalization.Text("Cloud.PasswordTooShort"),
                        UiLocalization.Text("Cloud.InvalidCode"));
                    contact.Text = "other@example.test";
                    Assert.That(code.Text, Is.Empty);
                    Assert.That(request.Enabled, Is.True);
                });
            }
        }

        [Test]
        public void PasswordChangeWithOneContactSkipsSelectorAndNeverReadsTheAddress()
        {
            using (var fixture = new CloudFixture())
            using (var reader = new FeedbackReader())
            {
                fixture.SignIn();
                fixture.Send = request => Task.FromResult(request.RequestUri.AbsolutePath == "/v2/account"
                    ? JsonResponse(new { email = "fixture@example.test" })
                    : JsonResponse(new { challengeId = "fake-code" }));
                using (var host = new OfficialRelayHost(fixture.Client, null, fixture.Root, null, null))
                using (var form = new OfficialCloudForm(host, null, reader))
                {
                    RunInDialog(form, async () =>
                    {
                        FormTestDriver.Field<Button>(form, "_security").PerformClick();
                        FormTestDriver.Field<Button>(form, "_managePassword").PerformClick();
                        var request = FormTestDriver.Field<Button>(form, "_request");
                        await WaitForAsync(() => request.Focused);
                        Assert.That(FormTestDriver.Field<ComboBox>(form, "_delivery").Visible, Is.False);
                        Assert.That(FormTestDriver.Field<TextBox>(form, "_email").Text, Is.EqualTo("f***@example.test"));
                        request.PerformClick();
                        await WaitForAsync(() => FormTestDriver.Field<TextBox>(form, "_code").Focused);
                        reader.Check(UiLocalization.Text("Cloud.CodeSent"));
                        DispatchDialogKey(form, Keys.Tab);
                        Assert.That(FormTestDriver.Field<TextBox>(form, "_password").Focused, Is.True);
                    });
                }
            }
        }

        [Test]
        public async Task CooldownFollowsContactButVerificationStaysScopedToPurposeAndAccount()
        {
            using (var fixture = new CloudFixture())
            {
                var session = fixture.SignIn();
                fixture.Send = request => Task.FromResult(JsonResponse(new { challengeId = "offline-code" }));
                const string phone = "13800000001";
                await fixture.Client.RequestCodeAsync(phone, default, "bindPhone", session);
                Assert.That(fixture.Client.ResendSeconds("+86" + phone), Is.InRange(1, 60));
                Assert.That(fixture.Client.ResendSeconds("other@example.test"), Is.Zero);
                Assert.That(fixture.Client.GetSentCode(phone, "reset"), Is.Null);
                Assert.That(fixture.Client.GetSentCode(phone, "bindPhone", new OfficialCloudClient.Session { AccountId = "other" }), Is.Null);
                Assert.That(fixture.Client.GetSentCode("0086" + phone, "bindPhone", session)?.ChallengeId, Is.EqualTo("offline-code"));
            }
        }
    }
}
