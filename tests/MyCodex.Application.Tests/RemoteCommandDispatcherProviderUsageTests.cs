using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.Application.Tests.TestSupport;
using System.Net.WebSockets;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class RemoteCommandDispatcherTests
    {
        [Test]
        public async Task ProviderQuotaReturnsOnlyDisplayFieldsAndExactAmounts()
        {
            var backend = new UsageBackend();
            var result = await QueryProviderQuota(backend);
            Assert.That(result.EventType, Is.EqualTo(RemoteEventTypes.HostAccountResult));
            Assert.That(result.Payload["available"], Is.False);
            var usage = (Dictionary<string, object>)result.Payload["providerUsage"];
            Assert.That(usage["status"], Is.EqualTo("ready"));
            Assert.That(usage["providerName"], Is.EqualTo("大肥鱼"));
            var items = (Dictionary<string, object>[])usage["items"];
            Assert.That(items[0]["remaining"], Is.EqualTo("0"));
            Assert.That(items[0]["used"], Is.EqualTo("12.34567890123456789"));
            Assert.That(items[0]["total"], Is.Null);
            Assert.That(items[1]["isValid"], Is.EqualTo(false));
            Assert.That(DateTimeOffset.TryParse((string)usage["queriedAtUtc"], out _), Is.True);
            Assert.That(new JavaScriptSerializer().Serialize(result.Payload), Does.Not.Contain("PRIVATE"));
            Assert.That(backend.Queries, Is.EqualTo(1));
        }

        [Test]
        public async Task ProviderNameIsCutBeforeASplitSurrogatePair()
        {
            var backend = new UsageBackend { ProviderName = new string('a', 199) + "\U0001F41F" };
            var result = await QueryProviderQuota(backend);
            var name = (string)((Dictionary<string, object>)result.Payload["providerUsage"])["providerName"];
            Assert.That(name, Is.EqualTo(new string('a', 199)));
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task LegacyPhoneAndOfficialAccountNeverQueryProvider(bool include, bool official)
        {
            var backend = new UsageBackend();
            var result = await QueryProviderQuota(backend, include, official);
            Assert.That(result.Payload.ContainsKey("providerUsage"), Is.False);
            Assert.That(backend.Calls, Is.EqualTo(0));
            Assert.That(result.Payload["available"], Is.EqualTo(official));
        }

        [TestCase("backend_unsupported")]
        [TestCase("no_provider")]
        [TestCase("not_configured")]
        [TestCase("disabled")]
        [TestCase("provider_changed")]
        [TestCase("query_failed")]
        public async Task ProviderQuotaFailuresHaveFixedStatusesAndNoRawErrors(string state)
        {
            var backend = new UsageBackend { State = state };
            var result = await QueryProviderQuota(backend);
            var usage = (Dictionary<string, object>)result.Payload["providerUsage"];
            Assert.That(usage["status"], Is.EqualTo(state));
            Assert.That(usage.ContainsKey("items"), Is.False);
            Assert.That(usage.ContainsKey("queriedAtUtc"), Is.False);
            Assert.That(new JavaScriptSerializer().Serialize(usage), Does.Not.Contain("PRIVATE"));
            if (state == "provider_changed") Assert.That(usage.ContainsKey("providerName"), Is.False);
            if (state != "provider_changed" && state != "query_failed") Assert.That(backend.Queries, Is.Zero);
        }

        [Test]
        public async Task SlowAccountReadIsBoundedAndDoesNotDelayAnotherPhonesStop()
        {
            using (var socket = new ClientWebSocket())
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var backend = new UsageBackend { CancelQuery = () => { entered.Set(); release.Wait(5000); } };
                var service = new FakeCodingRemoteService();
                var dispatcher = new RemoteCommandDispatcher(service, null, new RemoteWriteCoordinator(), null, null,
                    accountClient: new FakeAccountClient { Authentication = new AppServerAuthenticationState
                        { IsAuthenticated = true, AuthMode = "apikey" } }, providerUsageClient: backend.Client);
                var binding = new RemoteDeviceBinding { TenantId = "account", HostId = "pc", DeviceId = "a" };
                using (var channel = new SecureRelayChannel(socket, new SecureRelayAuthenticatorTests.FakeRemoteIdentityStore(),
                    new SecureRelayChannelLifecycleTests.TestBindingStore { Active = binding }, dispatcher, binding))
                {
                    var state = FormTestDriver.Field<object>(channel, "_state");
                    FormTestDriver.SetField(channel, "_state", Enum.Parse(state.GetType(), "Established"));
                    var command = new RemoteRelayCommand { RequestId = "read", DeviceId = "a", CommandType = RemoteCommandTypes.HostAccountGet,
                        Payload = new Dictionary<string, object> { { "includeProviderUsage", true } } };
                    bool Start() => FormTestDriver.Invoke<bool>(channel, "TryStartInBackground", command, CancellationToken.None);
                    try
                    {
                        Assert.That(Start(), Is.True);
                        Assert.That(entered.Wait(3000), Is.True);
                        Assert.That(Start(), Is.False);
                        await dispatcher.DispatchAsync(new RemoteRelayCommand { RequestId = "stop", DeviceId = "b",
                            CommandType = RemoteCommandTypes.CodingSessionStop, Payload = new Dictionary<string, object> { { "sessionId", "s" } }
                        }, CancellationToken.None);
                        Assert.That(service.LastSessionStopRequest.SessionId, Is.EqualTo("s"));
                        var token = FormTestDriver.Field<ConcurrentDictionary<string, CancellationTokenSource>>(channel, "_backgroundCommands")[RemoteCommandTypes.HostAccountGet].Token;
                        channel.Close();
                        Assert.That(token.IsCancellationRequested, Is.True);
                    }
                    finally { release.Set(); }
                    Assert.That(SpinWait.SpinUntil(dispatcher.TryPauseForExit, 3000), Is.True);
                }
            }
        }

        [Test]
        public void ProviderQuotaCancellationIsNotReportedAsSuccess()
        {
            using (var cancellation = new CancellationTokenSource())
            {
                var backend = new UsageBackend { CancelQuery = cancellation.Cancel };
                Assert.ThrowsAsync<OperationCanceledException>(() => RemoteProviderUsageReader.ReadAsync(
                    () => backend.Client(), cancellation.Token));
            }
        }

        private static Task<RemoteRelayEvent> QueryProviderQuota(UsageBackend backend, bool include = true, bool official = false)
        {
            var dispatcher = new RemoteCommandDispatcher(new FakeCodingRemoteService(), null,
                new RemoteWriteCoordinator(), null, null,
                accountClient: new FakeAccountClient { Authentication = new AppServerAuthenticationState
                    { IsAuthenticated = true, AuthMode = official ? "chatgpt" : "apikey" } },
                providerUsageClient: backend.Client);
            return dispatcher.DispatchAsync(new RemoteRelayCommand
            {
                RequestId = "usage-request", DeviceId = "device-a", CommandType = RemoteCommandTypes.HostAccountGet,
                Payload = new Dictionary<string, object> { { "includeProviderUsage", include }, { "providerId", "do-not-query-this" } }
            }, CancellationToken.None);
        }

        private sealed class UsageBackend
        {
            public string State;
            public string ProviderName = "大肥鱼";
            public int Queries, Calls;
            public Action CancelQuery;

            public AuthenticationCenterClient Client() => new AuthenticationCenterClient("Test", (method, args, token) =>
            {
                Calls++;
                token.ThrowIfCancellationRequested();
                Dictionary<string, object> result;
                switch (method)
                {
                    case "status":
                        result = Json("{\"protocolVersion\":3,\"capabilities\":[\"globalAuthCapture\",\"providerUsage\"]}");
                        if (State == "backend_unsupported") result["capabilities"] = new[] { "globalAuthCapture" };
                        break;
                    case "gui/provider/list":
                        result = Json("{\"currentProviderId\":\"fish\",\"currentProviderVersion\":\"v1\",\"liveState\":\"current\",\"route\":{},\"providers\":[{\"id\":\"fish\",\"name\":" + new JavaScriptSerializer().Serialize(ProviderName) + ",\"kind\":\"api\",\"version\":\"v1\"}]}");
                        if (State == "no_provider") result["liveState"] = "signed_out";
                        if (State == "provider_changed" && Queries > 0) result["currentProviderVersion"] = "v2";
                        break;
                    case "gui/usage/get":
                        Assert.That(args["providerId"], Is.EqualTo("fish"));
                        result = Json("{\"providerId\":\"fish\",\"config\":{\"enabled\":true,\"code\":\"PRIVATE_SCRIPT\",\"apiKey\":\"PRIVATE_KEY\"}}");
                        if (State == "not_configured") result.Remove("config");
                        if (State == "disabled") ((IDictionary<string, object>)result["config"])["enabled"] = false;
                        break;
                    case "gui/usage/query":
                        Assert.That(args["providerId"], Is.EqualTo("fish"));
                        Queries++;
                        CancelQuery?.Invoke();
                        token.ThrowIfCancellationRequested();
                        if (State == "query_failed") throw new InvalidOperationException("PRIVATE_KEY echoed by upstream");
                        result = Json("{\"success\":true,\"data\":[{\"remaining\":0,\"used\":12.34567890123456789,\"unit\":\"USD\",\"extra\":\"PRIVATE_BODY\"},{\"isValid\":false,\"invalidMessage\":\"PRIVATE_ERROR\"}],\"apiKey\":\"PRIVATE_KEY\"}");
                        break;
                    default: throw new InvalidOperationException("Unexpected backend operation: " + method);
                }
                return Task.FromResult<IDictionary<string, object>>(result);
            });

            private static Dictionary<string, object> Json(string text) =>
                new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
        }
    }
}
