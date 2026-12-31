using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void SendingAndRefreshingPreservesPlanChangesInTheMessageList(bool cached)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "plan-notices");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                var items = FormTestDriver.Field<List<ChatHistoryItem>>(form, "_allChatHistoryItems");
                var display = FormTestDriver.Field<SessionHistoryDisplayBuilder>(form, "_sessionHistoryDisplayBuilder");
                var sender = FormTestDriver.InvokeStatic<string>(typeof(ChatHistoryItemFactory), "GetUserSenderText");
                FormTestDriver.Invoke(form, "SetSessionPlanMode", session, true, true);
                var enabled = items.Last();
                FormTestDriver.Invoke(form, "AddSendTargetHistoryItem", session, sender, "first");
                var first = items.Last();
                FormTestDriver.Invoke(form, "SetSessionPlanMode", session, false, true);
                var disabled = items.Last();
                var phone = new ChatHistoryItem { Sender = sender, MarkdownText = "mobile", Category = ChatHistoryCategory.Conversation };
                var fromPhone = display.PreserveNotices(session, new[] { first, phone }, items);
                Assert.That(fromPhone, Is.EqualTo(new[] { enabled, first, disabled, phone }));
                FormTestDriver.Invoke(form, "AddSendTargetHistoryItem", session, sender, "first");
                var next = items.Last();
                var stale = new[] { first };
                ChatHistoryItem[] Preserve(string id, ChatHistoryItem[] refreshed) =>
                    display.PreserveNotices(new ChatSession { Id = id }, refreshed, items);
                Assert.That(Preserve("different-session", stale), Is.SameAs(stale));
                Assert.That(Preserve(session.Id, stale),
                    Is.EqualTo(new[] { enabled, first, disabled }));
                var history = FormTestDriver.Invoke<ChatHistoryItem[]>(display, "BuildDisplayChatHistoryItems",
                    session, true, new[] { first, next });
                var result = new SessionHistoryLoadResult(cached ? SessionHistoryLoadResultKind.CachedHistory :
                    SessionHistoryLoadResultKind.LoadedRemoteHistory, history, null, SessionHistoryLoadStatusPriority.None);
                for (var i = 0; i < 2; i++) FormTestDriver.Invoke(form, "ApplySessionHistoryLoadResult", result);
                var list = FormTestDriver.Field<ChatHistoryListBox>(form, "_chatHistoryListBox");
                Assert.That(list.Items.Cast<ChatHistoryItem>().Skip(history.Length - 2),
                    Is.EqualTo(new[] { enabled, first, disabled, next }));
            }
        }

        [Test]
        public void NoticesStayAfterEarlierPromptsWhenHistoryIsLoadingOrTemporarilyShort()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "plan-loading");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                var display = FormTestDriver.Field<SessionHistoryDisplayBuilder>(form, "_sessionHistoryDisplayBuilder");
                var items = FormTestDriver.Field<List<ChatHistoryItem>>(form, "_allChatHistoryItems");
                items.Clear();
                items.AddRange(FormTestDriver.Invoke<ChatHistoryItem[]>(display, "BuildLoadingChatHistoryItems", session, true));
                FormTestDriver.Invoke(form, "SetSessionPlanMode", session, true, true);
                var notice = items.Last();
                var earlier = new ChatHistoryItem { Sender = "User", Category = ChatHistoryCategory.Conversation };
                var later = new ChatHistoryItem { Sender = "User", Category = ChatHistoryCategory.Conversation };
                var newest = new ChatHistoryItem { Sender = "User", Category = ChatHistoryCategory.Conversation };
                void Show(params ChatHistoryItem[] rows) => FormTestDriver.Invoke(form, "ApplySessionHistoryLoadResult",
                    new SessionHistoryLoadResult(SessionHistoryLoadResultKind.CachedHistory, rows, null, SessionHistoryLoadStatusPriority.None));
                Show(earlier, later);
                Assert.That(items, Is.EqualTo(new[] { earlier, later, notice }));
                Show(earlier);
                Show(earlier, later, newest);
                Assert.That(items, Is.EqualTo(new[] { earlier, later, notice, newest }));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PlanNoticePrecedesItsPromptWhenHistoryFinishesLoading(bool confirmed)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "plan-send-loading");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                var display = FormTestDriver.Field<SessionHistoryDisplayBuilder>(form, "_sessionHistoryDisplayBuilder");
                var items = FormTestDriver.Field<List<ChatHistoryItem>>(form, "_allChatHistoryItems");
                items.Clear();
                items.AddRange(FormTestDriver.Invoke<ChatHistoryItem[]>(display, "BuildLoadingChatHistoryItems", session, true));
                var sender = FormTestDriver.InvokeStatic<string>(typeof(ChatHistoryItemFactory), "GetUserSenderText");
                FormTestDriver.Invoke(form, "SetSessionPlanMode", session, true, true);
                var notice = items.Last();
                FormTestDriver.Invoke(form, "AddSendTargetHistoryItem", session, sender, "new");
                var prompt = items.Last();
                var old = new ChatHistoryItem { Sender = sender, FullText = "old", Category = ChatHistoryCategory.Conversation };
                var history = confirmed ? new[] { old, prompt } : new[] { old };
                FormTestDriver.Invoke(form, "ApplySessionHistoryLoadResult", new SessionHistoryLoadResult(
                    SessionHistoryLoadResultKind.LoadedRemoteHistory, history, null, SessionHistoryLoadStatusPriority.None));
                Assert.That(items, Is.EqualTo(new[] { old, notice, prompt }));
                Assert.That(display.BuildRemoteHeader(session).Last().AfterUsers, Is.EqualTo(1));
            }
        }

        [Test]
        public void FilePreviewIsReplacedByTheConfirmedMessageAfterPlanModeChanges()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "plan-file");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                var items = FormTestDriver.Field<List<ChatHistoryItem>>(form, "_allChatHistoryItems");
                var sender = FormTestDriver.InvokeStatic<string>(typeof(ChatHistoryItemFactory), "GetUserSenderText");
                FormTestDriver.Invoke(form, "SetSessionPlanMode", session, true, true);
                var enabled = items.Last();
                FormTestDriver.Invoke(form, "AddSendTargetHistoryItem", session, sender, "read [file]");
                var inputs = new[] { new AppServerUserInputItem { Type = "text", Text = "read " },
                    new AppServerUserInputItem { Type = "text", Text = @"C:\docs\example.txt" } };
                FormTestDriver.InvokeStatic<object>(typeof(SessionHistoryOptimisticMerge), "RememberSentText", items.Last(), inputs);
                var display = FormTestDriver.Field<SessionHistoryDisplayBuilder>(form, "_sessionHistoryDisplayBuilder");
                var details = new AppServerThreadDetails();
                details.Messages.Add(new AppServerThreadMessage { Sender = "User", Content = "read " + System.Environment.NewLine + inputs[1].Text });
                var history = FormTestDriver.Invoke<ChatHistoryItem[]>(display, "BuildHistoryChatItems", details);
                var result = new SessionHistoryLoadResult(SessionHistoryLoadResultKind.LoadedRemoteHistory,
                    history, null, SessionHistoryLoadStatusPriority.None);
                FormTestDriver.Invoke(form, "ApplySessionHistoryLoadResult", result);
                Assert.That(items, Is.EqualTo(new[] { enabled, history.Single() }));
            }
        }

        [Test]
        public void WorkspaceReturnRestoresUnboundInputBeforeConsideringAnImportedSession()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "import");
                var existing = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                FormTestDriver.SetField(form, "_currentSession", null);
                input.Text = "还没写完";
                FormTestDriver.Invoke(form, "SaveCurrentComposeState");
                var other = new WorkspaceInfo { Id = "other", RootPath = System.IO.Path.Combine(fixture.Root, "other") };
                FormTestDriver.SetField(form, "_currentWorkspace", other);
                FormTestDriver.SetField(form, "_currentSession", new ChatSession { Id = "other-session", WorkspaceId = other.Id });
                input.Text = "另一个草稿";
                var loading = (Task)FormTestDriver.Invoke(form, "LoadWorkspaceAsync", fixture.Root, false, true, true, false, false);
                PumpUntil(() => loading.IsCompleted);
                loading.GetAwaiter().GetResult();
                Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession"), Is.Null);
                Assert.That(input.Text, Is.EqualTo("还没写完"));
                Assert.That(FormTestDriver.Field<List<ChatSession>>(form, "_sessions"), Is.EquivalentTo(new[] { existing }));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UnconfirmedSendRestoresTheOriginalSessionOnly(bool background)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "original");
                var session = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "发给原会话";
                FormTestDriver.Invoke(form, "SaveCurrentComposeState");
                if (background)
                {
                    FormTestDriver.SetField(form, "_currentSession", null);
                    input.Text = "办公草稿";
                }
                var items = Array.Empty<PendingAttachmentItem>();
                FormTestDriver.Invoke(form, "ClearSendTargetInputBeforeDispatch", session, "发给原会话", items);
                FormTestDriver.Invoke(form, "RecoverUnconfirmedInput", session, "发给原会话", items);
                if (background)
                {
                    Assert.That(input.Text, Is.EqualTo("办公草稿"));
                    FormTestDriver.SetField(form, "_currentSession", session);
                    FormTestDriver.Invoke(form, "ApplyComposeState", session);
                }
                Assert.That(input.Text, Is.EqualTo("发给原会话"));
                input.Text = "新的输入";
                FormTestDriver.Invoke(form, "RecoverUnconfirmedInput", session, "发给原会话", items);
                Assert.That(input.Text, Is.EqualTo("新的输入"));
            }
        }

        [Test]
        public void AuthenticationTransitionRejectsSendBeforeTouchingTheDraft()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "original");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "保留这条消息";
                var pending = FormTestDriver.Field<List<PendingAttachmentItem>>(form, "_pendingAttachments");
                pending.Add(new PendingAttachmentItem("notes.txt", "notes.txt", false, AttachmentKind.File, "[File: notes.txt]", null, null));
                input.InsertAttachments(pending);
                var original = input.ComposeText;
                using ((IDisposable)FormTestDriver.Invoke(form, "AcquireAuthenticationTransition"))
                {
                    Assert.That(FormTestDriver.Field<System.Windows.Forms.Button>(form, "_sendButton").Enabled, Is.False);
                    FormTestDriver.Invoke(form, "OnSendButtonClick", null, EventArgs.Empty);
                    Assert.That(input.ComposeText, Is.EqualTo(original));
                    Assert.That(pending, Has.Count.EqualTo(1));
                    Assert.That(fixture.Client.ConnectCalls, Is.Zero);
                }
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void BackgroundImportKeepsTheLiveDraftAndSelection(bool savedEarlier, bool unbound)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "active");
                if (unbound) FormTestDriver.SetField(form, "_currentSession", null);
                var session = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "旧内容";
                if (savedEarlier) FormTestDriver.Invoke(form, "SaveCurrentComposeState");

                var pending = new TaskCompletionSource<List<AppServerThreadSummary>>();
                FormTestDriver.SetField(form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                FormTestDriver.SetField(form, "_automaticThreadSyncWorkflow", new AutomaticThreadSyncWorkflow(
                    () => Task.FromResult(new List<string>()), () => pending.Task));
                var sync = FormTestDriver.Invoke<Task>(form, "RunAutomaticThreadSyncAsync", false, true);
                Assert.That(sync.IsCompleted, Is.False);
                input.Text = "新内容，还没发";
                input.Select(1, 2);
                SendMessage(input.Handle, 0x0008, IntPtr.Zero, IntPtr.Zero); // WM_KILLFOCUS
                Assert.That(input.Text, Is.EqualTo("新内容，还没发"));
                pending.SetResult(new List<AppServerThreadSummary>
                {
                    new AppServerThreadSummary { ThreadId = "background", WorkingDirectory = fixture.Root }
                });
                PumpUntil(() => sync.IsCompleted);
                sync.GetAwaiter().GetResult();

                Assert.That(FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Any(s => s.ThreadId == "background"), Is.True);
                Assert.That(input.Text, Is.EqualTo("新内容，还没发"));
                Assert.That(input.SelectedText, Is.EqualTo("内容"));
                Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession"), Is.EqualTo(session));
            }
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void SameTitleImportOnlyReusesAnEmptyLocalSession(bool switchAway, bool hasDraft)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "active");
                var draft = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                draft.ThreadId = null;
                draft.Title = "同名会话";
                draft.IsImported = false;
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                if (hasDraft) input.Text = "只发给原会话";
                var workspace = FormTestDriver.Field<WorkspaceInfo>(form, "_currentWorkspace");
                if (switchAway) FormTestDriver.Invoke(form, "SelectImportedSession", workspace, null);
                FormTestDriver.Invoke(form, "ImportThreads", new List<AppServerThreadSummary>
                {
                    new AppServerThreadSummary { ThreadId = "different", Title = draft.Title, WorkingDirectory = fixture.Root }
                }, true, true);

                Assert.That(draft.ThreadId, Is.EqualTo(hasDraft ? null : "different"));
                Assert.That(FormTestDriver.Field<List<ChatSession>>(form, "_sessions"), Has.Count.EqualTo(hasDraft ? 2 : 1));
                if (switchAway) FormTestDriver.Invoke(form, "SelectImportedSession", workspace, draft);
                Assert.That(input.Text, Is.EqualTo(hasDraft ? "只发给原会话" : string.Empty));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RemovingAnotherSessionLeavesTheActiveDraftAlone(bool unbound)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "active");
                ImportDraftTestThread(fixture, "other");
                if (unbound) FormTestDriver.SetField(form, "_currentSession", null);
                var other = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single(s => s.ThreadId == "other");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "保留草稿";
                FormTestDriver.Invoke(form, "RemoveSessionLocally", other);
                FormTestDriver.Invoke(form, "FinalizeDeletionUiState");
                Assert.That(input.Text, Is.EqualTo("保留草稿"));
                Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession")?.ThreadId, Is.EqualTo(unbound ? null : "active"));
            }
        }

        [Test]
        public void ExplicitDraftSwitchKeepsAttachmentsSeparateWhileImportingAnotherThread()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "original");
                var original = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                var pending = FormTestDriver.Field<List<PendingAttachmentItem>>(form, "_pendingAttachments");
                var file = new PendingAttachmentItem("notes.txt", "notes.txt", false, AttachmentKind.File, "[File: notes.txt]", null, null);
                input.Text = "看这个，";
                input.Select(input.TextLength, 0);
                pending.Add(file);
                input.InsertAttachments(pending);
                var text = input.ComposeText;
                ImportDraftTestThread(fixture, "other");
                Assert.That(input.ComposeText, Is.EqualTo(text));
                Assert.That(pending.Single(), Is.SameAs(file));

                var workspace = FormTestDriver.Field<WorkspaceInfo>(form, "_currentWorkspace");
                var other = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single(s => s.ThreadId == "other");
                FormTestDriver.Invoke(form, "SelectImportedSession", workspace, other);
                Assert.That(input.Text, Is.Empty);
                Assert.That(pending, Is.Empty);
                input.Text = "独立草稿";
                FormTestDriver.Invoke(form, "SelectImportedSession", workspace, original);
                Assert.That(input.ComposeText, Is.EqualTo(text));
                Assert.That(pending.Single().MarkerText, Is.EqualTo(file.MarkerText));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FirstPlanCommandConsumesOnlyTheSubmittedDraft(bool editWhileConnecting)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "previous");
                FormTestDriver.SetField(form, "_currentSession", null);
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "/plan";
                FormTestDriver.Invoke(form, "SaveCurrentComposeState");
                var connected = new TaskCompletionSource<bool>();
                fixture.Client.Connect = () => connected.Task;
                FormTestDriver.SetField(form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                FormTestDriver.Invoke(form, "OnSendButtonClick", null, EventArgs.Empty);
                Assert.That(fixture.Client.ConnectCalls, Is.EqualTo(1));
                if (editWhileConnecting) input.Text = "下一条消息";
                connected.SetResult(true);
                PumpUntil(() => FormTestDriver.Field<ChatSession>(form, "_currentSession")?.IsPlanModeEnabled == true);
                Assert.That(input.Text, Is.EqualTo(editWhileConnecting ? "下一条消息" : string.Empty));
                Assert.That(FormTestDriver.Invoke(form, "GetCurrentModeUnboundComposeState"), Is.Null);
            }
        }

        [Test]
        public void RemovingCurrentSessionRestoresChangesMadeWhileTheNewSessionWasConnecting()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "original");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                input.Text = "之前的字";
                var connected = new TaskCompletionSource<bool>();
                fixture.Client.Connect = () => connected.Task;
                FormTestDriver.SetField(form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                var create = FormTestDriver.Invoke<Task<bool>>(form, "CreateNewSessionAsync", "新会话", null, false);
                Assert.That(create.IsCompleted, Is.False);
                input.Text = "之后补上的字";
                connected.SetResult(true);
                PumpUntil(() => create.IsCompleted);
                Assert.That(create.GetAwaiter().GetResult(), Is.True);

                var created = FormTestDriver.Field<ChatSession>(form, "_currentSession");
                Assert.That(created.Title, Is.EqualTo("新会话"));
                Assert.That(input.Text, Is.Empty);
                input.Text = "即将删除的会话";
                FormTestDriver.Invoke(form, "RemoveSessionLocally", created);
                FormTestDriver.Invoke(form, "FinalizeDeletionUiState");
                Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession").ThreadId, Is.EqualTo("original"));
                Assert.That(input.Text, Is.EqualTo("之后补上的字"));
            }
        }

        private static void ImportDraftTestThread(TargetFormFixture fixture, string threadId)
        {
            FormTestDriver.Invoke(fixture.Form, "ImportThreads", new List<AppServerThreadSummary>
            {
                new AppServerThreadSummary { ThreadId = threadId, WorkingDirectory = fixture.Root }
            }, true, false);
        }
    }
}
