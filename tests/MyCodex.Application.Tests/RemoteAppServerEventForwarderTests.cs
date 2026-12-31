using System;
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
    [TestFixture]
    public sealed class RemoteAppServerEventForwarderTests
    {
        [Test]
        public async Task RecreatedForwarder_KeepsPendingInteractionUntilResolved()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession { Id = "session-a", ThreadId = "thread-a", Mode = AppInteractionMode.Coding };
            var pending = new RemotePendingInteractionState();
            var first = new RemoteAppServerEventForwarder(threadId => session, sink, pendingInteractions: pending);
            await first.ForwardAsync(new AppServerEventArgs("approval_requested", "existing question",
                threadId: "thread-a", turnId: "turn-a", requestId: "approval-a"), CancellationToken.None);

            var reconnected = new RemoteAppServerEventForwarder(threadId => session, sink, pendingInteractions: pending);
            Assert.That(pending.ListPending(), Has.Count.EqualTo(1));
            await reconnected.ForwardAsync(new AppServerEventArgs("approval_resolved", "done",
                threadId: "thread-a", turnId: "turn-a", requestId: "approval-a"), CancellationToken.None);
            Assert.That(pending.ListPending(), Is.Empty);
        }

        [Test]
        public async Task ForwardAsync_MapsCodingThreadEventAndPublishesRemoteEvent()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession
            {
                Id = "session-a",
                ThreadId = "thread-a",
                Mode = AppInteractionMode.Coding
            };
            var forwarder = new RemoteAppServerEventForwarder(threadId => session, sink);

            await forwarder.ForwardAsync(
                new AppServerEventArgs("turn_completed", "done", threadId: "thread-a", turnId: "turn-a"),
                CancellationToken.None);

            Assert.That(sink.Events, Has.Count.EqualTo(1));
            Assert.That(sink.Events[0].EventType, Is.EqualTo(RemoteEventTypes.CodingMessageCompleted));
            Assert.That(sink.Events[0].Payload["sessionId"], Is.EqualTo("session-a"));
        }

        [Test]
        public async Task ForwardAsync_IgnoresUnknownThread()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var forwarder = new RemoteAppServerEventForwarder(threadId => null, sink);

            await forwarder.ForwardAsync(
                new AppServerEventArgs("turn_completed", "done", threadId: "missing"),
                CancellationToken.None);

            Assert.That(sink.Events, Is.Empty);
        }

        [TestCase(AppInteractionMode.Coding, RemoteEventTypes.CodingMessageFailed, "coding")]
        [TestCase(AppInteractionMode.Office, RemoteEventTypes.OfficeMessageFailed, "office")]
        public async Task QueuedFailures_UseSafeReasonsAndDistinctStableIdentities(
            AppInteractionMode mode, string eventType, string expectedMode)
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession { Id = "session", ThreadId = "thread", Mode = mode };
            var forwarder = new RemoteAppServerEventForwarder(thread => session, sink);
            var failure = new InvalidOperationException("HTTP 429 https://private.example/key?token=secret");
            await forwarder.ForwardQueuedSendFailureAsync(session.Id, session.ThreadId, "sensitive-op-A", failure);
            await forwarder.ForwardQueuedSendFailureAsync(session.Id, session.ThreadId, "sensitive-op-A", failure);
            await forwarder.ForwardQueuedSendFailureAsync(session.Id, session.ThreadId, "sensitive-op-B", failure);

            Assert.That(sink.Events, Has.Count.EqualTo(3));
            var first = sink.Events[0];
            Assert.That(first.EventType, Is.EqualTo(eventType));
            Assert.That(first.Payload["mode"], Is.EqualTo(expectedMode));
            Assert.That(first.Payload["noticeKind"], Is.EqualTo("rate_limit"));
            Assert.That(first.Payload["noticeText"], Is.Not.Null.And.Not.Empty);
            Assert.That(first.Payload["turnId"], Is.EqualTo(first.OperationId));
            Assert.That(first.Payload["turnId"], Is.Not.EqualTo(sink.Events[2].Payload["turnId"]));
            Assert.That(first.Payload["noticeId"], Is.EqualTo(sink.Events[1].Payload["noticeId"]));
            Assert.That(first.Payload["noticeId"], Is.Not.EqualTo(sink.Events[2].Payload["noticeId"]));
            Assert.That(RemoteRelayPayloadJsonSerializer.SerializeEvent(first),
                Does.Not.Contain("secret").And.Not.Contain("private.example").And.Not.Contain("sensitive-op"));
        }

        [Test]
        public async Task QueuedFailure_DoesNotFailAnExistingGoalOrConsumeAnotherTurnsReply()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession { Id = "session", ThreadId = "thread", ThreadGoalObjective = "goal", ThreadGoalStatus = "active" };
            var forwarder = new RemoteAppServerEventForwarder(thread => session, sink);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_started", "", "thread", "real"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("assistant", "answer", "thread", "real"), CancellationToken.None);
            sink.Events.Clear();
            var failure = new InvalidOperationException("private");
            await forwarder.ForwardQueuedSendFailureAsync("another-session", "thread", "op", failure);
            await forwarder.ForwardQueuedSendFailureAsync("session", "another-thread", "op", failure);
            await forwarder.ForwardQueuedSendFailureAsync("session", "thread", "op", failure);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_completed", "", "thread", "real"), CancellationToken.None);

            Assert.That(sink.Events, Has.Count.EqualTo(2));
            Assert.That(sink.Events[0].Payload["noticeKind"], Is.EqualTo("failed"));
            Assert.That(sink.Events[0].Payload.ContainsKey("goalManaged"), Is.False);
            Assert.That(sink.Events[1].NoticeText, Is.EqualTo("answer"));
            Assert.That(sink.Events[1].Payload["goalManaged"], Is.True);
        }

        [Test]
        public async Task CompletedTurn_CarriesTitleAndFinalReplyForTheTaskReminder()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession { Id = "session-a", ThreadId = "thread-a", Title = "修复登录", Mode = AppInteractionMode.Coding };
            var forwarder = new RemoteAppServerEventForwarder(threadId => session, sink);

            await forwarder.ForwardAsync(new AppServerEventArgs("turn_started", "", threadId: "thread-a", turnId: "turn-a"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("assistant", "先看一下日志。", threadId: "thread-a", turnId: "turn-a", itemId: "m1"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("assistant", "已修复，登录恢复正常。", threadId: "thread-a", turnId: "turn-a", itemId: "m2"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_completed", "done", threadId: "thread-a", turnId: "turn-a"), CancellationToken.None);

            var completed = sink.Events.Find(e => e.EventType == RemoteEventTypes.CodingMessageCompleted);
            Assert.That(completed, Is.Not.Null);
            Assert.That(completed.NoticeTitle, Is.EqualTo("修复登录"));
            Assert.That(completed.NoticeText, Is.EqualTo("已修复，登录恢复正常。"), "The last finished reply of the turn");
            var sentToControllers = RemoteRelayPayloadJsonSerializer.SerializeEvent(completed);
            Assert.That(sentToControllers, Does.Not.Contain("修复登录").And.Not.Contain("登录恢复正常"),
                "Controllers do not receive the reminder title or text");
        }

        [Test]
        public async Task CompletedTurn_HasNoTextFromAnEarlierOrFailedTurn()
        {
            var sink = new RecordingRemoteRealtimeEventSink();
            var session = new ChatSession { Id = "session-a", ThreadId = "thread-a", Mode = AppInteractionMode.Coding };
            var forwarder = new RemoteAppServerEventForwarder(threadId => session, sink);

            await forwarder.ForwardAsync(new AppServerEventArgs("assistant", "old answer", threadId: "thread-a", turnId: "turn-a"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_completed", "done", threadId: "thread-a", turnId: "turn-b"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("assistant", "partial", threadId: "thread-a", turnId: "turn-c"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_failed", "failed", threadId: "thread-a", turnId: "turn-c"), CancellationToken.None);
            await forwarder.ForwardAsync(new AppServerEventArgs("turn_completed", "done", threadId: "thread-a", turnId: "turn-c"), CancellationToken.None);

            var completed = sink.Events.FindAll(e => e.EventType == RemoteEventTypes.CodingMessageCompleted);
            Assert.That(completed, Has.Count.EqualTo(2));
            Assert.That(completed[0].NoticeText, Is.Null, "A reply from another turn is not this turn's answer");
            Assert.That(completed[1].NoticeText, Is.Null, "A failed turn's partial reply is dropped");
        }

        internal sealed class RecordingRemoteRealtimeEventSink : IRemoteRealtimeEventSink
        {
            public RecordingRemoteRealtimeEventSink()
            {
                Events = new List<RemoteRelayEvent>();
            }

            public List<RemoteRelayEvent> Events { get; }

            public bool CancelFirst { get; set; }
            public bool Cancellable { get; private set; }

            public Task PublishAsync(RemoteRelayEvent remoteEvent, CancellationToken cancellationToken)
            {
                Cancellable = cancellationToken.CanBeCanceled;
                Events.Add(remoteEvent);
                if (CancelFirst && Events.Count == 1) throw new OperationCanceledException();
                return Task.CompletedTask;
            }
        }
    }
}
