using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.Codex;
using MyCodex.Infrastructure.Persistence;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class AuthenticationReconnectNotificationTests
    {
        [TestCase("auth_changed", false)]
        [TestCase("auth_login_completed", false)]
        [TestCase("auth_changed", true)]
        [TestCase("auth_login_completed", true)]
        [TestCase(null, false)]
        [Repeat(10)]
        public void NotificationDuringReconnectDoesNotCancelModelInitialization(string eventType, bool recovering)
        {
            WithForm((client, form) =>
            {
                FormTestDriver.SetField(form, "_connectionStatus", UiLocalization.Text("MainForm.Connection.Connected", "Connected"));
                // The transition owns the fresh read after restarting App Server.
                var transitionField = recovering ? "_appServerRecovery" : "_isRuntimeWindowTransitionInProgress";
                FormTestDriver.SetField(form, transitionField, recovering ? (object)new TaskCompletionSource<bool>().Task : true);
                var read = (Task<AppServerModelConfigurationObservation>)FormTestDriver.Invoke(form, "RefreshModelConfigurationAsync", null, false, false);
                PumpUntil(() => client.ConfigReadStarted);
                if (eventType != null) client.Raise(eventType);
                client.ConfigReply.SetResult(new AppServerConfigSnapshot { ModelId = "new-provider-model" });
                PumpUntil(() => read.IsCompleted);

                Assert.That(read.GetAwaiter().GetResult(), Is.Not.Null,
                    "An authentication notification must not invalidate the model read that determines reconnect success.");
                Assert.That(client.ConnectCalls, Is.Zero, "The active transition already owns the connection.");
                Assert.That(client.AuthenticationReads, Is.Zero);
                Assert.That(client.ModelReads, Is.EqualTo(1));

                FormTestDriver.SetField(form, transitionField, recovering ? null : (object)false);
                client.Raise("auth_changed");
                PumpUntil(() => client.ModelReads == 2 && !(bool)FormTestDriver.Field<object>(form, "_isLoadingModels"));
                Assert.That(client.AuthenticationReads, Is.EqualTo(1), "Ordinary account notifications still refresh authentication.");
            });
        }

        // The desktop menu is out of reach in these states; a phone command is not.
        [TestCase("_isAuthenticationCenterOpen", true, "settings_window_open")]
        [TestCase("_authenticationReconnectPending", true, "reconnect_required")]
        [TestCase("_targetStartupComplete", false, "runtime_busy")]
        [TestCase("_isExitRequested", true, "runtime_busy")]
        public void PhoneCannotSwitchProvidersWhileTheWindowIsNotReady(string field, bool value, string code)
        {
            WithForm((client, form) =>
            {
                FormTestDriver.SetField(form, "_targetStartupComplete", true);
                FormTestDriver.SetField(form, field, value);
                var error = Assert.Catch(() => FormTestDriver.Invoke(form, "ApplyRemoteProviderAsync", new AuthenticationProvider { Id = "p" }, CancellationToken.None));
                Assert.That(((error as TargetInvocationException)?.InnerException ?? error).Message, Is.EqualTo(code));
                FormTestDriver.SetField(form, "_isExitRequested", false);
            });
        }

        // A submitted message may still be checking attachments or waiting in the queue for the current provider.
        [TestCase("sending")]
        [TestCase("queued")]
        [TestCase("voice")]
        [TestCase("phone gone")]
        public void PhoneCannotSwitchProvidersUnderActiveInput(string activity)
        {
            WithForm((client, form) =>
            {
                FormTestDriver.SetField(form, "_targetStartupComplete", true);
                if (activity == "voice")
                    FormTestDriver.SetField(FormTestDriver.Field<object>(form, "_voiceChat"), "<ModeEnabled>k__BackingField", true);
                if (activity == "queued")
                {
                    var queue = FormTestDriver.Field<object>(form, "_followUpMessageQueue");
                    var message = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(queue.GetType().GetGenericArguments()[0]);
                    FormTestDriver.Invoke(queue, "Enqueue", "thread", message);
                }
                using (activity != "sending" ? null : FormTestDriver.Field<AuthenticationBackendUpdate>(form, "_backendUpdate").BeginSend())
                {
                    var error = Assert.Catch(() => FormTestDriver.Invoke(form, "ApplyRemoteProviderAsync",
                        new AuthenticationProvider { Id = "p" }, new CancellationToken(activity == "phone gone")));
                    Assert.That(((error as TargetInvocationException)?.InnerException ?? error).Message, Is.EqualTo("runtime_busy"));
                }
                if (activity == "voice")
                    FormTestDriver.SetField(FormTestDriver.Field<object>(form, "_voiceChat"), "<ModeEnabled>k__BackingField", false);
            });
        }

        [Test]
        public void AdditionalInformationIsNotSentDuringAProviderSwitch()
        {
            WithForm((client, form) =>
            {
                FormTestDriver.SetField(form, "_isRuntimeWindowTransitionInProgress", true);
                var sending = (Task)FormTestDriver.Invoke(form, "SendAsyncInputResponseAsync", null, "answer");
                FormTestDriver.SetField(form, "_isRuntimeWindowTransitionInProgress", false);
                Assert.That(sending.Exception?.InnerException, Is.TypeOf<InvalidOperationException>());
                Assert.That(client.ConnectCalls, Is.Zero);
            });
        }

        [Test]
        public void ConnectionRecoveryDoesNotStartDuringAProviderSwitch()
        {
            WithForm((client, form) =>
            {
                using (var transition = RuntimeOperationGate.Shared.TryEnterTransition())
                {
                    Assert.That(transition, Is.Not.Null);
                    var recovery = (Task<bool>)FormTestDriver.Invoke(form, "TryRecoverAppServerConnectionAsync", "start", "failed", false, false);
                    PumpUntil(() => recovery.IsCompleted);
                    Assert.That(recovery.Result, Is.False);
                    Assert.That(client.ConnectCalls, Is.Zero);
                }
            });
        }

        [Test]
        public void RemoteHostOffersProvidersGoalsSettingsAndOffice()
        {
            WithForm((client, form) =>
            {
                var dispatcher = FormTestDriver.Field<RemoteCommandDispatcher>(form, "_remoteCommandDispatcher");
                var reply = dispatcher.DispatchAsync(new RemoteRelayCommand { RequestId = "r", DeviceId = "d",
                    CommandType = RemoteCommandTypes.HostCapabilitiesGet }, CancellationToken.None).GetAwaiter().GetResult();
                Assert.That((string[])reply.Payload["capabilities"], Is.SupersetOf(new[] { "authentication.providers.v1", "conversation.goals.v1" }));
                Assert.That(FormTestDriver.Field<object>(dispatcher, "_hostSettingsOperator"), Is.Not.Null);
                AppInteractionMode Mode(string service) =>
                    FormTestDriver.Field<AppInteractionMode>(FormTestDriver.Field<object>(dispatcher, service), "_interactionMode");
                Assert.That(Mode("_codingRemoteService"), Is.EqualTo(AppInteractionMode.Coding));
                Assert.That(Mode("_officeRemoteService"), Is.EqualTo(AppInteractionMode.Office));
            });
        }

        private static void WithForm(Action<Client, MainForm> test)
        {
            var paths = new AppConfigService(Path.Combine(TestContext.CurrentContext.WorkDirectory,
                "auth-reconnect-" + Guid.NewGuid().ToString("N")));
            var config = new JsonAppConfigStore(paths);
            var runtime = new CodexRuntimeManager(paths);
            using (var client = new Client(runtime, config))
            using (var form = new MainForm(client, new JsonAppStateStore(paths), config, paths, new Reader(), runtime))
            {
                try
                {
                    var handle = form.Handle;
                    test(client, form);
                }
                finally
                {
                    // The real FormClosed handler also stops the user's local auth backend;
                    // release only the resources this isolated, never-shown form started.
                    Microsoft.Win32.SystemEvents.UserPreferenceChanged -= (Microsoft.Win32.UserPreferenceChangedEventHandler)
                        Delegate.CreateDelegate(typeof(Microsoft.Win32.UserPreferenceChangedEventHandler), form, "OnSystemUserPreferenceChanged");
                    FormTestDriver.Invoke(form, "DisposeThreadSyncTimersOnExit");
                    FormTestDriver.Invoke(form, "DisposeLocalSyncTimersOnExit");
                    FormTestDriver.Invoke(form, "DisposeRateLimitAutoResetTimerOnExit");
                    FormTestDriver.Invoke(form, "DisposeRemoteHostService");
                    FormTestDriver.Invoke(form, "DisposeTrayIconOnExit");
                }
            }
        }

        private static void PumpUntil(Func<bool> complete)
        {
            var timer = Stopwatch.StartNew();
            while (!complete() && timer.Elapsed < TimeSpan.FromSeconds(5))
            {
                System.Windows.Forms.Application.DoEvents();
                Thread.Sleep(1);
            }
            Assert.That(complete(), Is.True, "The isolated UI operation did not complete.");
        }

        private sealed class Client : AppServerClient, IAppServerClient
        {
            internal readonly TaskCompletionSource<AppServerConfigSnapshot> ConfigReply =
                new TaskCompletionSource<AppServerConfigSnapshot>();
            internal bool ConfigReadStarted;
            internal int ConnectCalls, AuthenticationReads, ModelReads;
            public Client(CodexRuntimeManager runtime, IAppConfigStore config) : base(runtime, config) { }
            public new event EventHandler<AppServerEventArgs> EventReceived;
            public new AppServerProtocolCapabilities ProtocolCapabilities { get; } = new AppServerProtocolCapabilities();
            internal void Raise(string type) { EventReceived?.Invoke(this, new AppServerEventArgs(type, "Authentication changed")); }
            public new Task ConnectAsync() { ConnectCalls++; return Task.CompletedTask; }
            public new Task<AppServerAuthenticationState> GetAuthenticationStateAsync(bool refreshToken)
            {
                AuthenticationReads++;
                return Task.FromResult(new AppServerAuthenticationState());
            }
            public new Task<AppServerConfigSnapshot> ReadConfigAsync(string workspacePath, bool includeLayers)
            {
                ConfigReadStarted = true;
                return ConfigReply.Task;
            }
            public new Task<List<AppServerModelOption>> ListModelsAsync()
            {
                ModelReads++;
                return Task.FromResult(new List<AppServerModelOption> { new AppServerModelOption { ModelId = "new-provider-model" } });
            }
        }

        private sealed class Reader : IScreenReaderService
        {
            public bool IsAvailable => false;
            public bool IsInitialized => false;
            public string LastError => null;
            public bool EnsureInitialized() => false;
            public bool IsReaderRunning() => false;
            public int GetReaderState() => 0;
            public bool Speak(string text, bool useSlave, bool append, bool allowBreak) => false;
            public bool Stop(bool useSlave) => false;
            public void Dispose() { }
        }
    }
}
