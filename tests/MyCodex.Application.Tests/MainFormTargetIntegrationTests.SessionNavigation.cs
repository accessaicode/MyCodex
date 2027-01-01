using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void ResumedSessionOnlyReportsAndSavesAnActualGoalRemoval(bool hadGoal)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "resume");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                if (hadGoal) session.ThreadGoalObjective = "Finish report";
                var timeline = FormTestDriver.Invoke<ActivityTimelineState>(form, "EnsureThreadActivityTimelineState", session.ThreadId);
                var saves = fixture.State.SaveCalls;
                var cleared = new AppServerEventArgs("thread_goal_cleared", "Goal cleared", session.ThreadId);
                FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", fixture.Client, cleared);
                FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", fixture.Client, cleared);

                Assert.Multiple(() =>
                {
                    Assert.That(session.ThreadGoalObjective, Is.Null);
                    Assert.That(timeline.HasItems, Is.EqualTo(hadGoal));
                    Assert.That(fixture.State.SaveCalls - saves, Is.EqualTo(hadGoal ? 1 : 0));
                    Assert.That(FormTestDriver.Invoke<bool>(form, "IsThreadCurrentlyRunning", session.ThreadId), Is.False);
                });
            }
        }

        [TestCase(false, "selected message")]
        [TestCase(true, "last message")]
        public void EnterAndAltEnterOpenTheSelectedAndManuallyReadMessages(bool manual, string expected)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var config = fixture.Config.Load();
                config.MessageDetailPreviewMode = MessageDetailPreviewMode.Text;
                FormTestDriver.SetField(form, "_appConfigSnapshot", config);
                var history = FormTestDriver.Field<ChatHistoryListBox>(form, "_chatHistoryListBox");
                history.Items.Add(ChatHistoryItemFactory.Create("User", "selected message"));
                history.Items.Add(ChatHistoryItemFactory.Create("User", "last message"));
                history.SelectSingleIndex(0);
                Assert.That(FormTestDriver.Invoke<bool>(form, "HandleScreenReaderHotkey", Keys.Alt | Keys.End), Is.True);

                string shown = null;
                form.BeginInvoke(new Action(() =>
                {
                    var viewer = System.Windows.Forms.Application.OpenForms.OfType<StructuredMessageViewerForm>().Single();
                    shown = viewer.Controls.OfType<RichTextBox>().Single().Text;
                    viewer.Close();
                }));
                if (manual)
                    FormTestDriver.Invoke(form, "HandleScreenReaderHotkey", Keys.Alt | Keys.Enter);
                else
                    FormTestDriver.Invoke(form, "ChatHistoryListBox_KeyDown", history, new KeyEventArgs(Keys.Enter));
                Assert.That(shown, Is.EqualTo(expected));
                Assert.That(history.PrimaryChatHistoryItem, Is.SameAs(history.Items[0]));
            }
        }

        [TestCase("loading")]
        [TestCase("loaded")]
        [TestCase("cached")]
        public void SessionNavigation_TabEntersTheNewSessionWithoutWaitingForStorage(string phase)
        {
            using (var host = new Panel())
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                FormTestDriver.AttachOfflineMainForm(host, form);
                var workspace = FormTestDriver.Invoke<WorkspaceInfo>(form, "CreateWorkspaceFromPath", fixture.Root, false);
                FormTestDriver.Field<List<WorkspaceInfo>>(form, "_recentWorkspaces").Add(workspace);
                FormTestDriver.SetField(form, "_currentWorkspace", workspace);
                var previous = new ChatSession { Id = "old", ThreadId = "old", WorkspaceId = workspace.Id };
                var next = new ChatSession { Id = "next", ThreadId = "next", WorkspaceId = workspace.Id, Title = "Next" };
                if (phase == "loaded") next.ThreadGoalObjective = "Removed goal";
                FormTestDriver.Field<List<ChatSession>>(form, "_sessions").AddRange(new[] { previous, next });
                FormTestDriver.SetField(form, "_currentSession", previous);
                FormTestDriver.Invoke(form, "RefreshSessionList");
                form.Show();
                var list = FormTestDriver.Field<ListView>(form, "_sessionList");
                var history = FormTestDriver.Field<ChatHistoryListBox>(form, "_chatHistoryListBox");
                history.Items.AddRange(Enumerable.Range(0, 15).Select(i => new ChatHistoryItem { ThreadId = "old", FullText = "old " + i }).ToArray());
                history.SelectSingleIndex(11);
                history.ProcessExplorerSelectionKeyForTests(Keys.Control | Keys.A);

                var read = new TaskCompletionSource<AppServerThreadDetails>();
                var goal = new TaskCompletionSource<AppServerThreadGoal>();
                fixture.Client.NavigationHistory = read.Task;
                fixture.Client.NavigationGoal = goal.Task;
                if (phase == "cached")
                    FormTestDriver.Field<SessionHistoryStateStore>(form, "_sessionHistoryStateStore").Store(next.ThreadId,
                        new[] { new ChatHistoryItem { ThreadId = "next", FullText = "Answer" } });

                FormTestDriver.Invoke(form, "SelectSessionInList", next.Id);
                FormTestDriver.Invoke(form, "FocusSessionList");
                SetFocus(list.Handle);
                Assert.That(list.Focused, Is.True);
                var saves = fixture.State.SaveCalls;
                var enter = new KeyEventArgs(Keys.Enter);
                FormTestDriver.Invoke(form, "SessionList_KeyDown", list, enter);
                Assert.That(enter.SuppressKeyPress && enter.Handled, Is.True);
                Assert.That(list.Focused, Is.True);

                void CompleteLoad()
                {
                    goal.SetResult(phase == "cached" ? new AppServerThreadGoal { Objective = "Study", TokensUsed = 7 } : null);
                    read.SetResult(new AppServerThreadDetails
                    {
                        ThreadId = next.ThreadId,
                        Messages = { new AppServerThreadMessage { ThreadId = next.ThreadId, Sender = "Codex", Content = "Answer" } }
                    });
                    PumpUntil(() => (phase != "cached" || next.ThreadGoalTokensUsed == 7) &&
                        history.Items.Cast<ChatHistoryItem>().Any(item => item.FullText.Contains("Answer")));
                }

                if (phase == "loaded") CompleteLoad();
                FormTestDriver.PreprocessPlainKey(list, Keys.Tab);
                Assert.That(history.Focused, Is.True);
                Assert.That(history.PrimaryChatHistoryItem.FullText, Does.Contain(next.Title));
                if (phase != "loaded") CompleteLoad();
                Assert.That(history.Focused, Is.True);
                Assert.That(history.FocusedIndex, Is.Zero);
                Assert.That(history.GetSelectedIndicesInDisplayOrder(), Is.EqualTo(new[] { 0 }));
                Assert.That(SendMessage(history.Handle, 0x019F, IntPtr.Zero, IntPtr.Zero), Is.EqualTo(IntPtr.Zero)); // LB_GETCARETINDEX
                Assert.That(fixture.State.SaveCalls, Is.EqualTo(saves));

                var pending = FormTestDriver.Field<DeferredAction>(form, "_backgroundStateSave");
                Assert.That(pending.IsPending, Is.True);
                pending.Cancel();
                FormTestDriver.InvokeAndWait(form, "SaveBackgroundStateAsync");
                var saved = fixture.State.Load();
                Assert.That(saved.CurrentCodingSessionId, Is.EqualTo(next.Id));
                var savedSession = saved.Sessions.Single(session => session.Id == next.Id);
                Assert.That(savedSession.ThreadGoalObjective, Is.EqualTo(phase == "cached" ? "Study" : null));
                if (phase == "cached") Assert.That(savedSession.ThreadGoalTokensUsed, Is.EqualTo(7));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SessionList_CtrlEnterAndContextMenuOpenOneDetachedWindow(bool keyboard)
        {
            using (var host = new Panel())
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                FormTestDriver.AttachOfflineMainForm(host, form);
                var workspace = FormTestDriver.Invoke<WorkspaceInfo>(form, "CreateWorkspaceFromPath", fixture.Root, false);
                FormTestDriver.Field<List<WorkspaceInfo>>(form, "_recentWorkspaces").Add(workspace);
                FormTestDriver.SetField(form, "_currentWorkspace", workspace);
                var current = new ChatSession { Id = "old", ThreadId = "old", WorkspaceId = workspace.Id };
                var selected = new ChatSession { Id = "next", ThreadId = "next", WorkspaceId = workspace.Id, Title = "Next" };
                FormTestDriver.Field<List<ChatSession>>(form, "_sessions").AddRange(new[] { current, selected });
                FormTestDriver.SetField(form, "_currentSession", current);
                FormTestDriver.Invoke(form, "RefreshSessionList");
                form.Show();
                fixture.Client.NavigationHistory = Task.FromResult(new AppServerThreadDetails { ThreadId = selected.ThreadId });
                FormTestDriver.Invoke(form, "SelectSessionInList", selected.Id);
                var list = FormTestDriver.Field<ListView>(form, "_sessionList");
                var windows = FormTestDriver.Field<Dictionary<string, SessionWorkbenchForm>>(form, "_sessionWorkbenches");

                void Open()
                {
                    if (!keyboard)
                    {
                        FormTestDriver.Field<MenuItem>(form, "_sessionOpenInWindowMenuItem").PerformClick();
                        return;
                    }
                    var ctrlEnter = new KeyEventArgs(Keys.Control | Keys.Enter);
                    FormTestDriver.Invoke(list, "OnKeyDown", ctrlEnter);
                    Assert.That(ctrlEnter.SuppressKeyPress && ctrlEnter.Handled, Is.True);
                }

                Open();
                Assert.That(windows.Keys, Is.EqualTo(new[] { selected.Id }));
                using (var window = windows[selected.Id])
                {
                    Assert.That(window.Visible, Is.True);
                    Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession"), Is.SameAs(current),
                        "Opening a detached window must not switch the main window's session.");
                    Open();
                    Assert.That(windows[selected.Id], Is.SameAs(window), "The session already has a window, so it is reused.");
                    window.Close();
                }
                Assert.That(windows, Is.Empty);
            }
        }

        // Focus only the test thread's hidden child window, without activating a desktop window.
        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr window);

        private sealed partial class OfflineClient
        {
            public Task<AppServerThreadDetails> NavigationHistory;
            public Task<AppServerThreadGoal> NavigationGoal;
            public new Task<AppServerThreadDetails> ReadThreadAsync(string threadId) => NavigationHistory ?? base.ReadThreadAsync(threadId);
            public new Task<AppServerThreadGoal> GetThreadGoalAsync(string threadId, string path, ApprovalMode? mode) =>
                NavigationGoal ?? base.GetThreadGoalAsync(threadId, path, mode);
        }
    }
}
