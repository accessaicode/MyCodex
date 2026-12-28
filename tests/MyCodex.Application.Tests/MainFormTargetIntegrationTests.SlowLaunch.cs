using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.Instances;
using MyCodex.Shared.Constants;
using MyCodex.WinForms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void PendingMarketplaceProbeIsReplacedOnReloadAndCancelledOnReconnect()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var probes = new List<CancellationToken>();
                fixture.Client.Probe = async token =>
                {
                    probes.Add(token);
                    await Task.Delay(Timeout.Infinite, token);
                    return false;
                };
                FormTestDriver.SetField(form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(form.GetType(), "GetConnectionStatusConnectedText"));
                var first = (Task)FormTestDriver.Invoke(form, "EnsureMyCodexOfficialMarketplaceRegisteredAsync");
                Assert.That(first.IsCompleted, Is.False);
                var second = (Task)FormTestDriver.Invoke(form, "EnsureMyCodexOfficialMarketplaceRegisteredAsync");
                Assert.That(probes, Has.Count.EqualTo(2));
                Assert.That(probes[0].IsCancellationRequested, Is.True);
                Assert.That(probes[1].IsCancellationRequested, Is.False);
                fixture.Client.Connect = () => Task.FromException(new InvalidOperationException("offline"));
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").CodexRuntimeSource = CodexRuntimeSources.RemoteUnixSsh;
                var reconnect = (Task)FormTestDriver.Invoke(form, "TryRecoverAppServerConnectionAsync", "connecting", "offline", false, true);
                PumpUntil(() => first.IsCompleted && second.IsCompleted && reconnect.IsCompleted);
                reconnect.GetAwaiter().GetResult();
                Assert.That(probes[1].IsCancellationRequested, Is.True);
                Assert.That(probes.Count, Is.EqualTo(2));
                Assert.That(FormTestDriver.Field<object>(form, "_marketplaceBootstrap"), Is.Null);
            }
        }

        [TestCase(CodexRuntimeSources.RemoteMacSsh)]
        [TestCase(CodexRuntimeSources.RemoteUnixSsh)]
        [TestCase(CodexRuntimeSources.Wsl)]
        public void RestoringSixteenUnixWorkspacesUsesOneProbe(string source)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var ssh = new RemoteMacFileSystemBridgeTests.FakeRemoteSshCommandExecutor();
                var wsl = new WslFileSystemBridgeTests.FakeWslCommandExecutor();
                var paths = Enumerable.Range(0, 16).Select(i => "/home/test/project " + i).ToArray();
                paths[1] = "/home/test/it's a project";
                var output = "missing\0plain\0" + string.Concat(Enumerable.Range(2, 14).Select(i => "branch=dev" + i + "\nsha=abc\norigin=\n\0"));
                ssh.Result = new RemoteSshCommandExecutionResult { StandardOutput = output };
                wsl.Result = new WslCommandExecutionResult { StandardOutput = output };
                FormTestDriver.SetField(form, "_remoteMacFileSystemBridge", new RemoteMacFileSystemBridge(ssh));
                FormTestDriver.SetField(form, "_wslFileSystemBridge", new WslFileSystemBridge(wsl));
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").CodexRuntimeSource = source;
                var workspaces = FormTestDriver.Field<List<WorkspaceInfo>>(form, "_recentWorkspaces");
                foreach (var path in paths)
                    workspaces.Add(new WorkspaceInfo { Id = FormTestDriver.InvokeStatic<string>(form.GetType(), "BuildWorkspaceId", path), RootPath = path });
                var task = (Task)FormTestDriver.Invoke(form, "RefreshKnownUnixWorkspaceGitInfoAsync");
                PumpUntil(() => task.IsCompleted);
                task.GetAwaiter().GetResult();
                var calls = source == CodexRuntimeSources.Wsl ? wsl.ArgumentsByCall : ssh.ArgumentsByCall;
                Assert.That(calls, Has.Count.EqualTo(1));
                Assert.That(calls.Single(), Is.EqualTo(paths));
                Assert.That((bool)FormTestDriver.Invoke(form, "IsWorkspacePathAvailable", paths[0]), Is.False);
                Assert.That((bool)FormTestDriver.Invoke(form, "IsWorkspacePathAvailable", paths[1]), Is.True);
                Assert.That(workspaces.Last().GitBranch, Is.EqualTo("dev15"));
                var writes = fixture.State.SaveCalls;
                FormTestDriver.InvokeAndWait(form, "RefreshKnownUnixWorkspaceGitInfoAsync");
                Assert.That(fixture.State.SaveCalls, Is.EqualTo(writes), "An unchanged scan must not rewrite remote state.");
                calls.Clear();
                FormTestDriver.InvokeAndWait(form, "LoadWorkspaceAsync", paths[15], false, true, false, false, true);
                Assert.That(calls, Is.Empty, "Restoring the last workspace must use the same scan.");
                Assert.That((bool)FormTestDriver.Invoke(form, "IsWorkspacePathAvailable", paths[0]), Is.False);
            }
        }

        [Test]
        public void RemoteLaunchDoesNotBlockInstallerPreparation()
        {
            using (var fixture = new TargetFormFixture())
            using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
            {
                var ssh = fixture.Catalog.AddSsh("Mac", new RemoteMacSshConfigSnapshot { HostName = "test.invalid", UserName = "test" });
                fixture.Catalog.SetRememberLastTarget(true, "windows");
                FormTestDriver.SetField(fixture.Form, "_targetStartupComplete", true);
                FormTestDriver.Invoke(fixture.Form, "PublishTargetStatus", TargetInstanceLifecycle.Running);
                TargetInstanceCoordinator owner = null;
                var launched = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                FormTestDriver.SetField(fixture.Form, "_targetLauncher", new TargetWindowLauncher(fixture.Catalog, fixture.Channel, fixture.Root, _ =>
                {
                    owner = TargetInstanceCoordinator.Acquire(fixture.Channel, ssh.Id, fixture.Root);
                    owner.StartServer(r => Task.FromResult(new TargetInstanceReply { Success = true }));
                    launched.SetResult(true);
                }, 150));
                var modal = false;
                try
                {
                    var opening = (Task)FormTestDriver.Invoke(fixture.Form, "OpenTargetWindowAsync", ssh.Id);
                    var prepare = Task.Run(async () =>
                    {
                        await launched.Task;
                        // The owner responds throughout, but takes longer to initialize than the no-response timeout.
                        await Task.Delay(450);
                        owner.UpdateStatus(new TargetInstanceStatus { Lifecycle = TargetInstanceLifecycle.Running });
                        await Task.Delay(150);
                        var coordinator = new TargetExitAllCoordinator(null,
                            () => TargetInstanceCoordinator.Discover(fixture.Channel, fixture.Root),
                            (record, request) => Task.Run(() => TargetInstanceCoordinator.SendToInstance(record, fixture.Root, request)));
                        Assert.That(coordinator.CaptureScope().Count, Is.EqualTo(2));
                        try { await coordinator.PrepareAsync(CancellationToken.None); }
                        finally { await coordinator.AbortAsync(); }
                    });
                    var deadline = DateTime.UtcNow.AddSeconds(4);
                    timer.Tick += (s, e) => EnumerateExitThreadWindows(GetExitCurrentThreadId(), (window, state) =>
                    {
                        var name = new System.Text.StringBuilder(64);
                        GetExitWindowClass(window, name, name.Capacity);
                        if (name.ToString() != "#32770" || GetExitWindow(window, 4) != fixture.Form.Handle) return true;
                        modal = true;
                        if (prepare.IsCompleted || DateTime.UtcNow > deadline)
                            PostExitWindowMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                        return true;
                    }, IntPtr.Zero);
                    timer.Start();
                    PumpUntil(() => opening.IsCompleted && prepare.IsCompleted);
                    opening.GetAwaiter().GetResult();
                    prepare.GetAwaiter().GetResult();
                    Assert.That(modal, Is.False);
                    Assert.That(fixture.Catalog.Load().LastOpenedTargetId, Is.EqualTo(ssh.Id));
                }
                finally { timer.Stop(); owner?.Dispose(); }
            }
        }
    }
}
