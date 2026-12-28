using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AuthenticationCenter;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class AuthenticationMcpCoordinatorTests
    {
        [Test]
        public async Task ArchivedDisabledServersRemainEditableAndRuntimeOnlyEntriesKeepTheirRuntimeConfig()
        {
            var calls = new List<string>();
            var runtime = new McpRuntimeStub
            {
                Servers = new List<AppServerMcpServerStatus>
                {
                    new AppServerMcpServerStatus { ServerName = "external", ConfigValues = new Dictionary<string, object> { { "command", "external" } } }
                }
            };
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                calls.Add(method);
                return Snapshot();
            }), runtime, new RuntimeOperationGate().TryEnterTransition);
            var rows = await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(rows.Single(s => s.ServerName == "managed").Enabled, Is.False);
            Assert.That(rows.Single(s => s.ServerName == "managed").ConfigValues["command"], Is.EqualTo("original"));
            Assert.That(rows.Single(s => s.ServerName == "external").ConfigValues["command"], Is.EqualTo("external"),
                "Unmanaged entries keep the runtime config; they are changed where they are defined.");
            Assert.That(coordinator.IsManaged("external"), Is.False);
            Assert.That(calls, Is.EqualTo(new[] { "gui/mcp/list" }));
            Assert.That(runtime.ReloadCount, Is.Zero);
        }

        [Test]
        public async Task ToggleUsesArchiveVersionAndPreservesUneditedFieldsUnderRuntimeLease()
        {
            var gate = new RuntimeOperationGate();
            var writes = 0;
            var runtime = new McpRuntimeStub { OnReload = () => Assert.That(gate.TryEnterTransition(), Is.Null) };
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list") return Snapshot();
                Assert.That(method, Is.EqualTo("gui/mcp/save"));
                Assert.That(args["expectedVersion"], Is.EqualTo("v1"));
                Assert.That(args["enabled"], Is.True);
                Assert.That(((IDictionary<string, object>)args["config"])["env"], Is.TypeOf<Dictionary<string, object>>());
                Assert.That(gate.TryEnterTransition(), Is.Null);
                writes++;
                return new Dictionary<string, object> { { "saved", true } };
            }), runtime, gate.TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(await coordinator.WriteAsync("managed", new[] { AppServerConfigWriteEdit.CreateReplace("mcp_servers.managed.enabled", true) }, CancellationToken.None), Is.True);
            Assert.That(writes, Is.EqualTo(1));
            Assert.That(runtime.ReloadCount, Is.EqualTo(1));
            Assert.That(coordinator.CanWrite, Is.False, "Must refresh the version after a mutation.");
        }

        [TestCase("version_conflict", false)]
        [TestCase("ipc_timeout", true)]
        [TestCase("operation_unknown", true)]
        public async Task FailedMutationNeverRetriesAndDistinguishesPrewriteConflict(string code, bool unknown)
        {
            var calls = 0;
            var runtime = new McpRuntimeStub();
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list") return Snapshot();
                calls++;
                throw new AuthenticationCenterException(code);
            }), runtime, new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);
            var failure = Assert.ThrowsAsync<AuthenticationCenterException>(() => coordinator.DeleteAsync("managed", CancellationToken.None));
            Assert.That(failure.Code, Is.EqualTo(unknown ? "operation_unknown" : code));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(coordinator.ReloadPending, Is.EqualTo(unknown));
            Assert.That(coordinator.CanWrite, Is.False);
            Assert.That(runtime.ReloadCount, Is.Zero);
        }

        [Test]
        public async Task ReloadFailureKeepsSuccessfulSaveAndRetryOnlyReloads()
        {
            var writes = 0;
            var runtime = new McpRuntimeStub { OnReload = () => throw new InvalidOperationException() };
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list") return Snapshot();
                writes++;
                return new Dictionary<string, object> { { "saved", true } };
            }), runtime, new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(await coordinator.SaveAsync("managed", new Dictionary<string, object> { { "command", "x" } }, CancellationToken.None), Is.False);
            Assert.That(coordinator.ReloadPending, Is.True);
            runtime.OnReload = null;
            Assert.That(await coordinator.RetryReloadAsync(CancellationToken.None), Is.True);
            Assert.That(writes, Is.EqualTo(1));
            Assert.That(coordinator.ReloadPending, Is.False);
        }

        [Test]
        public async Task BusyRuntimeCannotModifyManagedMcp()
        {
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                Assert.That(method, Is.EqualTo("gui/mcp/list"));
                return Snapshot();
            }), new McpRuntimeStub(), () => null);
            await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => coordinator.DeleteAsync("managed", CancellationToken.None)).Code, Is.EqualTo("runtime_busy"));
        }

        [Test]
        public async Task ChangesRunBesideConversationsButNotDuringAProviderSwitch()
        {
            var gate = new RuntimeOperationGate();
            var saves = 0;
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list") return Snapshot();
                saves++;
                return new Dictionary<string, object> { { "saved", true } };
            }), new McpRuntimeStub(), gate.EnterOperation);
            using (gate.EnterOperation())
            {
                await coordinator.ReadAsync(CancellationToken.None);
                Assert.That(await coordinator.SaveAsync("managed", new Dictionary<string, object> { { "command", "x" } }, CancellationToken.None), Is.True,
                    "A running conversation holds an operation; MCP changes go beside it.");
            }
            await coordinator.ReadAsync(CancellationToken.None);
            using (gate.TryEnterTransition())
            {
                Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => coordinator.DeleteAsync("managed", CancellationToken.None)).Code,
                    Is.EqualTo("runtime_busy"));
            }
            Assert.That(saves, Is.EqualTo(1));
        }

        [Test]
        public async Task AnotherApplicationIsAllowedThenWrittenWithFreshVersionsAndNoRuntimeReload()
        {
            var calls = new List<string>();
            var version = 1;
            var authorized = false;
            var claude = false;
            var runtime = new McpRuntimeStub();
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list") return Snapshot("v" + version, authorized, claude);
                calls.Add(method + "@" + args["expectedVersion"]);
                if (method == "gui/mcp/apps/set")
                {
                    Assert.That(args["app"], Is.EqualTo("claude"));
                    authorized = (bool)args["authorized"];
                }
                else
                {
                    Assert.That(method, Is.EqualTo("gui/mcp/toggle"));
                    Assert.That(args["serverId"], Is.EqualTo("managed"));
                    claude = (bool)args["enabled"];
                }
                version++;
                return new Dictionary<string, object> { { "saved", true } };
            }), runtime, new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(coordinator.Applications.Single().Detected, Is.True);
            var wanted = new Dictionary<string, bool> { { "codex", false }, { "claude", true }, { "gemini", false } };

            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                coordinator.SetApplicationsAsync("managed", wanted, false, CancellationToken.None)).Code, Is.EqualTo("mcp_app_not_authorized"));
            Assert.That(calls, Is.Empty, "Nothing is allowed without the user's consent.");

            Assert.That(await coordinator.SetApplicationsAsync("managed", wanted, true, CancellationToken.None), Is.True);
            Assert.That(calls, Is.EqualTo(new[] { "gui/mcp/apps/set@v1", "gui/mcp/toggle@v2" }));
            Assert.That(coordinator.GetApplications("managed")["claude"], Is.True);
            Assert.That(runtime.ReloadCount, Is.Zero, "Only the Codex file needs the runtime to load MCP again.");

            Assert.That(await coordinator.SetManagedApplicationsAsync(new Dictionary<string, bool> { { "claude", false } }, CancellationToken.None), Is.True);
            Assert.That(calls.Last(), Is.EqualTo("gui/mcp/apps/set@v3"));
            Assert.That(coordinator.Applications.Single().Authorized, Is.False);
            Assert.That(coordinator.CanWrite, Is.True);
        }

        [Test]
        public async Task ABatchWritesEveryApplicationBeforeTheRuntimeLoadsMcpOnce()
        {
            var calls = new List<string>();
            var version = 1;
            var codex = false;
            var claude = false;
            var runtime = new McpRuntimeStub { OnReload = () => throw new InvalidOperationException() };
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list")
                {
                    var snapshot = Snapshot("v" + version, true, claude);
                    ((Dictionary<string, object>)((Dictionary<string, object>)((object[])snapshot["servers"])[0])["apps"])["codex"] = codex;
                    return snapshot;
                }
                calls.Add(args["app"] + "@" + args["expectedVersion"]);
                if ((string)args["app"] == "codex") codex = (bool)args["enabled"];
                else claude = (bool)args["enabled"];
                version++;
                return new Dictionary<string, object> { { "saved", true } };
            }), runtime, new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);

            var loaded = await coordinator.SetApplicationsAsync("managed",
                new Dictionary<string, bool> { { "claude", true }, { "codex", true } }, false, CancellationToken.None);

            Assert.That(calls, Is.EqualTo(new[] { "codex@v1", "claude@v2" }), "A failed load does not stop the other application.");
            Assert.That(runtime.ReloadCount, Is.EqualTo(1));
            Assert.That(loaded, Is.False);
            Assert.That(coordinator.ReloadPending, Is.True);
            Assert.That(coordinator.FollowsConfigurationFiles, Is.True);
        }

        [Test]
        public async Task ABatchWritesOnlyWhatTheUserChangedEvenIfAnotherEditShowsUpBetweenSteps()
        {
            var calls = new List<string>();
            var version = 1;
            var codex = false;
            var claude = true;
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) =>
            {
                if (method == "gui/mcp/list")
                {
                    var snapshot = Snapshot("v" + version, true, claude);
                    ((Dictionary<string, object>)((Dictionary<string, object>)((object[])snapshot["servers"])[0])["apps"])["codex"] = codex;
                    return snapshot;
                }
                calls.Add(args["app"] + "@" + args["expectedVersion"]);
                codex = (bool)args["enabled"];
                // Someone removes the server from Claude's file meanwhile.
                claude = false;
                version++;
                return new Dictionary<string, object> { { "saved", true } };
            }), new McpRuntimeStub(), new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);

            await coordinator.SetApplicationsAsync("managed",
                new Dictionary<string, bool> { { "claude", true }, { "codex", true } }, false, CancellationToken.None);

            Assert.That(calls, Is.EqualTo(new[] { "codex@v1" }), "Claude was left as the dialog showed it.");
            Assert.That(coordinator.CompletedWrites, Is.EqualTo(1));
        }

        [Test]
        public async Task OlderBackendsOfferNoOtherApplications()
        {
            var coordinator = new AuthenticationMcpCoordinator(Client((method, args) => Snapshot()), new McpRuntimeStub(),
                new RuntimeOperationGate().TryEnterTransition);
            await coordinator.ReadAsync(CancellationToken.None);
            Assert.That(coordinator.Applications, Is.Empty);
            Assert.That(coordinator.GetApplications("managed")["codex"], Is.False, "Codex follows the enabled flag.");
            Assert.That(coordinator.ExternalChangesPending, Is.False);
            Assert.That(coordinator.FollowsConfigurationFiles, Is.False, "Without application data the backend needs an explicit import.");
        }

        [TestCase("Wsl")]
        [TestCase("RemoteMacSsh")]
        [TestCase("RemoteUnixSsh")]
        public void NativeMcpFactoryNeverRedirectsRemoteTargetToLocal(string source)
        {
            Assert.That(AuthenticationCenterClient.CreateMcpManagementClient(source), Is.Null);
        }

        [TestCase("Wsl")]
        [TestCase("RemoteMacSsh")]
        [TestCase("RemoteUnixSsh")]
        [NonParallelizable]
        public void NativeMcpFactoryUsesConfiguredTargetWithoutOptIn(string source)
        {
            var previous = Environment.GetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH");
            try
            {
                Environment.SetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH", "unused-local-path.exe");
                Assert.That(AuthenticationCenterClient.CreateMcpManagementClient(source), Is.Null);
                var client = AuthenticationCenterClient.CreateMcpManagementClient(source,
                    new WslAppServerConfigSnapshot { DistributionName = "isolated" },
                    new RemoteMacSshConfigSnapshot { HostName = "example.invalid" });
                Assert.That(client, Is.Not.Null);
                Environment.SetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH", null);
                Assert.That(AuthenticationCenterClient.CreateMcpManagementClient(source,
                    new WslAppServerConfigSnapshot(), new RemoteMacSshConfigSnapshot()), Is.Not.Null);
            }
            finally { Environment.SetEnvironmentVariable("MYCODEX_AUTH_CORE_PATH", previous); }
        }

        private static AuthenticationCenterClient Client(Func<string, IDictionary<string, object>, IDictionary<string, object>> handler)
        {
            return new AuthenticationCenterClient("Test", (method, args, token) => Task.FromResult(handler(method, args)));
        }

        private static IDictionary<string, object> Snapshot()
        {
            return new Dictionary<string, object>
            {
                { "version", "v1" }, { "servers", new object[] { Server() } }
            };
        }

        private static IDictionary<string, object> Snapshot(string version, bool claudeAuthorized, bool claude)
        {
            var server = Server();
            server["apps"] = new Dictionary<string, object> { { "codex", false }, { "claude", claude }, { "gemini", false } };
            return new Dictionary<string, object>
            {
                { "version", version }, { "servers", new object[] { server } },
                { "applications", new object[] { new Dictionary<string, object> { { "id", "claude" }, { "detected", true }, { "authorized", claudeAuthorized } } } },
                { "applicationsOwnedElsewhere", false }, { "externalChangesPending", false }
            };
        }

        private static Dictionary<string, object> Server()
        {
            return new Dictionary<string, object>
            {
                { "id", "managed" }, { "enabled", false },
                { "config", new Dictionary<string, object>
                    {
                        { "command", "original" }, { "env", new Dictionary<string, object> { { "TOKEN", "synthetic" } } }
                    }
                }
            };
        }
    }

    internal sealed class McpRuntimeStub : IAppServerMcpClient
    {
        public List<AppServerMcpServerStatus> Servers = new List<AppServerMcpServerStatus>();
        public int ReloadCount;
        public Action OnReload;
        public Task<List<AppServerMcpServerStatus>> ListMcpServerStatusesAsync() => Task.FromResult(Servers);
        public Task ReloadMcpServerConfigAsync() { ReloadCount++; OnReload?.Invoke(); return Task.CompletedTask; }
        public Task<AppServerMcpServerOauthLoginResult> StartMcpServerOauthLoginAsync(string serverName, int? timeoutSecs = null) => throw new NotSupportedException();
        public Task<AppServerMcpResourceReadResult> ReadMcpResourceAsync(string server, string uri, string threadId = null, CancellationToken cancellationToken = default(CancellationToken)) => throw new NotSupportedException();
        public Task<AppServerMcpToolCallResult> CallMcpToolAsync(AppServerMcpToolCallRequest request, CancellationToken cancellationToken = default(CancellationToken)) => throw new NotSupportedException();
    }
}
