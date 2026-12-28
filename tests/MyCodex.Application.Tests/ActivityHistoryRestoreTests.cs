using System;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Shared.Localization;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ActivityHistoryRestoreTests
    {
        [Test]
        public void BuildThreadDetails_RebuildsActivityEventsInTurnAndItemOrder()
        {
            var details = AppServerThreadMapper.BuildThreadDetails(BuildThread(), path => path == "/mnt/e/demo" ? @"E:\demo" : path);

            Assert.That(details.ActivityEvents.Select(e => e.EventType), Is.EqualTo(new[]
            {
                "turn_started", "reasoning_completed", "command_completed", "file_change_completed", "mcp_tool_completed",
                "network_activity_completed", "context_compaction_completed", "subagent_activity", "turn_completed",
                "turn_started", "turn_interrupted",
                "turn_started", "turn_failed",
                "turn_started", "command_completed"
            }));
            var command = details.ActivityEvents[2];
            Assert.That(command.CommandText, Is.EqualTo("dotnet test"));
            Assert.That(command.WorkingDirectory, Is.EqualTo(@"E:\demo"));
            Assert.That(command.ItemId, Is.EqualTo("cmd-1"));
            Assert.That(details.ActivityEvents[1].Content, Does.Contain("Check the loader"));
            Assert.That(details.ActivityEvents[3].ChangedFiles, Is.EqualTo(new[] { "src/a.cs" }));
            Assert.That(details.ActivityEvents[4].Content, Is.EqualTo("tool exploded"));
            Assert.That(details.ActivityEvents[5].Details, Is.EqualTo("codex docs"));
            Assert.That(details.ActivityEvents[12].Content, Does.Contain("quota reached"));
            Assert.That(details.ActivityEvents.All(e => e.ThreadId == "thread-1"), Is.True);
            Assert.That(details.Messages.Select(m => m.Content), Is.EqualTo(new[] { "Run the tests", "Done" }),
                "Activity items never become chat messages.");
            Assert.That(details.Activities, Has.Count.EqualTo(1));
            Assert.That(details.Activities[0].IsHistorical, Is.True);
        }

        [Test]
        public void TryRestore_ReplaysHistoryOnceBehindANoticeWithFinalizedTurnSummaries()
        {
            var details = AppServerThreadMapper.BuildThreadDetails(BuildThread(), path => path);
            var timelines = new Dictionary<string, ActivityTimelineState>(StringComparer.OrdinalIgnoreCase);

            Assert.That(ActivityHistoryRestorer.TryRestore(timelines, details, null), Is.True);

            var timeline = timelines["THREAD-1"];
            var events = details.ActivityEvents;
            var items = timeline.BuildDisplayItems(string.Empty);
            Assert.That(items[0], Does.EndWith(UiLocalization.Text("MainForm.ActivityTimeline.RestoredFromHistory", "The activity below was restored from the conversation record")));
            Assert.That(items.Count(item => item.Contains("dotnet test")), Is.EqualTo(1));
            Assert.That(items.Count(item => item.Contains("codex docs")), Is.EqualTo(1));
            Assert.That(items, Has.Some.EndWith(UiLocalization.Text("MainForm.TurnSummary.Status.Completed", "Current turn completed")),
                "The finalized turn summary replaces the raw turn-end text, as on the live path.");
            Assert.That(items, Has.Some.EndWith(UiLocalization.Text("MainForm.TurnSummary.Status.Interrupted", "Turn interrupted")));
            Assert.That(items, Has.None.EndWith(SharedLocalization.Text("AppServerClient.Turn.Completed", "Current turn request completed.")));

            timeline.Clear();
            Assert.That(ActivityHistoryRestorer.TryRestore(timeline, events, null), Is.False, "A list the user cleared is not refilled.");
            Assert.That(timeline.HasItems, Is.False);
        }

        [Test]
        public void TryRestore_PutsHistoryBeforeNoticesThatArrivedWhileItWasRead()
        {
            var timeline = new ActivityTimelineState();
            timeline.ApplyEvent(new AppServerEventArgs("thread_status_changed", "Thread status updated: idle", "thread-1"));
            timeline.ApplyEvent(new AppServerEventArgs("protocol_warning", "Full-history hydration is deprecated", "thread-1"));

            Assert.That(ActivityHistoryRestorer.TryRestore(timeline,
                AppServerThreadMapper.BuildThreadDetails(BuildThread(), path => path).ActivityEvents, null), Is.True);

            var items = timeline.BuildDisplayItems(string.Empty);
            Assert.That(items[0], Does.EndWith(UiLocalization.Text("MainForm.ActivityTimeline.RestoredFromHistory", "The activity below was restored from the conversation record")));
            Assert.That(items.Count(item => item.Contains("dotnet test")), Is.EqualTo(1));
            Assert.That(items[items.Length - 2], Does.EndWith("Thread status updated: idle"));
            Assert.That(items[items.Length - 1], Does.EndWith("Full-history hydration is deprecated"));
            Assert.That(Array.FindIndex(items, item => item.Contains("dotnet test")), Is.LessThan(items.Length - 2));
        }

        [Test]
        public void TryRestore_KeepsLongHistoryAndLaterActivityWithoutDroppingAnyItem()
        {
            var commands = Enumerable.Range(0, 250)
                .Select(i => (object)Item("commandExecution", "cmd-" + i, ("command", "step " + i), ("status", "completed")))
                .ToArray();
            var thread = new Dictionary<string, object> { { "id", "thread-1" }, { "turns", new object[] { Turn("turn-1", "completed", null, commands) } } };
            var timeline = new ActivityTimelineState();

            Assert.That(ActivityHistoryRestorer.TryRestore(timeline,
                AppServerThreadMapper.BuildThreadDetails(thread, path => path).ActivityEvents, null), Is.True);
            var restoredCount = timeline.BuildDisplayItems(string.Empty).Length;
            Assert.That(timeline.BuildDisplayItems(string.Empty), Has.Some.Contains("step 0").And.Some.Contains("step 249"));

            for (var i = 0; i < 300; i++)
            {
                timeline.ApplyEvent(new AppServerEventArgs("command_completed", "live " + i, "thread-1", "turn-2", "live-" + i));
            }

            var items = timeline.BuildDisplayItems(string.Empty);
            Assert.That(items.Length, Is.EqualTo(restoredCount + 300), "Nothing is dropped, so a browsed position never shifts.");
            Assert.That(items[1], Does.Contain(UiLocalization.Text("MainForm.ActivityTimeline.NewTurn", "Starting a new conversation turn")));
            Assert.That(items[items.Length - 1], Does.Contain("live 299"));
        }

        [Test]
        public void TryRestore_FollowsClearOnNewTurnAndSkipsEmptyHistory()
        {
            var timeline = new ActivityTimelineState();
            var events = AppServerThreadMapper.BuildThreadDetails(BuildThread(), path => path).ActivityEvents;

            Assert.That(ActivityHistoryRestorer.TryRestore(timeline, events, new AppConfigSnapshot { ClearActivityOnNewTurn = true }), Is.True);
            var items = timeline.BuildDisplayItems(string.Empty);
            Assert.That(items.Count(item => item.Contains("dotnet test")), Is.Zero, "Only the last turn remains.");
            Assert.That(items.Count(item => item.Contains("dotnet build")), Is.EqualTo(1));

            Assert.That(ActivityHistoryRestorer.TryRestore(new ActivityTimelineState(), new List<AppServerEventArgs>(), null), Is.False);
        }

        private static Dictionary<string, object> BuildThread()
        {
            return new Dictionary<string, object>
            {
                { "id", "thread-1" },
                {
                    "turns", new object[]
                    {
                        Turn("turn-1", "completed", null,
                            Item("userMessage", "user-1", ("content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", "Run the tests" } } })),
                            Item("reasoning", "reason-1", ("summary", new object[] { "**Plan** Check the loader" }), ("content", new object[0])),
                            Item("commandExecution", "cmd-1", ("command", "dotnet test"), ("cwd", "/mnt/e/demo"), ("status", "completed"), ("exitCode", 0)),
                            Item("fileChange", "file-1", ("status", "completed"), ("changes", new object[]
                            {
                                new Dictionary<string, object> { { "path", "src/a.cs" }, { "kind", new Dictionary<string, object> { { "type", "update" } } } }
                            })),
                            Item("mcpToolCall", "mcp-1", ("server", "shell"), ("tool", "rg"), ("status", "failed"),
                                ("error", new Dictionary<string, object> { { "message", "tool exploded" } })),
                            Item("webSearch", "web-1", ("query", "codex docs")),
                            Item("contextCompaction", "compact-1"),
                            Item("subAgentActivity", "agent-1", ("agentThreadId", "thread-2"), ("agentPath", "worker"), ("kind", "spawned")),
                            Item("imageView", "image-1", ("path", "shot.png")),
                            Item("agentMessage", "agent-msg-1", ("text", "Done"))),
                        Turn("turn-2", "interrupted", null),
                        Turn("turn-3", "failed", new Dictionary<string, object> { { "message", "quota reached" } }),
                        Turn("turn-4", "inProgress", null,
                            Item("commandExecution", "cmd-2", ("command", "dotnet build"), ("status", "inProgress")))
                    }
                }
            };
        }

        private static Dictionary<string, object> Turn(string id, string status, Dictionary<string, object> error, params object[] items)
        {
            return new Dictionary<string, object> { { "id", id }, { "status", status }, { "error", error }, { "items", items } };
        }

        private static Dictionary<string, object> Item(string type, string id, params (string Key, object Value)[] fields)
        {
            var item = new Dictionary<string, object> { { "type", type }, { "id", id } };
            foreach (var field in fields) item[field.Key] = field.Value;
            return item;
        }
    }
}
