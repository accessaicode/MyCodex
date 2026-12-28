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

        private sealed class Harness
        {
            internal readonly ChatSession Session;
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
                    });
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
