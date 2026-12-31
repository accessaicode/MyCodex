using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.Instances;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [NonParallelizable]
    public sealed class PhoneWakeTests
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string TestAccount = "wake-test";
        private string _registryPath;
        private RegistryKey _registry;
        private string _installation;
        private List<string> _started;

        [SetUp]
        public void SetUp()
        {
            _registryPath = @"Software\MyCodex.Tests." + Guid.NewGuid().ToString("N");
            _registry = Registry.CurrentUser.CreateSubKey(_registryPath);
            _installation = Path.Combine(TestContext.CurrentContext.WorkDirectory, "phone-wake-" + Guid.NewGuid().ToString("N"));
            _started = new List<string>();
        }

        [TearDown]
        public void TearDown()
        {
            _registry.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_registryPath, false);
        }

        private PhoneWakeStartup Startup(string channel = "Stable", string installation = null, Action<string> start = null) =>
            FormTestDriver.Create<PhoneWakeStartup>(_registry, Path.Combine(installation ?? _installation, "MyCodex.exe"),
                channel, start ?? _started.Add);

        private string[] RunCommands()
        {
            using (var run = _registry.OpenSubKey(RunKey))
                return run == null ? new string[0] : run.GetValueNames().Select(name => (string)run.GetValue(name)).ToArray();
        }

        [Test]
        public void TheChoiceIsUnsetUntilTheUserDecidesAndControlsTheSignInStart()
        {
            var startup = Startup();
            Assert.That(startup.Enabled, Is.Null);
            startup.EnsureStarted();
            Assert.That(_started, Is.Empty);

            startup.SetEnabled(true, TestAccount);
            Assert.That(startup.Enabled, Is.True);
            Assert.That(RunCommands(), Is.EqualTo(new[] { "\"" + Path.Combine(_installation, "MyCodex.exe") + "\" --phone-wake-helper --channel Stable" }));
            Assert.That(_started, Is.EqualTo(new[] { "--phone-wake-helper --channel Stable" }));
            Assert.That(Startup("Dev").Enabled, Is.Null, "Another channel decides for itself.");

            startup.SetEnabled(false, TestAccount);
            Assert.That(startup.Enabled, Is.False, "A refusal must be remembered so that the question is not repeated.");
            Assert.That(RunCommands(), Is.Empty);
            Assert.That(_started, Has.Count.EqualTo(1));

            startup.SetEnabled(true, TestAccount);
            startup.Forget();
            Assert.That(startup.Enabled, Is.Null, "After signing out, the next pairing asks again.");
            Assert.That(RunCommands(), Is.Empty);
        }

        [Test]
        public void AnExistingInstallationBindsItsChoiceToTheFirstRestoredAccount()
        {
            var startup = Startup();
            startup.SetEnabled(true, TestAccount);
            using (var settings = _registry.OpenSubKey(@"Software\MyCodex\PhoneWake", true))
                settings.DeleteValue(settings.GetValueNames().Single(name => name.EndsWith(".Account", StringComparison.Ordinal)));
            startup.ReconcileAccount(TestAccount);
            Assert.That(startup.Enabled, Is.True);
            startup.ReconcileAccount("other");
            Assert.That(startup.Enabled, Is.Null);
            Assert.That(RunCommands(), Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OpeningMyCodexChecksTheSignInCommandEvenWhenTheHelperAlreadyRuns(bool missing)
        {
            var startup = Startup();
            startup.SetEnabled(true, TestAccount);
            var command = RunCommands().Single();
            using (var run = _registry.OpenSubKey(RunKey, true))
            {
                var name = run.GetValueNames().Single();
                if (missing) run.DeleteValue(name);
                else run.SetValue(name, "obsolete");
            }
            _started.Clear();
            using (var helper = startup.TryBecomeHelper(TimeSpan.Zero))
            {
                Assert.That(helper, Is.Not.Null);
                Startup().EnsureStarted();
                Assert.That(_started, Is.Empty);
                Assert.That(RunCommands(), Is.EqualTo(new[] { command }), "Next sign-in needs the same helper command.");
            }
            startup.SetEnabled(false, TestAccount);
            Startup().EnsureStarted();
            Assert.That(RunCommands(), Is.Empty);
        }

        [Test]
        public void FailedLaunchStillRepairsTheSignInCommand()
        {
            Startup().SetEnabled(true, TestAccount);
            var command = RunCommands().Single();
            using (var run = _registry.OpenSubKey(RunKey, true))
                run.DeleteValue(run.GetValueNames().Single());
            var startup = Startup(start: _ => throw new InvalidOperationException("Launch failed"));
            Assert.Throws<InvalidOperationException>(startup.EnsureStarted);
            Assert.That(RunCommands(), Is.EqualTo(new[] { command }));
        }

        [TestCase(HttpStatusCode.NoContent)]
        [TestCase(HttpStatusCode.Unauthorized)]
        public async Task SigningOutBeforeTheFirstPollCannotPassWakePermissionToTheNextAccount(HttpStatusCode status)
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                var startup = Startup();
                var session = fixture.SignIn();
                startup.SetEnabled(true, session.AccountId);
                fixture.Client.AccountChanging += startup.Forget;
                fixture.Send = _ => Task.FromResult(new HttpResponseMessage(status));
                using (var directory = new ComputerDirectoryCoordinator(fixture.Client, null, null, null, null, accountChanged: startup.ReconcileAccount))
                {
                    await fixture.Client.SignOutAsync(session, CancellationToken.None);
                    await PollAsync(directory);
                    fixture.SignIn();
                    Assert.That(startup.Enabled, Is.Null, "A known sign-out must skip the Windows sign-in grace period.");
                    Assert.That(RunCommands(), Is.Empty);
                }
            }
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public async Task LoginKeepsWakePermissionOnlyForTheSameAccount(bool missingSession, bool sameAccount)
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                var startup = Startup();
                var original = fixture.SignIn();
                startup.SetEnabled(true, original.AccountId);
                if (missingSession) File.Delete(Path.Combine(fixture.Root, "cloud-v2", "development", "session.dpapi"));
                fixture.Client.AccountChanging += startup.Forget;
                var accountId = sameAccount ? original.AccountId : Guid.NewGuid().ToString("D");
                fixture.Send = _ => JsonReply(new { accountId, deviceId = Guid.NewGuid(), accessToken = "fixture" });
                await fixture.Client.LoginAsync("challenge", "123456", CancellationToken.None, email: "test@example.test");
                Assert.That(startup.Enabled, Is.EqualTo(sameAccount ? (bool?)true : null));
                Assert.That(RunCommands(), Has.Length.EqualTo(sameAccount ? 1 : 0));
            }
        }

        private static TargetCatalogStore LocalCatalog(string root, out string localId)
        {
            var paths = new AppConfigService(Path.Combine(root, "catalog"));
            new TargetDataMigration(paths).Run();
            var catalog = new TargetCatalogStore(paths);
            localId = new JsonRemoteServiceConfigStore(catalog.GetPaths("windows")).LoadTargetIdentity().HostId;
            return catalog;
        }

        private static Task<HttpResponseMessage> DirectoryReply(string path, string localId)
        {
            if (path == "/v2/peers") return JsonReply(new { peers = new object[0] });
            if (path == "/v2/computer/wakes") return JsonReply(new { localIds = new[] { localId } });
            return JsonReply(new { });
        }

        private static TargetWindowLauncher WakeLauncher(TargetCatalogStore catalog, Action<string[]> start) =>
            FormTestDriver.Create<TargetWindowLauncher>(catalog, "PhoneWake-" + Guid.NewGuid().ToString("N"), catalog.GetSharedRoot(), start, 1);

        private static Task PollAsync(ComputerDirectoryCoordinator directory) =>
            FormTestDriver.Invoke<Task>(directory, "PollDirectoryAsync", CancellationToken.None);

        private static Task<HttpResponseMessage> JsonReply(object body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new JavaScriptSerializer().Serialize(body), Encoding.UTF8, "application/json")
            });

        [Test]
        public async Task ColdStartWaitsForTheSavedSessionAndRecoversWhenTheNetworkComesBack()
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                var catalog = LocalCatalog(fixture.Root, out var localId);
                var startup = Startup();
                startup.SetEnabled(true, fixture.SignIn().AccountId);
                var sessionPath = Path.Combine(fixture.Root, "cloud-v2", "development", "session.dpapi");
                var savedSession = File.ReadAllBytes(sessionPath);
                File.Delete(sessionPath);
                var online = false;
                int heartbeats = 0, launches = 0;
                fixture.Send = request =>
                {
                    if (!online) throw new HttpRequestException("offline");
                    var path = request.RequestUri.AbsolutePath;
                    if (path == "/v2/peers") heartbeats++;
                    return DirectoryReply(path, localId);
                };
                var launcher = WakeLauncher(catalog, args => launches++);
                try
                {
                    using (var directory = new ComputerDirectoryCoordinator(fixture.Client, catalog, launcher, null, null, accountChanged: startup.ReconcileAccount))
                    {
                        await PollAsync(directory);
                        Assert.That(startup.Enabled, Is.True, "A first unavailable session must not unregister sign-in startup.");
                        File.WriteAllBytes(sessionPath, savedSession);
                        await PollAsync(directory);
                        Assert.That(launches, Is.Zero);
                        online = true;
                        await PollAsync(directory);
                        Assert.That(heartbeats, Is.EqualTo(1));
                        Assert.That(launches, Is.EqualTo(1));
                        File.Delete(sessionPath);
                        await PollAsync(directory);
                        Assert.That(startup.Enabled, Is.Null, "Signing out still revokes the choice.");
                        Assert.That(RunCommands(), Is.Empty);
                    }
                }
                finally { OfficialCloudFormKeyboardTests.CloudFixture.DeleteIdentity(localId); }
            }
        }

        [Test]
        public async Task MissingSessionAtSignInDoesNotLeaveAnUnpairedHelperRunning()
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                var startup = Startup();
                startup.SetEnabled(true, TestAccount);
                using (var directory = new ComputerDirectoryCoordinator(fixture.Client, null, null, null, null, accountChanged: startup.ReconcileAccount))
                {
                    var interval = FormTestDriver.StaticField<TimeSpan>(typeof(PhoneWakeHelper), "PollInterval");
                    for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromMinutes(1); elapsed += interval)
                    {
                        await PollAsync(directory);
                        Assert.That(startup.Enabled, Is.True, "Still waiting at " + elapsed);
                    }
                    await PollAsync(directory);
                    Assert.That(startup.Enabled, Is.Null);
                    Assert.That(RunCommands(), Is.Empty);
                }
            }
        }

        [Test]
        public void TheHelperStaysAwayFromAnUnfinishedInstallationAndAdministratorRights()
        {
            Assert.That(Startup().MayRun, Is.EqualTo(!TargetInstanceSecurity.IsElevated));
            Directory.CreateDirectory(Path.Combine(_installation, ".mc-backup"));
            Assert.That(Startup().MayRun, Is.False);
        }

        [Test]
        public void HelperModeIsNotTakenFromAnotherArgumentsValue()
        {
            Assert.That(PhoneWakeHelper.IsRequested(new[] { "--phone-wake-helper", "--channel", "Dev" }), Is.True);
            Assert.That(PhoneWakeHelper.IsRequested(new[] { "--workspace", "--phone-wake-helper" }), Is.False);
            Assert.That(PhoneWakeHelper.IsRequested(new string[0]), Is.False);
        }

        [Test]
        public void OnlyOneHelperRunsAndAnOpeningWindowStartsAMissingOne()
        {
            var startup = Startup();
            startup.SetEnabled(true, TestAccount);
            _started.Clear();
            using (var helper = startup.TryBecomeHelper(TimeSpan.Zero))
            {
                Assert.That(helper, Is.Not.Null);
                Assert.That(startup.TryBecomeHelper(TimeSpan.Zero), Is.Null);
                startup.EnsureStarted();
                Assert.That(_started, Is.Empty);
            }
            startup.EnsureStarted();
            Assert.That(_started, Has.Count.EqualTo(1));
        }

        [Test]
        public void InstallationSignalsARunningHelperAndReportsOneThatStays()
        {
            var startup = Startup();
            Assert.That(PhoneWakeStartup.StopInstallation(_installation, TimeSpan.Zero, _registry), Is.True, "Never enabled");
            using (startup.TryBecomeHelper(TimeSpan.Zero))
            using (var stop = startup.OpenStopSignal())
            {
                Assert.That(PhoneWakeStartup.StopInstallation(_installation + " other", TimeSpan.Zero, _registry), Is.True);
                Assert.That(stop.WaitOne(0), Is.False, "Another installation keeps its helper.");
                // This test process holds the helper gate and cannot leave.
                Assert.That(PhoneWakeStartup.StopInstallation(_installation + "\\", TimeSpan.FromMilliseconds(100), _registry), Is.False);
                Assert.That(stop.WaitOne(0), Is.True);
            }
            Assert.That(PhoneWakeStartup.StopInstallation(_installation, TimeSpan.Zero, _registry), Is.True,
                "A recorded process number without the gate belongs to a helper that already left.");
        }

        [Test]
        public void UninstallRemovesOnlyItsOwnRegistrations()
        {
            var other = Startup(installation: _installation + " other");
            Startup().SetEnabled(true, TestAccount);
            Startup("Dev").SetEnabled(true, TestAccount);
            other.SetEnabled(true, TestAccount);
            PhoneWakeStartup.ClearInstallation(_installation, _registry);
            Assert.That(Startup().Enabled, Is.Null);
            Assert.That(Startup("Dev").Enabled, Is.Null);
            Assert.That(other.Enabled, Is.True);
            Assert.That(RunCommands().Single(), Does.Contain(" other"));
        }

        [Test]
        public void RequestsRightAfterClosingAreIgnoredButAPhoneThatKeepsAskingGetsThrough()
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var guard = new RemoteWakeGuard(() => now);
            Assert.That(guard.Accept(), Is.True, "Nothing was closed after sign-in.");
            guard.TargetsExited();
            Assert.That(guard.Accept(), Is.False);
            now = now.AddSeconds(29);
            Assert.That(guard.Accept(), Is.False);
            now = now.AddSeconds(1);
            Assert.That(guard.Accept(), Is.True);
        }

        [Test]
        public async Task HelperStepsAsideForWindowsAndTakesOverWhenTheLastOneCloses()
        {
            bool enabled = true, open = false, ready = false, unreadable = false;
            int polls = 0, aside = 0;
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var guard = new RemoteWakeGuard(() => now);
            var helper = new PhoneWakeHelper(() => enabled, () => unreadable ? throw new InvalidDataException() : open, () => unreadable ? throw new InvalidDataException() : ready,
                token => { polls++; return Task.CompletedTask; }, () => aside++, guard);

            Assert.That(await helper.StepAsync(CancellationToken.None), Is.True);
            Assert.That(polls, Is.EqualTo(1), "The computer must be reachable at once.");
            for (var i = 0; i < 2; i++) await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(2), "Five seconds passed.");
            Assert.That(guard.Accept(), Is.True);

            open = true;
            for (var i = 0; i < 4; i++) await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(4), "A target that is still starting does not keep the computer reachable yet.");
            Assert.That(aside, Is.Zero);
            polls = 2;

            ready = true;
            for (var i = 0; i < 10; i++) await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(2));
            Assert.That(aside, Is.EqualTo(10));

            unreadable = ready = false;
            await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(3), "Only a target that cannot start is left.");
            Assert.That(guard.Accept(), Is.True);

            open = false;
            await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(4));
            Assert.That(guard.Accept(), Is.False);
            now = now.AddSeconds(30);
            await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(5), "A waiting phone is answered as soon as the quiet period ends.");
            await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(5));

            unreadable = true;
            for (var i = 0; i < 4; i++) await helper.StepAsync(CancellationToken.None);
            Assert.That(polls, Is.EqualTo(7), "A damaged record must not stop the helper for good.");

            enabled = false;
            Assert.That(await helper.StepAsync(CancellationToken.None), Is.False);
        }

        [Test]
        public void OnlyAStartedTargetOrAnotherInstallationReplacesTheHelper()
        {
            TargetInstanceReply Target(TargetInstanceLifecycle? lifecycle, string directory) => new TargetInstanceReply
            {
                Status = lifecycle == null ? null : new TargetInstanceStatus { Lifecycle = lifecycle.Value },
                Instance = new TargetInstanceRecord { ExecutablePath = Path.Combine(directory, "MyCodex.exe") }
            };
            var own = AppDomain.CurrentDomain.BaseDirectory;
            Assert.That(PhoneWakeHelper.ServesPhones(Target(TargetInstanceLifecycle.Running, own)), Is.True);
            Assert.That(PhoneWakeHelper.ServesPhones(Target(TargetInstanceLifecycle.Starting, own)), Is.False);
            Assert.That(PhoneWakeHelper.ServesPhones(Target(null, own)), Is.False, "Not yet listening");
            Assert.That(PhoneWakeHelper.ServesPhones(Target(null, _installation)), Is.True);
            Assert.That(PhoneWakeHelper.ServesPhones(TargetInstanceReply.Failure("damaged record")), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task DirectoryWithoutAWindowOpensTheTargetOnlyWhenAccepted(bool accept)
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                var original = fixture.SignIn();
                var catalog = LocalCatalog(fixture.Root, out var localId);
                int claims = 0;
                var startup = Startup();
                startup.SetEnabled(true, original.AccountId);
                fixture.Send = request =>
                {
                    if (request.RequestUri.AbsolutePath == "/v2/computer/wakes") claims++;
                    return DirectoryReply(request.RequestUri.AbsolutePath, localId);
                };
                var launches = 0;
                var launcher = WakeLauncher(catalog, args => launches++);
                try
                {
                    using (var directory = new ComputerDirectoryCoordinator(fixture.Client, catalog, launcher, null, null, acceptWake: () => accept, accountChanged: startup.ReconcileAccount))
                    {
                        await PollAsync(directory);
                        Assert.That(launches, Is.EqualTo(accept ? 1 : 0));
                        Assert.That(claims, Is.EqualTo(accept ? 1 : 0), "A request that may not be answered yet must stay available.");
                        directory.Dispose();
                        using (var lease = fixture.Client.TryCoordinate()) Assert.That(lease, Is.Not.Null, "An open window takes over.");
                        await PollAsync(directory);
                        Assert.That(launches, Is.EqualTo(accept ? 2 : 0), "The helper resumes after stepping aside.");
                        Assert.That(startup.Enabled, Is.True);
                        var next = fixture.SignIn();
                        if (accept) startup.SetEnabled(true, next.AccountId);
                        await PollAsync(directory);
                        Assert.That(startup.Enabled, Is.EqualTo(accept ? (bool?)true : null), "Only the next account's own choice survives.");
                        File.Delete(Path.Combine(fixture.Root, "cloud-v2", "development", "session.dpapi"));
                        await PollAsync(directory);
                        Assert.That(startup.Enabled, Is.Null);
                    }
                }
                finally { OfficialCloudFormKeyboardTests.CloudFixture.DeleteIdentity(localId); }
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public async Task PairingAcceptedAfterTheWindowClosedIsNoticedOnce()
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            using (var owner = new Form())
            {
                var session = fixture.SignIn();
                var catalog = LocalCatalog(fixture.Root, out var localId);
                var phone = new OfficialCloudClient.Grant
                {
                    Device = new OfficialCloudClient.Device { Id = Guid.NewGuid().ToString("D"), Name = "Phone", Platform = "android", Role = "controller", SigningKey = "sign", AgreementKey = "agree" },
                    RequestId = Guid.NewGuid().ToString("D"), BindingVersion = 1, State = "new"
                };
                fixture.Send = request =>
                {
                    object body = request.RequestUri.AbsolutePath == "/v2/peers" ? new { peers = new[] { phone } }
                        : request.RequestUri.AbsolutePath == "/v2/computer/wakes" ? (object)new { localIds = new string[0] } : new { };
                    return JsonReply(body);
                };
                var paired = 0;
                try
                {
                    using (var directory = new ComputerDirectoryCoordinator(fixture.Client, catalog, null, owner, _ => { }, paired: () => paired++))
                    {
                        phone.State = "incoming";
                        await fixture.Client.PairAsync(session, phone, "accept", CancellationToken.None);
                        phone.State = "approved";
                        Assert.That(fixture.Client.TrustsPeer(session, phone), Is.True);
                        for (var i = 0; i < 2; i++)
                        {
                            await PollAsync(directory);
                            await directory.CheckInvitationsAsync(CancellationToken.None);
                        }
                        Assert.That(paired, Is.Zero, "A phone paired before this version is not a new pairing.");
                        foreach (var state in new[] { "outgoing", "approved", "approved" })
                        {
                            phone.State = state;
                            await PollAsync(directory);
                            await directory.CheckInvitationsAsync(CancellationToken.None);
                        }
                        Assert.That(paired, Is.EqualTo(1));
                    }
                }
                finally { OfficialCloudFormKeyboardTests.CloudFixture.DeleteIdentity(localId); }
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void TrayStartRunsHiddenUntilOpenedAndEndsWithTheWindow()
        {
            using (var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-2400, -1800) })
            {
                var events = new List<string>();
                form.Shown += (sender, e) => events.Add("shown");
                var context = TrayStartupContext.Start(form, () =>
                {
                    events.Add("startup hidden=" + !form.Visible);
                    TrayStartupContext.WhenVisible(form).ContinueWith(task =>
                    {
                        events.Add("prompts visible=" + form.Visible);
                        form.Close();
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                    form.BeginInvoke(new Action(() => { events.Add("open"); form.Show(); }));
                });
                var timedOut = false;
                using (var timeout = new System.Windows.Forms.Timer { Interval = 10000 })
                {
                    timeout.Tick += (sender, e) => { timedOut = true; context.ExitThread(); };
                    timeout.Start();
                    System.Windows.Forms.Application.Run(context);
                }
                Assert.That(timedOut, Is.False, "Closing the window must end the process.");
                Assert.That(events, Is.EquivalentTo(new[] { "startup hidden=True", "open", "shown", "prompts visible=True" }));
                Assert.That(events.IndexOf("open"), Is.EqualTo(1));
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void DeviceConnectionsOffersTheSwitchOnlyWhereTheHelperIsAvailable()
        {
            using (var fixture = new OfficialCloudFormKeyboardTests.CloudFixture())
            {
                fixture.SignIn();
                using (var plain = new ComputerPairingForm(fixture.Client))
                    Assert.That(FormTestDriver.Field<CheckBox>(plain, "_phoneWakeCheckBox").TabStop &&
                        FormTestDriver.Field<CheckBox>(plain, "_phoneWakeCheckBox").Enabled &&
                        IsShown(plain), Is.False);
                using (var reader = new OfficialCloudFormKeyboardTests.FeedbackReader())
                using (var form = new ComputerPairingForm(fixture.Client, reader, Startup()))
                {
                    var box = FormTestDriver.Field<CheckBox>(form, "_phoneWakeCheckBox");
                    var status = FormTestDriver.Field<TextBox>(form, "_status");
                    Assert.That(IsShown(form), Is.True);
                    Assert.That(box.Checked, Is.False);
                    Assert.That(box.AccessibleName, Is.Not.Empty.And.EqualTo(box.Text));
                    Assert.That(box.TabIndex, Is.LessThan(status.TabIndex));
                    var before = status.Text;
                    box.Checked = true;
                    Assert.That(Startup().Enabled, Is.True);
                    box.Checked = false;
                    Assert.That(Startup().Enabled, Is.False);
                    Assert.That(status.Text, Is.EqualTo(before), "The check box itself shows the choice.");
                    fixture.SignIn();
                    box.Checked = true;
                    Assert.That(Startup().Enabled, Is.False, "A stale window cannot opt in for a different account.");
                    reader.Check();
                }
            }
        }

        // Visible reads false on a form that is not on screen, so ask for the control's own state.
        private static bool IsShown(Form form) =>
            FormTestDriver.Invoke<bool>(FormTestDriver.Field<CheckBox>(form, "_phoneWakeCheckBox"), "GetState", 2);
    }
}
