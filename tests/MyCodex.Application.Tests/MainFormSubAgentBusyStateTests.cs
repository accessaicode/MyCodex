using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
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
    public sealed class MainFormSubAgentBusyStateTests
    {
        [Test]
        public void RetryNotice_KeepsTheTurnBusyUntilFinalFailure()
        {
            WithForm((form, client) =>
            {
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").TurnCompletedNotificationMode = NotificationPromptMode.Off;
                Event(form, client, "turn_started", "parent");
                Event(form, client, "turn_retrying", "parent");
                Assert.That(FormTestDriver.Invoke(form, "IsThreadBusy", "parent"), Is.True);
                Event(form, client, "turn_failed", "parent");
                Assert.That(FormTestDriver.Invoke(form, "IsThreadBusy", "parent"), Is.False);
            });
        }

        [TestCase("turn_failed", NotificationPromptMode.Sound, true)]
        [TestCase("turn_failed", NotificationPromptMode.Off, false)]
        [TestCase("turn_interrupted", NotificationPromptMode.Sound, false)]
        public void FinalFailure_UsesTheFailureSoundOnlyWhenCompletionSoundIsOn(string terminalEvent, NotificationPromptMode mode, bool expected)
        {
            WithForm((form, client) =>
            {
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").TurnCompletedNotificationMode = mode;
                Event(form, client, "turn_started", "parent");
                Event(form, client, terminalEvent, "parent");
                // Repeated terminal notifications must not replay it once the turn is no longer busy.
                Event(form, client, terminalEvent, "parent");

                var players = FormTestDriver.Field<Dictionary<string, System.Media.SoundPlayer>>(form, "_notificationSoundPlayers");
                Assert.That(players.ContainsKey("Error.wav"), Is.EqualTo(expected));
                Assert.That(players.ContainsKey("End of session.wav"), Is.False);
            });
        }

        [TestCase("idle")]
        [TestCase("notLoaded")]
        [TestCase("systemError")]
        [TestCase(null)]
        [TestCase("futureStatus")]
        public void MessageToCompletedAgentDoesNotLeaveParentWorking(string observedStatus)
        {
            WithForm((form, client) =>
            {
                client.Status = "active";
                Activity(form, client, "started");
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.True);

                client.Status = "idle";
                Activity(form, client, "completed");
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.False);

                // Recorded sequence: completed, then send_message (no new turn), then parent finishes.
                client.Status = observedStatus;
                Activity(form, client, "interacted");
                Event(form, client, "turn_completed", "parent");
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.False,
                    "Sending a message to a completed agent must not leave its parent working.");
                Assert.That(FormTestDriver.Field<SubAgentRuntimeState>(form, "_subAgentState").GetStatus("child"), Is.EqualTo("completed"));
                Assert.That(form.Text, Does.Not.Contain(UiLocalization.Text("MainForm.WindowStatus.Working", "Working")));
            });
        }

        [Test]
        public void RealFollowupKeepsParentWorkingUntilChildCompletes()
        {
            WithForm((form, client) =>
            {
                client.Status = "idle";
                Activity(form, client, "completed");
                client.Status = "active";
                Activity(form, client, "interacted");
                Event(form, client, "turn_completed", "parent");
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.True);
                Assert.That(form.Text, Does.Contain(UiLocalization.Text("MainForm.WindowStatus.Working", "Working")));
                client.Status = "idle";
                Activity(form, client, "completed");
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.False);
            });
        }

        [TestCase("turn_started", "child", "idle", true)]
        [TestCase("turn_completed", "child", "active", false)]
        [TestCase("turn_completed", "parent", "active", true)]
        [TestCase("thread_status_changed", "child", "idle", true)]
        [TestCase("thread_status_changed", "child", "active", false)]
        public void PendingReadRespectsNewerEventsForTheSameThread(string eventType, string eventThread, string snapshotStatus, bool working)
        {
            WithForm((form, client) =>
            {
                client.Status = working ? "idle" : "active";
                Activity(form, client, working ? "completed" : "started");
                client.PendingRead = new TaskCompletionSource<AppServerThreadDetails>();
                var read = (Task<AppServerThreadDetails>)FormTestDriver.Invoke(form, "ReadSubAgentThreadAsync", "child");
                if (eventType == "thread_status_changed")
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client, new AppServerEventArgs(eventType, eventType, threadId: eventThread,
                            threadStatus: new AppServerThreadStatus { Type = working ? "active" : "idle" }));
                else Event(form, client, eventType, eventThread);
                client.PendingRead.SetResult(new AppServerThreadDetails
                {
                    ThreadId = "child", ThreadStatus = new AppServerThreadStatus { Type = snapshotStatus }
                });
                var timer = Stopwatch.StartNew();
                while (!read.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(5))
                {
                    System.Windows.Forms.Application.DoEvents();
                    Thread.Sleep(1);
                }
                Assert.That(read.IsCompleted, Is.True);
                read.GetAwaiter().GetResult();
                Assert.That(FormTestDriver.Invoke(form, "IsSessionWorking", FormTestDriver.Field<object>(form, "_currentSession")), Is.EqualTo(working));
            });
        }

        [Test]
        public void SubagentPollingRunsWhileBusyAndOnceForAnIdleConversation()
        {
            WithForm((form, client) =>
            {
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").TurnCompletedNotificationMode = NotificationPromptMode.Off;
                Tick(form);
                Tick(form);
                Assert.That(client.ListCalls, Is.EqualTo(1), "An idle conversation is listed once.");
                Event(form, client, "turn_started", "parent");
                var busyStart = client.ListCalls;
                Tick(form);
                Tick(form);
                Assert.That(client.ListCalls, Is.EqualTo(busyStart + 2), "A running turn may spawn agents, so it is polled.");
                Event(form, client, "turn_completed", "parent");
                var idleStart = client.ListCalls;
                Tick(form);
                Tick(form);
                Assert.That(client.ListCalls, Is.EqualTo(idleStart + 1), "The finished conversation is listed once more.");
            });
        }

        [Test]
        public void FinishedSpawnInTheCurrentConversationListsItsAgentsAtOnce()
        {
            WithForm((form, client) =>
            {
                Collaboration(form, client, "spawnAgent", "inProgress", "parent");
                Assert.That(client.ListCalls, Is.Zero, "The agent's thread may not exist before the spawn finishes.");
                Collaboration(form, client, "spawnAgent", "completed", "other-conversation");
                Assert.That(client.ListCalls, Is.Zero);
                Collaboration(form, client, "wait", "completed", "parent");
                Assert.That(client.ListCalls, Is.Zero);
                Collaboration(form, client, "spawnAgent", "completed", "parent");
                Assert.That(client.ListCalls, Is.EqualTo(1));
                Activity(form, client, "started");
                Assert.That(client.ListCalls, Is.EqualTo(1), "A listed agent starting another turn needs no new listing.");
                FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client, new AppServerEventArgs("subagent_activity", "started", threadId: "parent",
                    subAgentActivity: new AppServerSubAgentActivity { AgentThreadId = "unlisted", Kind = "started" }));
                Assert.That(client.ListCalls, Is.EqualTo(2));
            });
        }

        private static void Tick(MainForm form)
        {
            FormTestDriver.Invoke(form, "LocalSubAgentThreadSyncTimer_Tick", null, EventArgs.Empty);
        }

        private static void Collaboration(MainForm form, Client client, string tool, string status, string threadId)
        {
            FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client, new AppServerEventArgs("collab_agent_tool_call", tool, threadId: threadId,
                itemId: tool + status, collaboration: new AppServerCollaborationActivity { Tool = tool, Status = status, ReceiverThreadIds = new[] { "child" } }));
        }

        private static void Event(MainForm form, Client client, string eventType, string threadId)
        {
            FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client, new AppServerEventArgs(eventType, eventType, threadId: threadId, turnId: "turn"));
        }

        private static void Activity(MainForm form, Client client, string kind)
        {
            FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", client, new AppServerEventArgs("subagent_activity", kind, threadId: "parent",
                    subAgentActivity: new AppServerSubAgentActivity { AgentThreadId = "child", Kind = kind }));
        }

        private static void WithForm(Action<MainForm, Client> check)
        {
            var paths = new AppConfigService(Path.Combine(TestContext.CurrentContext.WorkDirectory,
                "subagent-busy-" + Guid.NewGuid().ToString("N")));
            var config = new JsonAppConfigStore(paths);
            var runtime = new CodexRuntimeManager(paths);
            using (var client = new Client(runtime, config))
            using (var form = new MainForm(client, new JsonAppStateStore(paths), config, paths, new Reader(), runtime))
            {
                try
                {
                    var handle = form.Handle;
                    var parent = new ChatSession { Id = "parent", ThreadId = "parent" };
                    var sessions = (List<ChatSession>)FormTestDriver.Field<object>(form, "_sessions");
                    sessions.Add(parent);
                    sessions.Add(new ChatSession { Id = "child", ThreadId = "child", ParentThreadId = "parent", IsSubAgent = true });
                    typeof(MainForm).GetField("_currentSession", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, parent);
                    check(form, client);
                }
                finally
                {
                    // Do not run FormClosed: it also stops the user's authentication backend.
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

        private sealed class Client : AppServerClient, IAppServerClient, IAppServerSubAgentClient
        {
            public string Status { get; set; }
            public int ListCalls { get; private set; }
            public new Task<List<AppServerThreadSummary>> ListSubAgentThreadsAsync(string parentThreadId, CancellationToken cancellationToken, bool includeArchived = false)
            {
                ListCalls++;
                return Task.FromResult(new List<AppServerThreadSummary>());
            }
            public TaskCompletionSource<AppServerThreadDetails> PendingRead { get; set; }
            public Client(CodexRuntimeManager runtime, IAppConfigStore config) : base(runtime, config) { }
            public new Task<AppServerThreadDetails> ReadThreadAsync(string threadId)
            {
                if (PendingRead != null) return PendingRead.Task;
                return Task.FromResult(new AppServerThreadDetails
                {
                    ThreadId = threadId,
                    ThreadStatus = new AppServerThreadStatus { Type = Status }
                });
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
