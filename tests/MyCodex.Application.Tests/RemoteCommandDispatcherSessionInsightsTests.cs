using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class RemoteCommandDispatcherTests
    {
        [TestCase("coding")]
        [TestCase("office")]
        public async Task GoalMutationRetryExecutesOnceAndPreservesMode(string mode)
        {
            var insights = new RecordingInsights();
            var dispatcher = new RemoteCommandDispatcher(new FakeCodingRemoteService(), null, new RemoteWriteCoordinator(), null, null, sessionInsights: insights);
            var command = new RemoteRelayCommand { CommandType = mode + ".session.goal.set", DeviceId = "phone", OperationId = "goal-operation",
                Payload = new Dictionary<string, object> { { "sessionId", "selected" }, { "objective", "selected goal" }, { "tokenBudget", 5000 } } };
            var first = await dispatcher.DispatchAsync(command, CancellationToken.None);
            var retry = await dispatcher.DispatchAsync(command, CancellationToken.None);
            Assert.That(first.EventType, Is.EqualTo(mode + ".session.goal.set.result"));
            Assert.That(retry.Payload["started"], Is.True);
            Assert.That(insights.Calls, Is.EqualTo(1));
            Assert.That(insights.Request.Office, Is.EqualTo(mode == "office"));
            Assert.That(insights.Request.SessionId, Is.EqualTo("selected"));
        }

        [TestCase(-1)]
        [TestCase(10000001)]
        public async Task InvalidGoalBudgetDoesNotReachHostOperator(int budget)
        {
            var insights = new RecordingInsights();
            var dispatcher = new RemoteCommandDispatcher(new FakeCodingRemoteService(), null, new RemoteWriteCoordinator(), null, null, sessionInsights: insights);
            var result = await dispatcher.DispatchAsync(new RemoteRelayCommand { CommandType = "coding.session.goal.set", DeviceId = "phone", OperationId = "operation",
                Payload = new Dictionary<string, object> { { "sessionId", "s" }, { "tokenBudget", budget } } }, CancellationToken.None);
            Assert.That(result.Payload["code"], Is.EqualTo("invalid_goal"));
            Assert.That(insights.Calls, Is.Zero);
        }

        [TestCase("coding")]
        [TestCase("office")]
        public async Task RemoteActivityRequestsAreReadOnlyAndScoped(string mode)
        {
            var insights = new RecordingInsights();
            var dispatcher = new RemoteCommandDispatcher(new FakeCodingRemoteService(), null, new RemoteWriteCoordinator(), null, null, sessionInsights: insights);
            var command = new RemoteRelayCommand { CommandType = mode + ".session.activities.list",
                Payload = new Dictionary<string, object> { { "sessionId", "selected" } } };
            var list = await dispatcher.DispatchAsync(command, CancellationToken.None);
            Assert.That(list.EventType, Is.EqualTo(command.CommandType + ".result"));
            Assert.That(insights.Request.Action, Is.EqualTo("activities"));
            Assert.That(insights.Request.Office, Is.EqualTo(mode == "office"));
            command.CommandType = mode + ".session.activity.read";
            await dispatcher.DispatchAsync(command, CancellationToken.None);
            Assert.That(insights.Calls, Is.EqualTo(1));
            command.Payload["activityId"] = "012345678901234567890123456789ab";
            command.Payload["cursor"] = "cursor";
            command.Payload["statusOnly"] = true;
            var detail = await dispatcher.DispatchAsync(command, CancellationToken.None);
            Assert.That(detail.EventType, Is.EqualTo(command.CommandType + ".result"));
            Assert.That(insights.Request.Cursor, Is.EqualTo("cursor"));
            Assert.That(insights.Request.StatusOnly, Is.True);
        }

        private sealed class RecordingInsights : IRemoteSessionInsights
        {
            internal int Calls;
            internal RemoteSessionInsightsRequest Request;
            public Task<Dictionary<string, object>> ExecuteAsync(RemoteSessionInsightsRequest request, CancellationToken cancellationToken)
            {
                Calls++; Request = request;
                return Task.FromResult(new Dictionary<string, object> { { "started", true } });
            }
        }
    }
}
