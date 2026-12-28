using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.AppServer;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void UserCenter_ChoosesTheWindowFromAFreshReadBeforeStartupLoadsTheState(bool cachedApi)
        {
            using (var fixture = new TargetFormFixture())
            {
                // Regression: an empty or stale cache used to open provider usage for a ChatGPT account.
                FormTestDriver.SetField(fixture.Form, "_authenticationState", cachedApi ? new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "apikey" } : null);
                var state = new AppServerAuthenticationState { HasAccount = true, IsAuthenticated = true, AuthMode = "chatgpt" };
                fixture.Client.ReadAuthentication = () => Task.FromResult(state);
                var opened = OpenUserCenter(fixture, true);
                Assert.That(opened, Is.InstanceOf<UserCenterForm>());
                Assert.That(FormTestDriver.Field<AppServerAuthenticationState>(fixture.Form, "_authenticationState"), Is.SameAs(state));
            }
        }

        [Test]
        public void UserCenter_StaleChatGptCacheOpensProviderUsageAfterAFreshRead()
        {
            using (var fixture = new TargetFormFixture())
            {
                FormTestDriver.SetField(fixture.Form, "_authenticationState", new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "chatgpt" });
                var state = new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "apikey" };
                fixture.Client.ReadAuthentication = () => Task.FromResult(state);
                Assert.That(OpenUserCenter(fixture, true), Is.InstanceOf<ProviderUsageForm>());
                Assert.That(FormTestDriver.Field<AppServerAuthenticationState>(fixture.Form, "_authenticationState"), Is.SameAs(state));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UserCenter_ExternalProviderWithoutAnOpenAiAccountOpensProviderUsage(bool connected)
        {
            using (var fixture = new TargetFormFixture())
            {
                // A custom endpoint can have an API key while account/read reports no OpenAI account.
                var state = AppServerAccountConfigMapper.BuildAuthenticationState(new Dictionary<string, object>
                {
                    ["account"] = null, ["requiresOpenaiAuth"] = false
                });
                Assert.That(state.IsAuthenticated, Is.False);
                FormTestDriver.SetField(fixture.Form, "_authenticationState", connected ? null : state);
                fixture.Client.ReadAuthentication = () => Task.FromResult(state);
                Assert.That(OpenUserCenter(fixture, connected), Is.InstanceOf<ProviderUsageForm>());
                if (!connected) Assert.That(fixture.Client.ConnectCalls, Is.Zero);
            }
        }

        [TestCase(true)]
        [TestCase(null)]
        public void UserCenter_SignedOutOrIncompleteAccountReadDoesNotSelectProviderUsage(bool? requiresAuth)
        {
            var reply = new Dictionary<string, object> { ["account"] = null };
            if (requiresAuth.HasValue) reply["requiresOpenaiAuth"] = requiresAuth.Value;
            Assert.That(UserCenterForm.IsKnownApiProvider(AppServerAccountConfigMapper.BuildAuthenticationState(reply)), Is.False);
        }

        [Test]
        public void UserCenter_KnownApiProviderOpensUsageWithoutAppServerWhenDisconnected()
        {
            using (var fixture = new TargetFormFixture())
            {
                FormTestDriver.SetField(fixture.Form, "_authenticationState", new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "apikey" });
                var reads = 0;
                fixture.Client.ReadAuthentication = () => { reads++; return Task.FromResult<AppServerAuthenticationState>(null); };
                Assert.That(OpenUserCenter(fixture, false), Is.InstanceOf<ProviderUsageForm>());
                Assert.That(fixture.Client.ConnectCalls, Is.EqualTo(0));
                Assert.That(reads, Is.EqualTo(0));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UserCenter_UnreadableStateOpensUserCenterInsteadOfGuessingProviderUsage(bool cachedApi)
        {
            using (var fixture = new TargetFormFixture())
            {
                Assert.That(UserCenterForm.IsKnownApiProvider(new AppServerAuthenticationState()), Is.False);
                FormTestDriver.SetField(fixture.Form, "_authenticationState",
                    cachedApi ? new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "apikey" } : null);
                var reads = 0;
                // Only the menu's read fails; User Center's own refresh then succeeds.
                fixture.Client.ReadAuthentication = () => ++reads == 1
                    ? Task.FromException<AppServerAuthenticationState>(new InvalidOperationException("Synthetic read failure"))
                    : Task.FromResult(new AppServerAuthenticationState { IsAuthenticated = true, AuthMode = "chatgpt" });
                Assert.That(OpenUserCenter(fixture, true), Is.InstanceOf<UserCenterForm>());
                Assert.That(reads, Is.EqualTo(2));
            }
        }

        // Clicks the menu, closes the first dialog the click opens and returns it.
        private static Form OpenUserCenter(TargetFormFixture fixture, bool connected)
        {
            var previous = Environment.GetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH");
            Environment.SetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH", Path.Combine(fixture.Root, "missing-backend.exe"));
            fixture.Client.Connect = () => Task.CompletedTask;
            FormTestDriver.SetField(fixture.Form, "_connectionStatus", FormTestDriver.InvokeStatic<string>(typeof(MainForm),
                connected ? "GetConnectionStatusConnectedText" : "GetConnectionStatusDisconnectedText"));
            Form opened = null;
            Exception failure = null;
            var elapsed = Stopwatch.StartNew();
            try
            {
                using (var timer = new Timer { Interval = 10 })
                {
                    timer.Tick += (sender, args) =>
                    {
                        var dialog = System.Windows.Forms.Application.OpenForms.Cast<Form>()
                            .FirstOrDefault(form => form.Owner == fixture.Form && (form is UserCenterForm || form is ProviderUsageForm));
                        try
                        {
                            if (elapsed.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("User Center did not open in the isolated UI test.");
                            if (dialog == null || !dialog.Visible) return;
                            // The timer can see a visible dialog before Shown starts its first refresh.
                            if (dialog is UserCenterForm && (FormTestDriver.Field<bool>(dialog, "_isRefreshing") ||
                                string.IsNullOrEmpty(FormTestDriver.Field<Label>(dialog, "_statusLabel").Text))) return;
                            opened = opened ?? dialog;
                            dialog.Close();
                        }
                        catch (Exception error)
                        {
                            failure = error;
                            dialog?.Close();
                        }
                    };
                    timer.Start();
                    var menu = FormTestDriver.Field<MenuItem>(fixture.Form, "_userCenterMenuItem");
                    menu.PerformClick();
                    PumpUntil(() => (opened != null && menu.Enabled) || failure != null);
                    Assert.That(failure, Is.Null);
                }
            }
            finally { Environment.SetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH", previous); }
            return opened;
        }
    }
}
