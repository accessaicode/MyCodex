using System;
using System.Collections.Generic;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed class RemoteSessionInsightsTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public async Task SetCreatesSelectedThreadPersistsGoalThenStartsOnce(bool office)
        {
            var test = new Harness(office);
            var result = await test.Service.ExecuteAsync(test.Request("set"), CancellationToken.None);
            Assert.That(result["goalSaved"], Is.True);
            Assert.That(result["started"], Is.True);
            Assert.That(test.Session.ThreadGoalObjective, Is.EqualTo("完成所选会话的目标"));
            Assert.That(test.Client.SetCount, Is.EqualTo(1));
            Assert.That(test.Sends, Is.EqualTo(1));
            Assert.That(test.SentSession, Is.EqualTo("chosen"));
            Assert.That(test.SentOffice, Is.EqualTo(office));
            Assert.That(test.Client.Budget, Is.EqualTo(5000));
        }

        [Test]
        public async Task StatisticsDoNotCreateThreadOrRunWorkAndKeepMissingDistinctFromZero()
        {
            var test = new Harness(false);
            test.Session.ThreadTokenUsageTotalTokens = 9007199254740993L;
            test.Session.ThreadTokenUsageCachedInputTokens = 0;
            var result = await test.Service.ExecuteAsync(test.Request("statistics"), CancellationToken.None);
            Assert.That(result["totalTokens"], Is.EqualTo(9007199254740993L));
            Assert.That(result["cachedInputTokens"], Is.EqualTo(0));
            Assert.That(result["contextWindow"], Is.Null);
            Assert.That(test.Session.ThreadId, Is.Null);
            Assert.That(test.Client.ReadCount + test.Client.SetCount + test.Sends, Is.Zero);
        }

        [TestCase("thread", "stale", 5000)]
        [TestCase("other", "完成所选会话的目标", 5000)]
        [TestCase("thread", "完成所选会话的目标", 8000)]
        public void UnexpectedGoalCannotStart(string thread, string objective, long budget)
        {
            var test = new Harness(false);
            test.Client.Goal = new AppServerThreadGoal { ThreadId = thread, Objective = objective, TokenBudget = budget };
            test.Client.NoSetReply = true;
            var error = Assert.ThrowsAsync<CodingRemoteOperationException>(() => test.Service.ExecuteAsync(test.Request("set"), CancellationToken.None));
            Assert.That(error.ErrorCode, Is.EqualTo("goal_not_confirmed"));
            Assert.That(test.Sends, Is.Zero);
        }

        [Test]
        public async Task FailedStartReportsSavedGoalWithoutClaimingExecution()
        {
            var test = new Harness(false) { FailSend = true };
            var result = await test.Service.ExecuteAsync(test.Request("set"), CancellationToken.None);
            Assert.That(result["goalSaved"], Is.True);
            Assert.That(result["started"], Is.False);
            Assert.That(result["startError"], Is.EqualTo("goal_start_failed"));
            Assert.That(test.Session.ThreadGoalObjective, Is.Not.Empty);
        }

        [Test]
        public void BusyWrongModeAndInvalidGoalCannotStart()
        {
            var test = new Harness(false) { Busy = true };
            Assert.That(Assert.ThrowsAsync<CodingRemoteOperationException>(() => test.Service.ExecuteAsync(test.Request("set"), CancellationToken.None)).ErrorCode, Is.EqualTo("session_busy"));
            test.Busy = false;
            var wrongMode = test.Request("set"); wrongMode.Office = true;
            Assert.That(Assert.ThrowsAsync<CodingRemoteOperationException>(() => test.Service.ExecuteAsync(wrongMode, CancellationToken.None)).ErrorCode, Is.EqualTo("session_not_found"));
            var invalid = test.Request("set"); invalid.TokenBudget = -1;
            Assert.That(Assert.ThrowsAsync<CodingRemoteOperationException>(() => test.Service.ExecuteAsync(invalid, CancellationToken.None)).ErrorCode, Is.EqualTo("invalid_goal"));
            Assert.That(test.Sends + test.Client.SetCount, Is.Zero);
        }

        [Test]
        public async Task ConcurrentReplacementIsDetectedAndClearDoesNotStart()
        {
            var test = new Harness(false);
            await test.Service.ExecuteAsync(test.Request("set"), CancellationToken.None);
            var clear = test.Request("clear");
            clear.ExpectedGoalVersion = RemoteSessionInsights.GoalVersion(test.Session);
            test.Client.Goal.Objective = "电脑端刚刚修改了这个目标";
            Assert.That(Assert.ThrowsAsync<CodingRemoteOperationException>(() => test.Service.ExecuteAsync(clear, CancellationToken.None)).ErrorCode, Is.EqualTo("goal_changed"));
            clear.ExpectedGoalVersion = RemoteSessionInsights.GoalVersion(test.Session);
            var result = await test.Service.ExecuteAsync(clear, CancellationToken.None);
            Assert.That(result["cleared"], Is.True);
            Assert.That(result["goal"], Is.Null);
            Assert.That(test.Sends, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RemoteActivityListAndDetailStayInTheirSession(bool office)
        {
            var h = new Harness(office);
            h.Session.ThreadId = "thread";
            var request = h.Request("activities");
            var history = h.Client.History = new AppServerThreadDetails { ThreadId = "thread" };
            history.ActivityEvents.Add(new AppServerEventArgs("command_completed", "", "thread", "a", "old",
                commandText: "build", itemStatus: "failed", commandExitCode: 1, commandDurationMs: 41));
            history.ActivityEvents.Add(new AppServerEventArgs("reasoning_completed", "private", "thread", "a", "r"));
            history.ActivityEvents.Add(new AppServerEventArgs("command_completed", "", "another", "a", "other", commandText: "foreign"));
            h.Feed.Observe(new AppServerEventArgs("command_started", "", "thread", "b", "cmd",
                commandText: "curl -H 'Authorization: Bearer hidden'", workingDirectory: "/tmp"), h.Session);
            var list = await h.Service.ExecuteAsync(request, CancellationToken.None);
            var rows = (Dictionary<string, object>[])list["activities"];
            Assert.That(rows.Length, Is.EqualTo(2));
            Assert.That(rows[0]["status"], Is.EqualTo("running"));
            Assert.That(rows[0]["label"], Is.EqualTo("[REDACTED]"));
            Assert.That(rows[0].ContainsKey("output"), Is.False);
            Assert.That(rows[1]["exitCode"], Is.EqualTo(1));
            Assert.That(rows[1]["elapsedMs"], Is.EqualTo(41));
            request.ActivityId = (string)rows[1]["id"];
            async Task<Dictionary<string, object>> Detail() =>
                (Dictionary<string, object>)(await h.Service.ExecuteAsync(request, CancellationToken.None))["activity"];
            Assert.That((await Detail())["outputAvailable"], Is.False);
            request.ActivityId = (string)rows[0]["id"];
            h.Feed.Observe(new AppServerEventArgs("command_output", "stdout\nAPI_KE", "thread", "b", "cmd"), h.Session);
            var first = await Detail();
            Assert.That(first["output"], Is.EqualTo("stdout\n"));
            request.Cursor = (string)first["cursor"];
            h.Feed.Observe(new AppServerEventArgs("command_output", "Y=hidden\n", "thread", "b", "cmd"), h.Session);
            h.Feed.Observe(new AppServerEventArgs("command_completed", "", "thread", "b", "cmd",
                commandOutput: "stdout\nAPI_KEY=hidden\n", commandExitCode: 0, commandDurationMs: 1200), h.Session);
            var last = await Detail();
            Assert.That(last["status"], Is.EqualTo("completed"));
            Assert.That(last["directory"], Is.EqualTo("/tmp"));
            Assert.That(last["output"], Is.EqualTo("[REDACTED]\n"));
            request.Office = !office;
            Assert.ThrowsAsync<CodingRemoteOperationException>(async () => await Detail());
            request.Office = office;
            h.Session.ThreadId = "other";
            Assert.ThrowsAsync<CodingRemoteOperationException>(async () => await Detail());
        }

        [Test]
        public async Task RemoteActivityChunksRespectUnicodeAndInterrupts()
        {
            var h = new Harness(false);
            h.Session.ThreadId = "thread";
            var request = h.Request("activities");
            var content = new string('A', 4095) + "🥇\n" + new string('B', 6000) + "\n";
            h.Feed.Observe(new AppServerEventArgs("command_output", content, "thread", "turn", "item"), h.Session);
            h.Feed.Observe(new AppServerEventArgs("turn_interrupted", "", "thread", "turn"), h.Session);
            var list = await h.Service.ExecuteAsync(request, CancellationToken.None);
            var row = ((Dictionary<string, object>[])list["activities"])[0];
            Assert.That(row["status"], Is.EqualTo("stopped"));
            request.ActivityId = (string)row["id"];
            var actual = "";
            for (var i = 0; i < 5; i++)
            {
                var data = (Dictionary<string, object>)(await h.Service.ExecuteAsync(request, CancellationToken.None))["activity"];
                var chunk = (string)data["output"];
                Assert.That(char.IsSurrogate(chunk[chunk.Length - 1]) && char.IsHighSurrogate(chunk[chunk.Length - 1]), Is.False);
                actual += chunk;
                request.Cursor = (string)data["cursor"];
                if (i == 0)
                {
                    request.StatusOnly = true;
                    var status = (Dictionary<string, object>)(await h.Service.ExecuteAsync(request, CancellationToken.None))["activity"];
                    Assert.That(status["output"], Is.Empty);
                    Assert.That(status["more"], Is.True);
                    Assert.That(status["cursor"], Is.EqualTo(request.Cursor));
                    request.StatusOnly = false;
                }
                if (!(bool)data["more"]) break;
            }
            Assert.That(actual, Is.EqualTo(content));
        }

        [Test]
        public async Task RemoteActivityRestoresCompletionAcrossDisconnectWithoutDuplicatingOutput()
        {
            var h = new Harness(false);
            h.Session.ThreadId = "thread";
            var history = h.Client.History = new AppServerThreadDetails { ThreadId = "thread" };
            var request = h.Request("activities");
            h.Feed.Observe(new AppServerEventArgs("command_started", "", "thread", "turn", "item",
                commandText: "curl --user=alice:demo-value example.invalid"), h.Session);
            h.Feed.Observe(new AppServerEventArgs("command_output", "before\n", "thread", "turn", "item"), h.Session);
            var list = await h.Service.ExecuteAsync(request, CancellationToken.None);
            var row = ((Dictionary<string, object>[])list["activities"])[0];
            Assert.That(row["label"], Is.EqualTo("[REDACTED]"));
            request.ActivityId = (string)row["id"];
            async Task<Dictionary<string, object>> Detail() =>
                (Dictionary<string, object>)(await h.Service.ExecuteAsync(request, CancellationToken.None))["activity"];
            request.Cursor = (string)(await Detail())["cursor"];
            h.Feed.Observe(new AppServerEventArgs("app_server_disconnected", ""), null);
            history.ActivityEvents.Add(new AppServerEventArgs("command_completed", "", "thread", "turn", "item",
                commandOutput: "before\ncurl -ualice:demo-value example.invalid\n", commandExitCode: 2, commandDurationMs: 800));
            var result = await Detail();
            Assert.That(result["status"], Is.EqualTo("failed"));
            Assert.That(result["exitCode"], Is.EqualTo(2));
            Assert.That(result["output"], Is.EqualTo("[REDACTED]\n"));
        }

        [Test]
        public async Task RemoteActivityOmitsPartialCredentialAtBothSizeLimits()
        {
            var h = new Harness(false);
            h.Session.ThreadId = "thread";
            var request = h.Request("activities");
            string Overflow(int n) => "safe\n" + new string('a', n - 29) + " https://alice:demo-value@example.invalid";
            h.Feed.Observe(new AppServerEventArgs("command_completed", "", "thread", "turn", "item",
                commandText: Overflow(8192), commandOutput: Overflow(65536)), h.Session);
            var list = await h.Service.ExecuteAsync(request, CancellationToken.None);
            request.ActivityId = (string)((Dictionary<string, object>[])list["activities"])[0]["id"];
            var result = (Dictionary<string, object>)(await h.Service.ExecuteAsync(request, CancellationToken.None))["activity"];
            Assert.That(result["truncated"], Is.True);
            Assert.That(result["command"], Is.EqualTo("safe\n…"));
            Assert.That(result["output"], Is.EqualTo("safe\n"));
        }

        [Test]
        public async Task RemoteActivityMatchesAgentLifecycleAndMissingTurnId()
        {
            var h = new Harness(false);
            h.Session.ThreadId = "thread";
            foreach (var n in new[] { 0, 1, 2, 1, 3 })
            {
                var kind = new[] { "started", "completed", "interacted", "completed" }[n];
                h.Feed.Observe(new AppServerEventArgs("subagent_activity", "", "thread", "turn", "a" + n, itemStatus: kind,
                    subAgentActivity: new AppServerSubAgentActivity { AgentThreadId = "same", AgentPath = "/root/sample", Kind = kind }), h.Session);
            }
            h.Feed.Observe(new AppServerEventArgs("command_started", "", "thread", "turn", "cmd"), h.Session);
            h.Feed.Observe(new AppServerEventArgs("turn_interrupted", "", "thread"), h.Session);
            var rows = (Dictionary<string, object>[])(await h.Service.ExecuteAsync(h.Request("activities"), CancellationToken.None))["activities"];
            Assert.That(rows.Length, Is.EqualTo(3));
            Assert.That(rows[0]["status"], Is.EqualTo("stopped"));
            Assert.That(rows[1]["status"], Is.EqualTo("completed"));
            Assert.That(rows[2]["status"], Is.EqualTo("completed"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RemoteActivityHistoryKeepsAgentEndIdentity(bool sawStart)
        {
            var h = new Harness(false);
            h.Session.ThreadId = "thread";
            var history = h.Client.History = new AppServerThreadDetails { ThreadId = "thread" };
            AppServerEventArgs Agent(string id, string kind) => new AppServerEventArgs("subagent_activity", "",
                "thread", "turn", id, itemStatus: kind, subAgentActivity: new AppServerSubAgentActivity
                { AgentThreadId = "agent", AgentPath = "/root/one", Kind = kind });
            var start = Agent("A", "started");
            var end = Agent("B", "completed");
            history.ActivityEvents.Add(start);
            history.ActivityEvents.Add(end);
            h.Feed.Observe(sawStart ? start : end, h.Session);
            var request = h.Request("activities");
            await h.Service.ExecuteAsync(request, CancellationToken.None);
            h.Feed.Observe(Agent("C", "interacted"), h.Session);
            h.Feed.Observe(end, h.Session);
            var rows = (Dictionary<string, object>[])(await h.Service.ExecuteAsync(request, CancellationToken.None))["activities"];
            Assert.That(rows.Length, Is.EqualTo(2));
            Assert.That(rows[0]["status"], Is.EqualTo("running"));
            Assert.That(rows[1]["status"], Is.EqualTo("completed"));
        }

        private sealed class Harness
        {
            internal readonly ChatSession Session;
            internal readonly RemoteActivityFeed Feed = new RemoteActivityFeed();
            internal readonly GoalClient Client = new GoalClient();
            internal readonly RemoteSessionInsights Service;
            internal bool Busy, FailSend, SentOffice;
            internal int Sends;
            internal string SentSession;
            internal Harness(bool office)
            {
                Session = new ChatSession { Id = "chosen", WorkspaceId = "workspace", Mode = office ? AppInteractionMode.Office : AppInteractionMode.Coding };
                Service = new RemoteSessionInsights((IAppServerThreadClient)Client.GetTransparentProxy(), id => id == Session.Id ? Session : null,
                    session => new WorkspaceInfo { Id = "workspace", RootPath = "D:\\work" }, session => !Busy,
                    session => { session.ThreadId = "thread"; return Task.CompletedTask; }, session => ApprovalMode.Auto,
                    session => "model", session => "high", (session, goal) =>
                    {
                        session.ThreadGoalObjective = goal?.Objective; session.ThreadGoalStatus = goal?.Status;
                        session.ThreadGoalTokenBudget = goal?.TokenBudget; session.ThreadGoalCreatedAt = goal?.CreatedAt;
                    }, (request, mode, token) =>
                    {
                        Sends++; SentSession = request.SessionId; SentOffice = mode;
                        Assert.That(request.RequiredThreadId, Is.EqualTo("thread"));
                        Assert.That(Session.ThreadGoalObjective, Is.Not.Null, "Goal must be applied before starting.");
                        if (FailSend) throw new InvalidOperationException("private provider details");
                        return Task.FromResult(new CodingRemoteMessageSendResult { Accepted = true });
                    }, activities: Feed);
            }
            internal RemoteSessionInsightsRequest Request(string action) => new RemoteSessionInsightsRequest
            {
                Action = action, SessionId = Session.Id, Office = Session.Mode == AppInteractionMode.Office,
                Objective = "完成所选会话的目标", TokenBudget = 5000, ExpectedGoalVersion = "none", OperationId = "operation", DeviceId = "phone"
            };
        }

        // Fail unexpected calls instead of implementing unrelated thread operations in this test double.
        private sealed class GoalClient : RealProxy
        {
            internal AppServerThreadDetails History;
            internal AppServerThreadGoal Goal;
            internal int ReadCount, SetCount;
            internal bool NoSetReply;
            internal long? Budget;
            internal GoalClient() : base(typeof(IAppServerThreadClient)) { }
            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                object result;
                switch (call.MethodName)
                {
                    case "ReadThreadAsync": return new ReturnMessage(Task.FromResult(History), null, 0, call.LogicalCallContext, call);
                    case "GetThreadGoalAsync": ReadCount++; result = Task.FromResult(Goal); break;
                    case "SetThreadGoalAsync":
                        if (NoSetReply) { result = Task.FromResult<AppServerThreadGoal>(null); break; }
                        SetCount++; Budget = (long?)call.Args[4];
                        Goal = new AppServerThreadGoal { Objective = (string)call.Args[3], TokenBudget = Budget, Status = "active", CreatedAt = SetCount };
                        result = Task.FromResult(Goal); break;
                    case "ClearThreadGoalAsync": Goal = null; result = Task.CompletedTask; break;
                    default: return new ReturnMessage(new NotSupportedException(call.MethodName), call);
                }
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }
    }
}
