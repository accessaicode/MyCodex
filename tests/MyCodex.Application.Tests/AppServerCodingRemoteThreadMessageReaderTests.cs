using System;
using System.Collections.Generic;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using System.IO;
using System.Linq;
using MyCodex.Infrastructure.AppServer;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class AppServerCodingRemoteThreadMessageReaderTests
    {
        [Test]
        public void LateHistoryReadCannotRestoreAnInvalidatedSnapshot()
        {
            var cache = new RemoteConversationSnapshotCache();
            var first = cache.BeginRead("Coding", "session");
            var latest = cache.BeginRead("Coding", "session");
            var details = new AppServerThreadDetails();
            cache.Put("Coding", "session", details, latest);
            cache.Put("Coding", "session", new AppServerThreadDetails(), first);
            Assert.That(cache.TryGet("Coding", "session", out var result), Is.True);
            Assert.That(result, Is.SameAs(details));
            cache.MarkTailChanged("Coding", "session");
            cache.Put("Coding", "session", details, latest);
            Assert.That(cache.TryGet("Coding", "session", out result), Is.False);
        }

        [TestCase(AppInteractionMode.Coding)]
        [TestCase(AppInteractionMode.Office)]
        [SetUICulture("zh-CN")]
        public async Task FailedTurnKeepsSafeReasonInEventAndHistory(AppInteractionMode mode)
        {
            var session = new ChatSession { Id = "s", Mode = mode, ThreadId = "t" };
            var store = new FakeAppStateStore { Snapshot = new AppStateSnapshot { Sessions = { session } } };
            var details = FormTestDriver.InvokeStatic<AppServerThreadDetails>(typeof(AppServerThreadMapper), "BuildThreadDetails", new Dictionary<string, object>
            {
                ["id"] = "t",
                ["turns"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["id"] = "turn-1", ["status"] = "failed",
                        ["items"] = new object[] { new Dictionary<string, object>
                        {
                            ["type"] = "userMessage", ["id"] = "u1",
                            ["content"] = new object[] { new Dictionary<string, object> { ["type"] = "text", ["text"] = "你好" } }
                        } },
                        ["error"] = new Dictionary<string, object>
                        {
                            ["codexErrorInfo"] = "usageLimitExceeded",
                            ["message"] = "limit at https://example.invalid?key=private"
                        }
                    },
                    new Dictionary<string, object> { ["id"] = "turn-2", ["status"] = "interrupted" }
                }
            }, (Func<string, string>)(path => path));
            var reader = new AppServerCodingRemoteThreadMessageReader(store, new FakeThreadClient { Details = details }, mode);
            var request = new CodingRemoteMessagesListRequest { SessionId = "s", PagingVersion = 1, Limit = 2 };
            var page = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(page.Messages.Select(m => m.Role), Is.EqualTo(new[] { "system", "system" }));
            var failed = page.Messages[0];
            Assert.That(failed.Text, Does.Contain("额度").And.Not.Contain("private"));
            Assert.That(page.Messages[1].Text, Does.Contain("中断"));
            Assert.That(failed.NoticeKind, Is.EqualTo("quota"));
            Assert.That(page.Messages[1].NoticeKind, Is.EqualTo("interrupted"));
            Assert.That(failed.Actions.ForkFromTurn, Is.False);
            Assert.That(page.LatestAssistantMessageId, Is.Null);
            var failure = details.ActivityEvents.Single(e => e.EventType == "turn_failed");
            Assert.That(CodingRemoteEventMapper.TryMap(failure, session, out var live), Is.True);
            Assert.That(live.Payload["noticeText"], Is.EqualTo(failed.Text));
            Assert.That(live.Payload["noticeId"], Is.EqualTo(failed.MessageId));
            request.BeforeCursor = page.OlderCursor;
            var older = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(older.Messages.Single().Text, Is.EqualTo("你好"));
            request.BeforeCursor = null;
            var again = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(again.HistoryRevision, Is.EqualTo(page.HistoryRevision));
            Assert.That(details.Messages.Count, Is.EqualTo(1));
        }

        [Test]
        [SetUICulture("zh-CN")]
        public async Task PhoneHeadersDoNotDependOnThreadAndKeepTheDraftTailAcrossFirstSend()
        {
            var session = new ChatSession { Id = "s", Title = "测试发送" };
            var store = new FakeAppStateStore { Snapshot = new AppStateSnapshot { Sessions = { session } } };
            var client = new FakeThreadClient();
            var builder = FormTestDriver.Create<SessionHistoryDisplayBuilder>("系统", "错误",
                (Func<ChatSession, string>)(_ => "model-a"),
                (Func<string, string, ChatHistoryCategory, ChatHistoryItem>)((_, _, _) => throw new Exception()),
                (Func<string, ChatHistoryCategory>)(_ => throw new Exception()));
            var reader = new AppServerCodingRemoteThreadMessageReader(store, client, AppInteractionMode.Coding, null,
                s => FormTestDriver.Invoke<IEnumerable<(string, string, int)>>(builder, "BuildRemoteHeader", s));
            var request = new CodingRemoteMessagesListRequest { SessionId = "s", PagingVersion = 1 };
            var draft = await reader.ListMessagesAsync(request, CancellationToken.None);

            Assert.That(draft.Messages[0].Text, Does.Contain("已创建新会话").And.Contain("测试发送"));
            Assert.That(draft.Messages[1].Text, Is.EqualTo("当前分支：主线"));
            Assert.That(draft.Messages.Last().Text, Does.Contain("model-a"));
            Assert.That(draft.Messages.All(m => m.Role == "system" && !m.Actions.ForkFromTurn), Is.True);
            Assert.That(client.LastThreadId, Is.Null);
            session.ThreadId = "thread-a";
            client.Details.Messages.Add(new AppServerThreadMessage { Sender = "User", Content = "hello", TurnId = "turn-1" });
            var page = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(page.Messages[0].Text, Is.EqualTo("已切换到会话：主线：测试发送"));
            Assert.That(page.Messages.Take(draft.Messages.Count).Select(m => m.MessageId), Is.EqualTo(draft.Messages.Select(m => m.MessageId)));
            Assert.That(page.Messages.Last().Text, Is.EqualTo("hello"));
            session.IsPlanModeEnabled = true;
            session.ThreadGoalObjective = "校对";
            session.IsFork = true;
            session.ForkSourceTitle = "原会话";
            var fork = await reader.ListMessagesAsync(request, CancellationToken.None);
            var text = string.Join("|", fork.Messages.Select(m => m.Text));
            Assert.That(text, Does.Contain("计划").And.Contain("校对").And.Contain("原会话").And.Not.Contain("thread-a"));
            Assert.That(fork.Messages.Select(m => m.MessageId), Is.Unique);

            var local = new List<ChatHistoryItem> { new ChatHistoryItem { Category = ChatHistoryCategory.Conversation, Sender = "User" } };
            foreach (var line in new[] { "已关闭计划模式", "已创建分支" })
            {
                var item = new ChatHistoryItem { Category = ChatHistoryCategory.System, MarkdownText = line };
                local.Add(item);
                FormTestDriver.Invoke(builder, "RememberNotice", session, local, item);
            }
            client.Details.Messages.Add(new AppServerThreadMessage { Sender = "User", Content = "phone", TurnId = "turn-2" });
            var next = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(next.Messages.Skip(fork.Messages.Count).Select(m => m.Text),
                Is.EqualTo(new[] { "已关闭计划模式", "已创建分支", "phone" }));
            Assert.That(next.Messages.Select(m => m.MessageId), Is.Unique);
            var again = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(again.HistoryRevision, Is.EqualTo(next.HistoryRevision));
            session.Id = request.SessionId = "other";
            var other = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(other.Messages.Select(m => m.Text), Does.Not.Contain("已创建分支"));
            var another = new ChatHistoryItem { Category = ChatHistoryCategory.System, MarkdownText = "另一个会话的提示" };
            FormTestDriver.Invoke(builder, "RememberNotice", session, new List<ChatHistoryItem> { another }, another);
            session.Id = request.SessionId = "s";
            var original = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(original.HistoryRevision, Is.EqualTo(next.HistoryRevision));
        }

        [Test]
        public async Task ListMessagesAsync_ReadsThreadMessagesForSessionThreadId()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            ThreadId = "thread-a",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient { HasInterruptibleTurnResult = true };
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-a",
                TurnId = "turn-1",
                TurnIndex = 0,
                Sender = "User",
                Content = "hello"
            });
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-a",
                TurnId = "turn-1",
                TurnIndex = 0,
                Sender = "Codex",
                Content = "done"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest
                {
                    SessionId = "session-a",
                    Limit = 50
                },
                CancellationToken.None);

            Assert.That(threadClient.LastThreadId, Is.EqualTo("thread-a"));
            Assert.That(page.SessionId, Is.EqualTo("session-a"));
            Assert.That(page.Messages, Has.Count.EqualTo(2));
            Assert.That(page.Messages[0].SessionId, Is.EqualTo("session-a"));
            Assert.That(page.Messages[0].Role, Is.EqualTo(CodingRemoteMessageRoles.User));
            Assert.That(page.Messages[0].Text, Is.EqualTo("hello"));
            Assert.That(page.Messages[1].Role, Is.EqualTo(CodingRemoteMessageRoles.Assistant));
            Assert.That(page.Messages[1].Text, Is.EqualTo("done"));
            Assert.That(page.IsGenerating, Is.True);
        }

        [Test]
        public async Task ListMessagesAsync_WithoutThreadId_ReturnsEmptyPageWithoutCallingAppServer()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(new CodingRemoteMessagesListRequest { SessionId = "session-a" }, CancellationToken.None);

            Assert.That(page.SessionId, Is.EqualTo("session-a"));
            Assert.That(page.Messages, Is.Empty);
            Assert.That(threadClient.LastThreadId, Is.Null);
        }

        [Test]
        public async Task ListMessagesAsync_WithZeroLimitReturnsAllMessages()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            ThreadId = "thread-a",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            for (var i = 0; i < 250; i++)
            {
                threadClient.Details.Messages.Add(new AppServerThreadMessage
                {
                    ThreadId = "thread-a",
                    TurnId = "turn-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    TurnIndex = i,
                    Sender = "Codex",
                    Content = "message-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                });
            }
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest
                {
                    SessionId = "session-a",
                    Limit = 0
                },
                CancellationToken.None);

            Assert.That(page.Messages, Has.Count.EqualTo(250));
            Assert.That(page.Messages[0].Text, Is.EqualTo("message-0"));
            Assert.That(page.Messages[249].Text, Is.EqualTo("message-249"));
        }

        [Test]
        public async Task ListMessagesAsync_ReturnsTurnMetadataAndActionsForAssistantMessage()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-1",
                            ThreadId = "thread-1",
                            WorkspaceId = "workspace-1",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            threadClient.Details.TurnCount = 3;
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-1",
                TurnId = "turn-2",
                TurnIndex = 2,
                Sender = "assistant",
                Content = "assistant reply"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest { SessionId = "session-1", Limit = 0 },
                CancellationToken.None);

            Assert.That(page.Messages, Has.Count.EqualTo(1));
            var message = page.Messages[0];
            Assert.That(message.ThreadId, Is.EqualTo("thread-1"));
            Assert.That(message.TurnId, Is.EqualTo("turn-2"));
            Assert.That(message.TurnIndex, Is.EqualTo(2));
            Assert.That(message.TurnCount, Is.EqualTo(3));
            Assert.That(message.Actions.Copy, Is.True);
            Assert.That(message.Actions.ForkFromTurn, Is.True);
            Assert.That(message.OperationPreview.TrimTurnsAfterTurn, Is.EqualTo(1));
        }

        [TestCase(false, "completed")]
        [TestCase(true, "inProgress")]
        [TestCase(true, null)]
        public async Task ListMessagesAsync_HidesForkFromTurnWhenRuntimeOrTurnCannotFork(bool supportsTurnBoundedFork, string turnStatus)
        {
            var store = CreateCodingSessionStore();
            var threadClient = new FakeThreadClient();
            threadClient.ProtocolCapabilities.SupportsThreadForkLastTurnId = supportsTurnBoundedFork;
            threadClient.Details.TurnCount = 3;
            threadClient.Details.TurnStatuses.Clear();
            if (turnStatus != null)
            {
                threadClient.Details.TurnStatuses["turn-2"] = turnStatus;
            }

            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-1",
                TurnId = "turn-2",
                TurnIndex = 2,
                Sender = "assistant",
                Content = "assistant reply"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest { SessionId = "session-1", Limit = 0 },
                CancellationToken.None);

            var message = page.Messages[0];
            Assert.That(message.Actions.Copy, Is.True);
            Assert.That(message.Actions.ForkFromTurn, Is.False);
            Assert.That(message.OperationPreview.TrimTurnsAfterTurn, Is.EqualTo(0));
        }

        [Test]
        public async Task ReopenedPhoneReadsDesktopUserMessageEvenIfTheEventWasMissed()
        {
            var client = new FakeThreadClient();
            var reader = new AppServerCodingRemoteThreadMessageReader(CreateCodingSessionStore(), client,
                AppInteractionMode.Coding, new RemoteConversationSnapshotCache());
            var request = new CodingRemoteMessagesListRequest { SessionId = "session-1", PagingVersion = 1 };
            await reader.ListMessagesAsync(request, CancellationToken.None);
            client.Details = new AppServerThreadDetails();
            client.Details.Messages.Add(new AppServerThreadMessage { ThreadId = "thread-1", SourceItemId = "user-1",
                TurnId = "turn-1", Sender = "User", Content = "written while phone was offline" });
            var current = await reader.ListMessagesAsync(request, CancellationToken.None);
            Assert.That(current.Messages.ConvertAll(m => m.Text), Does.Contain("written while phone was offline"));
        }

        private static FakeAppStateStore CreateCodingSessionStore()
        {
            return new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-1",
                            ThreadId = "thread-1",
                            WorkspaceId = "workspace-1",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
        }

        [Test]
        public async Task ListMessagesAsync_OfficeModeReadsOfficeSessionWithoutTurnOperations()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "office-session",
                            ThreadId = "thread-office",
                            WorkspaceId = "office:reports",
                            Mode = AppInteractionMode.Office
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            threadClient.Details.TurnCount = 3;
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-office",
                TurnId = "turn-2",
                TurnIndex = 2,
                Sender = "assistant",
                Content = "office reply"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient, AppInteractionMode.Office);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest { SessionId = "office-session", Limit = 0 },
                CancellationToken.None);

            Assert.That(threadClient.LastThreadId, Is.EqualTo("thread-office"));
            Assert.That(page.Messages, Has.Count.EqualTo(1));
            var message = page.Messages[0];
            Assert.That(message.Text, Is.EqualTo("office reply"));
            Assert.That(message.Actions.Copy, Is.True);
            Assert.That(message.Actions.ForkFromTurn, Is.False);
        }

        [Test]
        public async Task ListMessagesAsync_MessageWithoutValidTurnOnlyExposesCopy()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-1",
                            ThreadId = "thread-1",
                            WorkspaceId = "workspace-1",
                            Mode = AppInteractionMode.Coding
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            threadClient.Details.TurnCount = 3;
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-1",
                TurnId = "",
                TurnIndex = 0,
                Sender = "system",
                Content = "system note"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest { SessionId = "session-1", Limit = 0 },
                CancellationToken.None);

            var message = page.Messages[0];
            Assert.That(message.Actions.Copy, Is.True);
            Assert.That(message.Actions.ForkFromTurn, Is.False);
            Assert.That(message.OperationPreview.TrimTurnsAfterTurn, Is.EqualTo(0));
        }

        [Test]
        public async Task ListMessagesAsync_ImportedSessionWithExistingSessionFilePrefersAppServerWhenAvailable()
        {
            var sessionPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "remote-session-file-reader.jsonl");
            File.WriteAllLines(
                sessionPath,
                new[]
                {
                    "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"hello from file\"}]}}",
                    "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"done from file\"}]}}",
                    "{\"type\":\"response_item\",\"payload\":{\"type\":\"function_call\",\"name\":\"ignored\"}}"
                });
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            ThreadId = "thread-a",
                            Mode = AppInteractionMode.Coding,
                            IsImported = true,
                            SessionPath = sessionPath
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            threadClient.Details.TurnCount = 1;
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-a",
                TurnId = "turn-appserver-1",
                TurnIndex = 1,
                Sender = "Codex",
                Content = "from app server"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest
                {
                    SessionId = "session-a",
                    Limit = 50
                },
                CancellationToken.None);

            Assert.That(threadClient.LastThreadId, Is.EqualTo("thread-a"));
            Assert.That(page.Messages, Has.Count.EqualTo(1));
            Assert.That(page.Messages[0].Text, Is.EqualTo("from app server"));
            Assert.That(page.Messages[0].TurnId, Is.EqualTo("turn-appserver-1"));
        }

        [Test]
        public async Task ImportedSessionRetainsOnlyRecordedSystemMessagesEvenWithoutReplies()
        {
            var directory = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N")));
            var path = Path.Combine(directory.FullName, "remote-session-notices.jsonl");
            File.WriteAllLines(path, new[]
            {
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"first\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"error\",\"will_retry\":true,\"message\":\"retrying\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"context_compacted\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"removed\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"turn_aborted\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"thread_rolled_back\",\"num_turns\":1}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"second\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"error\",\"message\":\"quota exceeded https://example.invalid?token=private\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"turn_aborted\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\",\"turn_id\":\"third\"}}",
                "{\"type\":\"event_msg\",\"payload\":{\"type\":\"turn_aborted\"}}"
            });
            var session = new ChatSession { Id = "s", ThreadId = "thread", IsImported = true, SessionPath = path };
            var store = new FakeAppStateStore { Snapshot = new AppStateSnapshot { Sessions = { session } } };
            var client = new FakeThreadClient();
            var reader = new AppServerCodingRemoteThreadMessageReader(store, client);
            var page = await reader.ListMessagesAsync(new CodingRemoteMessagesListRequest { SessionId = "s" }, CancellationToken.None);
            Assert.That(page.Messages.Select(m => m.NoticeKind), Is.EqualTo(new[] { "compacted", "quota", "interrupted" }));
            Assert.That(page.Messages.Select(m => m.TurnIndex), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(page.Messages.All(m => m.Role == "system" && !m.Actions.ForkFromTurn), Is.True);
            var content = await reader.ReadMessageContentAsync(new CodingRemoteMessageContentRequest
            {
                SessionId = "s", MessageId = page.Messages[1].MessageId, ContentVersion = page.Messages[1].ContentVersion
            }, CancellationToken.None);
            Assert.That(content.Text, Is.EqualTo(page.Messages[1].Text).And.Not.Contain("private"));

            client.Details.ActivityEvents.Add(new AppServerEventArgs("turn_started", "", "thread", "live"));
            client.Details.ActivityEvents.Add(new AppServerEventArgs("turn_failed", "rate limit", "thread", "live"));
            var recent = await reader.ListMessagesAsync(new CodingRemoteMessagesListRequest { SessionId = "s" }, CancellationToken.None);
            Assert.That(recent.Messages.Single().NoticeKind, Is.EqualTo("rate_limit"));
        }

        [Test]
        public async Task ListMessagesAsync_ImportedSessionFileFallbackDoesNotExposeTurnOperations()
        {
            var sessionPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "remote-session-file-reader-fallback.jsonl");
            File.WriteAllLines(
                sessionPath,
                new[]
                {
                    "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"hello from file\"}]}}",
                    "{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"done from file\"}]}}"
                });
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            ThreadId = "thread-a",
                            Mode = AppInteractionMode.Coding,
                            IsImported = true,
                            SessionPath = sessionPath
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient { ThrowOnRead = true };
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest
                {
                    SessionId = "session-a",
                    Limit = 50
                },
                CancellationToken.None);

            Assert.That(threadClient.LastThreadId, Is.EqualTo("thread-a"));
            Assert.That(page.Messages, Has.Count.EqualTo(2));
            Assert.That(page.Messages[0].Text, Is.EqualTo("hello from file"));
            Assert.That(page.Messages.Select(item => item.MessageId), Is.Unique);
            var answer = page.Messages[1];
            var content = await reader.ReadMessageContentAsync(new CodingRemoteMessageContentRequest
            {
                SessionId = "session-a", MessageId = answer.MessageId, ContentVersion = answer.ContentVersion
            }, CancellationToken.None);
            Assert.That(content.Text, Is.EqualTo("done from file"));
            Assert.That(page.Messages[0].Actions.Copy, Is.True);
            Assert.That(page.Messages[0].Actions.ForkFromTurn, Is.False);
        }

        [Test]
        public async Task ListMessagesAsync_ImportedSessionWithMissingSessionFileFallsBackToAppServer()
        {
            var store = new FakeAppStateStore
            {
                Snapshot = new AppStateSnapshot
                {
                    Sessions =
                    {
                        new ChatSession
                        {
                            Id = "session-a",
                            ThreadId = "thread-a",
                            Mode = AppInteractionMode.Coding,
                            IsImported = true,
                            SessionPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "missing.jsonl")
                        }
                    }
                }
            };
            var threadClient = new FakeThreadClient();
            threadClient.Details.Messages.Add(new AppServerThreadMessage
            {
                ThreadId = "thread-a",
                TurnId = "turn-1",
                TurnIndex = 0,
                Sender = "Codex",
                Content = "from app server"
            });
            var reader = new AppServerCodingRemoteThreadMessageReader(store, threadClient);

            var page = await reader.ListMessagesAsync(
                new CodingRemoteMessagesListRequest
                {
                    SessionId = "session-a",
                    Limit = 50
                },
                CancellationToken.None);

            Assert.That(threadClient.LastThreadId, Is.EqualTo("thread-a"));
            Assert.That(page.Messages, Has.Count.EqualTo(1));
            Assert.That(page.Messages[0].Text, Is.EqualTo("from app server"));
        }

        private sealed class FakeAppStateStore : IAppStateStore
        {
            public AppStateSnapshot Snapshot { get; set; }

            public AppStateSnapshot Load()
            {
                return Snapshot ?? new AppStateSnapshot();
            }

            public void Save(AppStateSnapshot snapshot)
            {
                Snapshot = snapshot;
            }
        }

        private sealed class FakeThreadClient : IAppServerThreadClient, IAppServerInteractionClient, IAppServerConnectionClient
        {
            public FakeThreadClient()
            {
                Details = new AppServerThreadDetails
                {
                    ThreadId = "thread-a"
                };
                Details.TurnStatuses["turn-1"] = "completed";
                Details.TurnStatuses["turn-2"] = "completed";
                ProtocolCapabilities = new AppServerProtocolCapabilities { SupportsThreadForkLastTurnId = true };
            }

            public event System.EventHandler<AppServerEventArgs> EventReceived
            {
                add { }
                remove { }
            }

            public AppServerProtocolCapabilities ProtocolCapabilities { get; }

            public AppServerThreadDetails Details { get; set; }

            public bool ThrowOnRead { get; set; }

            public bool HasInterruptibleTurnResult { get; set; }

            public string LastThreadId { get; private set; }

            public Task<AppServerThreadDetails> ReadThreadAsync(string threadId)
            {
                LastThreadId = threadId;
                if (ThrowOnRead)
                {
                    throw new System.InvalidOperationException("App Server read failed.");
                }

                return Task.FromResult(Details);
            }

            public Task<AppServerThreadDetails> ReadThreadAsync(string threadId, CancellationToken cancellationToken)
            {
                LastThreadId = threadId;
                if (ThrowOnRead)
                {
                    throw new System.InvalidOperationException("App Server read failed.");
                }

                return Task.FromResult(Details);
            }

            public Task<string> CreateThreadAsync(string workspacePath, ApprovalMode? approvalMode, string modelId, string reasoningEffort, string[] additionalDirectories = null) { throw new System.NotSupportedException(); }
            public Task SendUserMessageAsync(string threadId, string workspacePath, IReadOnlyCollection<AppServerUserInputItem> inputItems, ApprovalMode? approvalMode, string modelId, string reasoningEffort, AppServerCollaborationMode collaborationMode = null, string[] additionalDirectories = null) { throw new System.NotSupportedException(); }
            public Task<List<AppServerThreadSummary>> ListThreadsAsync() { throw new System.NotSupportedException(); }
            public Task<List<AppServerThreadSummary>> ListThreadsAsync(CancellationToken cancellationToken) { throw new System.NotSupportedException(); }
            public Task<List<string>> ListLoadedThreadIdsAsync(int? limit = null) { throw new System.NotSupportedException(); }
            public Task<List<string>> ListLoadedThreadIdsAsync(int? limit, CancellationToken cancellationToken) { throw new System.NotSupportedException(); }
            public Task<List<AppServerThreadSummary>> ListArchivedThreadsAsync(string workspacePath) { throw new System.NotSupportedException(); }
            public Task<AppServerConversationSummary> GetConversationSummaryAsync(AppServerConversationSummaryRequest request, CancellationToken cancellationToken = default(CancellationToken)) { return Task.FromResult<AppServerConversationSummary>(null); }
            public Task ArchiveThreadAsync(string threadId) { throw new System.NotSupportedException(); }
            public Task UnarchiveThreadAsync(string threadId) { throw new System.NotSupportedException(); }
            public Task<AppServerThreadSummary> ForkThreadAsync(string threadId) { throw new System.NotSupportedException(); }

            public Task<AppServerThreadSummary> ForkThreadAsync(string threadId, string lastTurnId, string workspacePath, ApprovalMode? approvalMode, string modelId, string reasoningEffort, string[] additionalDirectories = null)
            {
                return ForkThreadAsync(threadId, lastTurnId);
            }

            public Task<AppServerThreadSummary> ForkThreadAsync(string threadId, string lastTurnId) { throw new System.NotSupportedException(); }
            public Task CompactThreadAsync(string threadId, string workspacePath, ApprovalMode? approvalMode) { throw new System.NotSupportedException(); }
            public Task<AppServerTurnSteerResult> TrySteerTurnAsync(string threadId, IReadOnlyCollection<AppServerUserInputItem> inputItems, string clientUserMessageId = null) { return Task.FromResult(AppServerTurnSteerResult.NotAttempted(null, "test-double")); }
            public Task<AppServerTurnSteerResult> TrySteerTurnAsync(string threadId, IReadOnlyCollection<AppServerUserInputItem> inputItems, string clientUserMessageId, string expectedTurnId) { return TrySteerTurnAsync(threadId, inputItems, clientUserMessageId); }
            public Task ApproveGuardianDeniedActionAsync(AppServerGuardianDeniedActionApprovalRequest request, CancellationToken cancellationToken = default(CancellationToken)) { return Task.CompletedTask; }
            public Task<AppServerReviewStartResult> StartReviewAsync(string threadId, string workspacePath, ApprovalMode? approvalMode, string modelId, AppServerReviewTarget target, bool runDetached, string reasoningEffort = null, string reviewModelId = null, string[] additionalDirectories = null) { throw new System.NotSupportedException(); }
            public Task DeleteThreadAsync(string threadId) { throw new System.NotSupportedException(); }
            public Task UnsubscribeThreadAsync(string threadId) { throw new System.NotSupportedException(); }
            public Task DeleteThreadFileAsync(string sessionPath) { throw new System.NotSupportedException(); }
            public Task SetThreadNameAsync(string threadId, string name) { throw new System.NotSupportedException(); }
            public Task<AppServerThreadGoal> SetThreadGoalAsync(string threadId, string workspacePath, ApprovalMode? approvalMode, string objective, long? tokenBudget = null) { throw new System.NotSupportedException(); }
            public Task<AppServerThreadGoal> GetThreadGoalAsync(string threadId, string workspacePath, ApprovalMode? approvalMode) { throw new System.NotSupportedException(); }
            public Task ClearThreadGoalAsync(string threadId, string workspacePath, ApprovalMode? approvalMode) { throw new System.NotSupportedException(); }
            public Task UpdateThreadGitMetadataAsync(string threadId, AppServerThreadGitInfoUpdate gitInfo) { throw new System.NotSupportedException(); }
            public bool HasInterruptibleTurn(string threadId) { return HasInterruptibleTurnResult; }
            public Task InterruptAsync(string threadId, string turnId = null) { throw new System.NotSupportedException(); }
            public Task ResolveApprovalRequestAsync(string requestId, AppServerApprovalDecision decision) { throw new System.NotSupportedException(); }
            public Task ResolveToolUserInputRequestAsync(string requestId, IDictionary<string, string[]> answers) { throw new System.NotSupportedException(); }
            public Task CancelToolUserInputRequestAsync(string requestId) { throw new System.NotSupportedException(); }
            public Task ConnectAsync() { throw new System.NotSupportedException(); }
            public Task RestartAsync() { throw new System.NotSupportedException(); }
        }
    }
}
