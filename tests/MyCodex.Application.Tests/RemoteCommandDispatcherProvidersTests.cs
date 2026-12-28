using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class RemoteCommandDispatcherTests
    {
        [Test]
        public async Task ProviderListSendsOnlyDisplayFields()
        {
            var result = await Send(new ProviderHost(), RemoteCommandTypes.HostProvidersList);

            Assert.That(result.EventType, Is.EqualTo(RemoteEventTypes.HostProvidersListResult));
            Assert.That(result.Payload["reconnectRequired"], Is.False);
            var rows = (Dictionary<string, object>[])result.Payload["providers"];
            Assert.That(rows.Select(row => row["id"]), Is.EqualTo(new[] { "fish", "mail", "bare" }));
            Assert.That(rows[0].Keys, Is.EquivalentTo(new[]
                { "id", "version", "name", "kind", "model", "accountLabel", "current", "changed", "unavailableReason" }));
            Assert.That(rows[0]["current"], Is.True);
            Assert.That(rows[0]["changed"], Is.True);
            Assert.That(rows.Select(row => row["unavailableReason"]), Is.EqualTo(new object[] { null, "reauthentication_required", "api_key_missing" }));
            Assert.That(new JavaScriptSerializer().Serialize(result.Payload), Does.Not.Contain("PRIVATE"));
        }

        [Test]
        public async Task UnconfirmedLiveConfigurationHasNoCurrentProvider()
        {
            var result = await Send(new ProviderHost { LiveState = "signed_out" }, RemoteCommandTypes.HostProvidersList);
            Assert.That(((Dictionary<string, object>[])result.Payload["providers"]).Any(row => (bool)row["current"]), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ProviderSwitchReportsWhetherTheComputerReconnected(bool reconnected)
        {
            var host = new ProviderHost { Reconnected = reconnected };
            var result = await Send(host, RemoteCommandTypes.HostProviderApply, "fish", "v2");

            Assert.That(result.EventType, Is.EqualTo(RemoteEventTypes.HostProviderApplyResult));
            Assert.That(result.Payload["reconnected"], Is.EqualTo(reconnected));
            Assert.That(host.Applied, Is.EqualTo(new[] { "fish" }));
        }

        [TestCase("missing", "v1", "provider_not_found")]
        [TestCase("fish", "v1", "version_conflict")]
        [TestCase("mail", "v1", "reauthentication_required")]
        [TestCase("fish", null, RemoteErrorCodes.InvalidCommand)]
        public async Task ProviderSwitchIsRefusedBeforeAnythingChanges(string id, string version, string code)
        {
            var host = new ProviderHost();
            var result = await Send(host, RemoteCommandTypes.HostProviderApply, id, version);
            Assert.That(result.EventType, Is.EqualTo(RemoteEventTypes.RemoteError));
            Assert.That(result.Payload["code"], Is.EqualTo(code));
            Assert.That(host.Applied, Is.Empty);
        }

        [Test]
        public async Task ProviderSwitchFailuresSendFixedCodesOnly()
        {
            foreach (var pair in new Dictionary<Exception, string>
            {
                { new AuthenticationCenterException("runtime_busy"), "runtime_busy" },
                { new AuthenticationCenterException("PRIVATE key=1"), RemoteErrorCodes.OperationFailed },
                { new InvalidOperationException("PRIVATE_KEY"), RemoteErrorCodes.OperationFailed }
            })
            {
                var result = await Send(new ProviderHost { Failure = pair.Key }, RemoteCommandTypes.HostProviderApply, "fish", "v2");
                Assert.That(result.Payload["code"], Is.EqualTo(pair.Value));
                Assert.That(new JavaScriptSerializer().Serialize(result.Payload), Does.Not.Contain("PRIVATE"));
            }
        }

        [Test]
        public async Task ProviderAlreadyInUseIsNotAppliedAgain()
        {
            var host = new ProviderHost { CurrentVersion = "v2" };
            var result = await Send(host, RemoteCommandTypes.HostProviderApply, "fish", "v2");
            Assert.That(result.Payload["reconnected"], Is.True);
            Assert.That(host.Applied, Is.Empty);

            // Still reconnecting on the computer: that may yet fail, so the phone must not be told it succeeded.
            host.Failure = new AuthenticationCenterException("runtime_busy");
            using (var transition = RuntimeOperationGate.Shared.TryEnterTransition())
            {
                Assert.That(transition, Is.Not.Null);
                result = await Send(host, RemoteCommandTypes.HostProviderApply, "fish", "v2");
            }
            Assert.That(result.Payload["code"], Is.EqualTo("runtime_busy"));
        }

        [Test]
        public async Task PhoneLostDuringThePairingCheckStopsTheSwitch()
        {
            var host = new ProviderHost();
            using (var connection = new CancellationTokenSource())
            {
                try
                {
                    await host.Dispatcher().DispatchAsync(ProviderCommand(RemoteCommandTypes.HostProviderApply, "fish", "v2"),
                        connection.Token, () => { connection.Cancel(); return true; });
                }
                catch (OperationCanceledException) { }
            }
            Assert.That(host.Applied, Is.Empty);
        }

        [Test]
        public async Task PairingCheckFailureStopsTheSwitchWithoutItsText()
        {
            var host = new ProviderHost();
            var result = await host.Dispatcher().DispatchAsync(ProviderCommand(RemoteCommandTypes.HostProviderApply, "fish", "v2"),
                CancellationToken.None, () => throw new IOException(@"C:\PRIVATE\bindings.json"));
            Assert.That(result.Payload["code"], Is.EqualTo(RemoteErrorCodes.OperationFailed));
            Assert.That(new JavaScriptSerializer().Serialize(result.Payload), Does.Not.Contain("PRIVATE"));
            Assert.That(host.Applied, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ProviderCapabilityIsListedOnlyWhenSupported(bool supported)
        {
            var dispatcher = supported ? new ProviderHost().Dispatcher()
                : new RemoteCommandDispatcher(new FakeCodingRemoteService(), new RemoteWriteCoordinator());
            var result = await dispatcher.DispatchAsync(new RemoteRelayCommand { RequestId = "c", DeviceId = "a",
                CommandType = RemoteCommandTypes.HostCapabilitiesGet }, CancellationToken.None);
            Assert.That(((string[])result.Payload["capabilities"]).Contains("authentication.providers.v1"), Is.EqualTo(supported));
            if (supported) return;
            result = await dispatcher.DispatchAsync(new RemoteRelayCommand { RequestId = "l", DeviceId = "a",
                CommandType = RemoteCommandTypes.HostProvidersList }, CancellationToken.None);
            Assert.That(result.Payload["code"], Is.EqualTo(RemoteErrorCodes.UnsupportedCommand));
        }

        [Test]
        public async Task ProviderSwitchDoesNotDelayStopAndSurvivesLosingThePhone()
        {
            var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "provider-switch-" + Guid.NewGuid().ToString("N"));
            var journal = new RemoteOperationJournal(directory);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var host = new ProviderHost { Wait = release.Task };
            var service = new FakeCodingRemoteService();
            var dispatcher = host.Dispatcher(service);
            try
            {
                var apply = ProviderCommand(RemoteCommandTypes.HostProviderApply, "fish", "v2");
                using (var connection = new CancellationTokenSource())
                using (var phone = new EstablishedPhone(dispatcher, journal))
                {
                    apply.OperationId = "v2." + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "." + Guid.NewGuid().ToString("N");
                    await phone.SendAsync(apply, connection.Token);
                    Assert.That(SpinWait.SpinUntil(() => host.Applied.Count == 1, 3000), Is.True);

                    // Without a real socket the reply to this command fails, which also ends the channel.
                    Assert.CatchAsync(() => phone.SendAsync(new RemoteRelayCommand { RequestId = "stop", DeviceId = "a",
                        CommandType = RemoteCommandTypes.CodingSessionStop, Payload = new Dictionary<string, object> { { "sessionId", "s" } } },
                        connection.Token));
                    Assert.That(service.LastSessionStopRequest.SessionId, Is.EqualTo("s"));
                    Assert.That(phone.Channel.IsEstablished, Is.False);
                    connection.Cancel();
                    Assert.That(dispatcher.TryPauseForExit(), Is.False, "The switch keeps running without the phone.");
                }
                release.SetResult(true);
                Assert.That(SpinWait.SpinUntil(() => host.Completed, 3000), Is.True);
                // The receipt is written last; once it replays, nothing uses the directory any more.
                RemoteRelayEvent replay = null;
                Assert.That(SpinWait.SpinUntil(() =>
                {
                    replay = journal.DispatchAsync("account", apply,
                        () => throw new AssertionException("The switch must not run twice.")).GetAwaiter().GetResult();
                    return replay.EventType == RemoteEventTypes.HostProviderApplyResult;
                }, 3000), Is.True, "Last answer: " + replay?.EventType);
                Assert.That(host.Applied, Has.Count.EqualTo(1));
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ProviderSwitchThatHasNotStartedStopsWithThePairing(bool revoke)
        {
            using (var reading = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var host = new ProviderHost { OnRead = () => { reading.Set(); release.Wait(5000); } };
                var dispatcher = host.Dispatcher();
                using (var phone = new EstablishedPhone(dispatcher, null))
                {
                    await phone.SendAsync(ProviderCommand(RemoteCommandTypes.HostProviderApply, "fish", "v2"), CancellationToken.None);
                    Assert.That(reading.Wait(3000), Is.True);
                    if (revoke) phone.Bindings.Active = null;
                    else phone.Channel.Close();
                    release.Set();
                    Assert.That(SpinWait.SpinUntil(dispatcher.TryPauseForExit, 3000), Is.True);
                }
                Assert.That(host.Applied, Is.Empty);
            }
        }

        [TestCase("chatgpt", "account", false, false, null, null)]
        [TestCase("chatgpt", null, false, false, null, "account_missing")]
        [TestCase("chatgpt", "account", true, false, null, "reauthentication_required")]
        [TestCase("responses", null, false, true, null, null)]
        [TestCase("anthropic", null, false, false, "MY_KEY", null)]
        [TestCase("chat_completions", null, false, false, " ", "api_key_missing")]
        [TestCase("other", null, false, true, null, "kind_unsupported")]
        public void ProviderAvailabilityMatchesTheAuthenticationCenter(string kind, string account, bool reauthenticate,
            bool hasKey, string environmentKey, string reason)
        {
            var provider = new AuthenticationProvider { Kind = kind, AccountId = account, NeedsReauthentication = reauthenticate, HasApiKey = hasKey };
            if (environmentKey != null) provider.Advanced["envKey"] = environmentKey;
            Assert.That(AuthenticationProviderAvailability.UnavailableReason(provider), Is.EqualTo(reason));
        }

        private static Task<RemoteRelayEvent> Send(ProviderHost host, string type, string id = null, string version = null) =>
            host.Dispatcher().DispatchAsync(ProviderCommand(type, id, version), CancellationToken.None);

        private static RemoteRelayCommand ProviderCommand(string type, string id, string version) => new RemoteRelayCommand
        {
            RequestId = "request", OperationId = "operation", DeviceId = "a", CommandType = type,
            Payload = new Dictionary<string, object> { { "providerId", id }, { "expectedVersion", version } }
        };

        // Encrypts commands as a paired phone does, so they pass through the channel's real receive path.
        private sealed class EstablishedPhone : IDisposable
        {
            private readonly ClientWebSocket _socket = new ClientWebSocket();
            private readonly byte[] _key = Enumerable.Repeat((byte)7, 32).ToArray();
            private ulong _sequence;
            internal readonly SecureRelayChannelLifecycleTests.TestBindingStore Bindings;
            internal readonly SecureRelayChannel Channel;

            internal EstablishedPhone(RemoteCommandDispatcher dispatcher, RemoteOperationJournal journal)
            {
                var binding = new RemoteDeviceBinding { TenantId = "account", HostId = "pc", DeviceId = "a" };
                Bindings = new SecureRelayChannelLifecycleTests.TestBindingStore { Active = binding };
                Channel = new SecureRelayChannel(_socket, new SecureRelayAuthenticatorTests.FakeRemoteIdentityStore(), Bindings, dispatcher, binding,
                    operations: journal);
                var state = FormTestDriver.Field<object>(Channel, "_state");
                FormTestDriver.SetField(Channel, "_state", Enum.Parse(state.GetType(), "Established"));
                FormTestDriver.SetField(Channel, "_clientHello", new SessionHello { SessionId = "session" });
                FormTestDriver.SetField(Channel, "_receiveKey", _key.ToArray());
                FormTestDriver.SetField(Channel, "_receiveNoncePrefix", new byte[4]);
                FormTestDriver.SetField(Channel, "_sendKey", _key.ToArray());
                FormTestDriver.SetField(Channel, "_sendNoncePrefix", new byte[4]);
            }

            internal Task SendAsync(RemoteRelayCommand command, CancellationToken token)
            {
                var nonce = new byte[12];
                nonce[11] = (byte)++_sequence;
                var envelope = new SecureRelayEnvelope
                {
                    ProtocolVersion = SecureRelayFrameTypes.Version, FrameType = SecureRelayFrameTypes.Envelope, SessionId = "session",
                    TenantId = "account", HostId = "pc", DeviceId = "a", Direction = RelayEnvelopeDirections.ControllerToHost,
                    Kind = SecureRelayKinds.Request, MessageId = SecureRemoteBase64Url.Encode(new byte[16]), Sequence = _sequence,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), PayloadEncoding = RelayPayloadEncodings.EncryptedJson,
                    Nonce = SecureRemoteBase64Url.Encode(nonce)
                };
                var json = new JavaScriptSerializer().Serialize(new Dictionary<string, object>
                {
                    { "schemaVersion", 1 }, { "payloadType", RemoteRelayPayloadTypes.Command }, { "requestId", command.RequestId },
                    { "operationId", command.OperationId }, { "deviceId", command.DeviceId }, { "commandType", command.CommandType }, { "payload", command.Payload }
                });
                var cipher = new CngSecureRemoteCrypto().EncryptAesGcm(_key, nonce, System.Text.Encoding.UTF8.GetBytes(json),
                    SecureRemoteTranscript.EncodeEnvelopeAad(envelope), out var tag);
                envelope.Ciphertext = SecureRemoteBase64Url.Encode(cipher.Concat(tag).ToArray());
                return Channel.HandleFrameAsync(envelope, token);
            }

            public void Dispose()
            {
                Channel.Dispose();
                _socket.Dispose();
            }
        }

        private sealed class ProviderHost
        {
            public Action OnRead;
            public string LiveState = "current";
            public string CurrentVersion = "v1";
            public bool Reconnected = true;
            public Exception Failure;
            public Task Wait = Task.CompletedTask;
            public volatile bool Completed;
            public readonly List<string> Applied = new List<string>();

            public RemoteCommandDispatcher Dispatcher(FakeCodingRemoteService service = null) => new RemoteCommandDispatcher(
                service ?? new FakeCodingRemoteService(), null, new RemoteWriteCoordinator(), null, null,
                authenticationProviders: new RemoteAuthenticationProviders(Client, ApplyAsync, () => false));

            private async Task<AuthenticationApplyResult> ApplyAsync(AuthenticationProvider provider, CancellationToken token)
            {
                Applied.Add(provider.Id);
                if (Failure != null) throw Failure;
                await Wait;
                Completed = true;
                return new AuthenticationApplyResult { GlobalApplied = true, Reconnected = Reconnected };
            }

            private AuthenticationCenterClient Client() => new AuthenticationCenterClient("Test", (method, args, token) =>
            {
                if (method == "status") OnRead?.Invoke();
                return Task.FromResult<IDictionary<string, object>>(new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                    method == "status" ? "{\"protocolVersion\":3,\"capabilities\":[\"globalAuthCapture\"]}"
                    : method == "gui/provider/list" ? "{\"currentProviderId\":\"fish\",\"currentProviderVersion\":\"" + CurrentVersion + "\",\"liveState\":\"" + LiveState +
                        "\",\"route\":{},\"providers\":[" +
                        "{\"id\":\"fish\",\"name\":\"大肥鱼\",\"kind\":\"responses\",\"version\":\"v2\",\"model\":\"m\",\"hasApiKey\":true,\"apiKey\":\"PRIVATE_KEY\",\"baseUrl\":\"https://PRIVATE\"}," +
                        "{\"id\":\"mail\",\"name\":\"ChatGPT\",\"kind\":\"chatgpt\",\"version\":\"v1\",\"accountId\":\"PRIVATE_ID\",\"needsReauthentication\":true}," +
                        "{\"id\":\"bare\",\"name\":\"bare\",\"kind\":\"anthropic\",\"version\":\"v1\"}]}"
                    : throw new InvalidOperationException("Unexpected backend operation: " + method)));
            });
        }
    }
}
