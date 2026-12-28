using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed class RemoteGoalEventStateTests
    {
        [TestCase(AppInteractionMode.Coding)]
        [TestCase(AppInteractionMode.Office)]
        public async Task IntermediateTurnIsMarkedAndFinalGoalEventReplaysWithoutPrivateText(AppInteractionMode mode)
        {
            var state = new RemoteGoalEventState();
            var session = Session(mode);
            var sink = new Sink();
            var forwarder = new RemoteAppServerEventForwarder(id => session, sink, goalEvents: state);
            await forwarder.ForwardAsync(Event("turn_started"), CancellationToken.None);
            await forwarder.ForwardAsync(Event("turn_completed"), CancellationToken.None);
            Assert.That(sink.Events[1].Payload["goalManaged"], Is.True);
            Assert.That(sink.Events.Count, Is.EqualTo(2));
            var goal = new AppServerThreadGoal { Objective = session.ThreadGoalObjective, Status = "complete", CreatedAt = 1, UpdatedAt = 2 };
            await forwarder.ForwardAsync(new AppServerEventArgs("thread_goal_updated", "PRIVATE", threadId: "thread", threadGoal: goal), CancellationToken.None);
            var result = sink.Events[2];
            Assert.That(result.EventType, Is.EqualTo(mode == AppInteractionMode.Office ? "office.goal.updated" : "coding.goal.updated"));
            Assert.That(result.Payload["goalTerminal"], Is.True);
            Assert.That(result.Payload.ContainsKey("objective"), Is.False);
            Assert.That(state.Snapshot(session)["goalEventId"], Is.EqualTo(result.Payload["goalEventId"]));
            Assert.That(state.Observe(new AppServerEventArgs("thread_goal_updated", "PRIVATE", threadGoal: goal), session), Is.Null);
            session.ThreadGoalStatus = "complete";
            state.Observe(Event("turn_started"), session);
            Assert.That(state.IsManagedTurn(session), Is.False, "A later ordinary turn must keep its completion notification.");
        }

        [TestCase("budget_limited")]
        [TestCase("blocked")]
        [TestCase("completed")]
        public void NativeTerminalStateCanBeRecoveredAfterHostRestart(string status)
        {
            var session = Session(AppInteractionMode.Coding);
            session.ThreadGoalStatus = status;
            var snapshot = new RemoteGoalEventState().Snapshot(session);
            Assert.That(snapshot["goalTerminal"], Is.True);
        }

        [Test]
        public void RetryAndManualStopAreNotFailuresButFinalFailureIs()
        {
            var state = new RemoteGoalEventState();
            var session = Session(AppInteractionMode.Coding);
            state.Observe(Event("turn_started"), session);
            Assert.That(state.Observe(Event("turn_retrying"), session), Is.Null);
            Assert.That(state.Observe(Event("turn_interrupted"), session), Is.Null);
            var failure = state.Observe(Event("turn_failed"), session);
            Assert.That(failure.Payload["goalStatus"], Is.EqualTo("failed"));
            Assert.That(state.Snapshot(session)["goalEventId"], Is.EqualTo(failure.Payload["goalEventId"]));
        }

        private static ChatSession Session(AppInteractionMode mode) => new ChatSession
        { Id = "session", ThreadId = "thread", Mode = mode, ThreadGoalObjective = "PRIVATE objective", ThreadGoalStatus = "active", ThreadGoalCreatedAt = 1 };
        private static AppServerEventArgs Event(string type) => new AppServerEventArgs(type, "PRIVATE", threadId: "thread", turnId: "turn");
        private sealed class Sink : IRemoteRealtimeEventSink
        {
            internal readonly List<RemoteRelayEvent> Events = new List<RemoteRelayEvent>();
            public Task PublishAsync(RemoteRelayEvent value, CancellationToken token) { Events.Add(value); return Task.CompletedTask; }
        }
    }
}
