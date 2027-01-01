using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase("success")]
        [TestCase("partial")]
        [TestCase("cancel")]
        [TestCase("busy")]
        [TestCase("different-parent")]
        [TestCase("missing-parent")]
        [TestCase("restore")]
        [TestCase("open")]
        [TestCase("close-before-confirmation")]
        [TestCase("close-after-confirmation")]
        public void SubAgentBatch_OnlyCommitsConfirmedThreadsOnceAfterTheWindowCloses(string scenario)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var client = fixture.Client;
                client.Connect = () => Task.CompletedTask;
                client.DeletionCapabilities = new AppServerProtocolCapabilities { SupportsSubagentThreadFilters = true };
                FormTestDriver.SetField(form, "_connectionStatus", FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                var workspace = FormTestDriver.Invoke<WorkspaceInfo>(form, "CreateWorkspaceFromPath", fixture.Root, false);
                FormTestDriver.Field<List<WorkspaceInfo>>(form, "_recentWorkspaces").Add(workspace);
                var parent = new ChatSession { Id = "parent", ThreadId = "parent", WorkspaceId = workspace.Id };
                var children = new[] { "one", "two", "three" }.Select(id => new ChatSession
                {
                    Id = id, ThreadId = id, ParentThreadId = parent.ThreadId, IsSubAgent = true, WorkspaceId = workspace.Id
                }).ToList();
                var sessions = FormTestDriver.Field<List<ChatSession>>(form, "_sessions");
                sessions.Add(parent);
                sessions.AddRange(children);
                FormTestDriver.SetField(form, "_currentWorkspace", workspace);
                FormTestDriver.SetField(form, "_currentSession", parent);
                var snapshot = FormTestDriver.Invoke<AppStateSnapshot>(form, "CaptureStateSnapshot");
                var initialSaves = fixture.State.SaveCalls;
                var store = new DelayedDeletionStore(fixture.State);
                if (scenario == "restore") FormTestDriver.SetField(form, "_appStateStore", store);
                var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var calls = new List<string>();
                void Notify(string id) => FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client,
                    new AppServerEventArgs("thread_deleted", "deleted", threadId: id));
                client.Delete = id =>
                {
                    calls.Add(id);
                    if (id == "one")
                    {
                        Notify(id);
                        Notify(id);
                        return response.Task;
                    }
                    if (scenario == "partial" && id == "two")
                        return Task.FromException(new InvalidOperationException("test failure"));
                    return Task.CompletedTask;
                };
                client.BusyOnSecondRead = scenario == "busy";
                if (scenario == "different-parent") client.ReportedParent = "other";
                if (scenario == "missing-parent") client.ReportedParent = null;
                var readGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (scenario.StartsWith("close-"))
                    client.BeforeDeletionRead = index => index == (scenario == "close-before-confirmation" ? 1 : 5)
                        ? readGate.Task : Task.CompletedTask;
                var operations = FormTestDriver.Invoke<SubAgentWorkbenchOperations>(form, "CreateSubAgentWorkbenchOperations", workspace, parent);
                using (var owner = new SubAgentWorkbenchForm(parent, children, operations))
                using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
                {
                    var handle = owner.Handle;
                    var workbenches = FormTestDriver.Field<Dictionary<string, SubAgentWorkbenchForm>>(form, "_subAgentWorkbenches");
                    workbenches[parent.Id] = owner;
                    var chat = FormTestDriver.Single<ChatWorkbenchControl>(owner);
                    var previousStatus = chat.StatusText;
                    var confirmed = false;
                    timer.Tick += (sender, args) => EnumerateExitThreadWindows(GetExitCurrentThreadId(), (window, state) =>
                    {
                        var name = new StringBuilder(64);
                        GetExitWindowClass(window, name, name.Capacity);
                        if (name.ToString() != "#32770" || GetExitWindow(window, 4) != handle) return true;
                        confirmed = true;
                        PostExitWindowMessage(window, 0x0111, new IntPtr(scenario == "cancel" ? 7 : 6), IntPtr.Zero);
                        return false;
                    }, IntPtr.Zero);
                    timer.Start();
                    var deletion = owner.DeleteAllSubAgentsAsync();
                    if (client.BeforeDeletionRead != null)
                    {
                        Assert.That(deletion.IsCompleted, Is.False);
                        owner.Close();
                        if (scenario == "close-after-confirmation")
                        {
                            Assert.That(confirmed, Is.True);
                            Assert.That(operations.IsDeletionPending("one"), Is.True);
                            Assert.That(operations.IsDeletionPending("unrelated"), Is.False);
                        }
                        readGate.SetResult(true);
                    }
                    PumpUntil(() => deletion.IsCompleted || calls.Count > 0);
                    timer.Stop();
                    if (scenario == "cancel" || scenario == "busy" || scenario.EndsWith("-parent") || scenario == "close-before-confirmation")
                    {
                        deletion.GetAwaiter().GetResult();
                        Assert.That(confirmed, Is.EqualTo(scenario == "cancel" || scenario == "busy"));
                        if (scenario == "cancel") Assert.That(chat.StatusText, Is.EqualTo(previousStatus));
                        if (scenario == "close-before-confirmation") Assert.That(client.DeletionReads, Is.EqualTo(1));
                        Assert.That(operations.IsDeletionPending("one"), Is.False);
                        Assert.That(client.ParentRefreshes, Is.Zero);
                        Assert.That(calls, Is.Empty);
                        Assert.That(sessions.Count, Is.EqualTo(4));
                        Assert.That(fixture.State.SaveCalls, Is.EqualTo(initialSaves));
                        return;
                    }
                    if (deletion.IsCompleted) deletion.GetAwaiter().GetResult();
                    Assert.That(calls, Is.EqualTo(new[] { "one" }));
                    Assert.That(client.DeletionReads, Is.EqualTo(6));
                    Assert.That(client.DeletionLists, Is.EqualTo(6));
                    if (scenario != "open" && !owner.IsDisposed) owner.Close();
                    Assert.That(fixture.State.SaveCalls, Is.EqualTo(initialSaves));
                    if (scenario == "restore")
                    {
                        FormTestDriver.Invoke(form, "ReloadLocalStateForCurrentRuntimeProfile", false, snapshot);
                        Assert.That(sessions.Select(item => item.ThreadId), Is.EquivalentTo(new[] { "parent", "two", "three" }));
                    }
                    FormTestDriver.Invoke(form, "FileMenuItem_Popup", null, EventArgs.Empty);
                    var reload = FormTestDriver.Field<MenuItem>(form, "_targetReloadMenuItem");
                    Assert.That(reload.Enabled, Is.False);
                    Assert.That(FormTestDriver.Invoke<Task<bool>>(form, "PrepareTargetExitAsync", "exit", false).GetAwaiter().GetResult(), Is.False);
                    response.SetResult(true);
                    if (scenario == "restore")
                    {
                        PumpUntil(() => store.Saving || deletion.IsCompleted);
                        Assert.That(deletion.IsCompleted, Is.False);
                        Assert.That(FormTestDriver.Invoke<Task<bool>>(form, "PrepareTargetExitAsync", "exit", false).GetAwaiter().GetResult(), Is.False);
                        store.Release.SetResult(true);
                    }
                    PumpUntil(() => deletion.IsCompleted);
                    deletion.GetAwaiter().GetResult();
                    if (scenario == "open") Assert.That(FormTestDriver.Single<ListView>(owner).Items, Is.Empty);
                    Notify("three");
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client,
                        new AppServerEventArgs("turn_started", "late", threadId: "three"));
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client,
                        new AppServerEventArgs("agent_activity", "late", threadId: "parent",
                            subAgentActivity: new AppServerSubAgentActivity { AgentThreadId = "three", Kind = "started" }));
                    Assert.That(FormTestDriver.Invoke<bool>(form, "IsThreadBusy", "three"), Is.False);
                    Assert.That(FormTestDriver.Field<System.Windows.Forms.Timer>(form, "_automaticThreadSyncFollowUpTimer").Enabled, Is.False);
                    Assert.That(FormTestDriver.Field<System.Windows.Forms.Timer>(form, "_localThreadSessionWatchDebounceTimer").Enabled, Is.False);
                    Assert.That(client.ParentRefreshes, Is.Zero);
                    FormTestDriver.Invoke(form, "FileMenuItem_Popup", null, EventArgs.Empty);
                    Assert.That(reload.Enabled, Is.True);
                    Assert.That(calls, Is.EqualTo(new[] { "one", "two", "three" }));
                    Assert.That(fixture.State.SaveCalls, Is.EqualTo(initialSaves + 1));
                    Assert.That(sessions.Select(item => item.ThreadId), Is.EqualTo(
                        scenario == "partial" ? new[] { "parent", "two" } : new[] { "parent" }));
                    Assert.That(fixture.State.Load().Sessions.Select(item => item.ThreadId), Is.EquivalentTo(sessions.Select(item => item.ThreadId)));
                    Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession").ThreadId, Is.EqualTo(parent.ThreadId));
                    var stale = new AppServerThreadSummary { ThreadId = "three", ParentThreadId = parent.ThreadId };
                    Assert.That(FormTestDriver.Invoke<bool>(form, "MergeSubAgentSessions", parent, new[] { stale }), Is.False);
                    Assert.That(FormTestDriver.Field<SessionDeletionBatch>(form, "_activeDeletion"), Is.Null);
                }
            }
        }

        private sealed class DelayedDeletionStore : IRuntimeConfigAppStateStore
        {
            private readonly StateStore _state;
            public DelayedDeletionStore(StateStore state) { _state = state; }
            public bool Saving;
            public TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public AppStateSnapshot Load() => _state.Load();
            public AppStateSnapshot Load(AppConfigSnapshot config) => Load();
            public void Save(AppStateSnapshot snapshot) => throw new AssertionException("Synchronous save");
            public void Save(AppStateSnapshot snapshot, AppConfigSnapshot config) => Save(snapshot);
            public void SaveMessageActivity(ChatSession session) => throw new NotSupportedException();
            public AppStateSnapshot UpdateOfficeWorkspaces(AppConfigSnapshot config, System.Func<AppStateSnapshot, bool> update) => throw new NotSupportedException();
            public async Task<AppStateSnapshot> SaveAsync(AppStateSnapshot snapshot, AppConfigSnapshot runtime)
            {
                Saving = true;
                await Release.Task;
                _state.Save(snapshot);
                return null;
            }
        }

        private sealed partial class OfflineClient : IAppServerSubAgentClient
        {
            public AppServerProtocolCapabilities DeletionCapabilities;
            public Func<string, Task> Delete;
            public int DeletionReads;
            public int DeletionLists;
            public bool BusyOnSecondRead;
            public int ParentRefreshes;
            public string ReportedParent = "parent";
            public Func<int, Task> BeforeDeletionRead;

            public new Task DeleteThreadAsync(string threadId) => Delete(threadId);

            public new async Task<AppServerThreadDetails> ReadSubAgentForDeletionAsync(string threadId)
            {
                DeletionReads++;
                if (BeforeDeletionRead != null) await BeforeDeletionRead(DeletionReads);
                return new AppServerThreadDetails
                {
                    ThreadId = threadId, ParentThreadId = ReportedParent,
                    ThreadStatus = new AppServerThreadStatus { Type = BusyOnSecondRead && DeletionReads > 3 ? "active" : "notLoaded" }
                };
            }

            public new Task<List<AppServerThreadSummary>> ListSubAgentThreadsAsync(string parentThreadId,
                CancellationToken token, bool includeArchived = false)
            {
                if (DeletionCapabilities == null) return base.ListSubAgentThreadsAsync(parentThreadId, token, includeArchived);
                if (!includeArchived) ParentRefreshes++;
                Assert.That(includeArchived, Is.True);
                DeletionLists++;
                return Task.FromResult(new List<AppServerThreadSummary>());
            }
        }
    }
}
