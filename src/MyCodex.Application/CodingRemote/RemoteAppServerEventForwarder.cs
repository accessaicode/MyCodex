using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.CodingRemote
{
    public delegate bool TryMapRemoteAppServerEvent(
        AppServerEventArgs appEvent,
        ChatSession session,
        out RemoteRelayEvent remoteEvent);

    public sealed class RemoteAppServerEventForwarder
    {
        private readonly Func<string, ChatSession> _sessionResolver;
        private readonly IRemoteRealtimeEventSink _sink;
        private readonly TryMapRemoteAppServerEvent _mapper;
        private readonly IRemoteConversationSnapshotInvalidator _snapshotInvalidator;
        private readonly RemotePendingInteractionState _pendingInteractions;
        // The last finished reply of each thread's running turn (thread -> turn, text), for the
        // task reminder sent when the turn completes.
        private readonly ConcurrentDictionary<string, KeyValuePair<string, string>> _replies =
            new ConcurrentDictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);
        private readonly RemoteGoalEventState _goalEvents;
        private readonly RemoteActivityFeed _activities;

        public RemoteAppServerEventForwarder(
            Func<string, ChatSession> sessionResolver,
            IRemoteRealtimeEventSink sink,
            TryMapRemoteAppServerEvent mapper = null,
            IRemoteConversationSnapshotInvalidator snapshotInvalidator = null,
            RemotePendingInteractionState pendingInteractions = null,
            RemoteGoalEventState goalEvents = null, RemoteActivityFeed activities = null)
        {
            _sessionResolver = sessionResolver ?? throw new ArgumentNullException(nameof(sessionResolver));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _mapper = mapper ?? CodingRemoteEventMapper.TryMap;
            _snapshotInvalidator = snapshotInvalidator;
            _pendingInteractions = pendingInteractions;
            _goalEvents = goalEvents ?? new RemoteGoalEventState();
            _activities = activities;
        }

        public async Task ForwardAsync(AppServerEventArgs appEvent, CancellationToken cancellationToken)
        {
            if (appEvent == null || string.IsNullOrWhiteSpace(appEvent.ThreadId))
            {
                if (appEvent?.EventType == "app_server_disconnected") _activities?.Observe(appEvent, null);
                _pendingInteractions?.Observe(appEvent, null);
                return;
            }

            var session = _sessionResolver(appEvent.ThreadId);
            if (session != null)
            {
                _activities?.Observe(appEvent, session);
                TrackReply(appEvent);
            }
            var goalEvent = _goalEvents.Observe(appEvent, session);
            RemoteRelayEvent remoteEvent;
            if (!_mapper(appEvent, session, out remoteEvent))
            {
                _pendingInteractions?.Observe(appEvent, null);
                if (goalEvent != null) await _sink.PublishAsync(goalEvent, cancellationToken).ConfigureAwait(false);
                return;
            }
            AddSessionDetails(appEvent, session, remoteEvent);
            _pendingInteractions?.Observe(appEvent, remoteEvent);
            if (_goalEvents.IsManagedTurn(session)) remoteEvent.Payload["goalManaged"] = true;

            if (_snapshotInvalidator != null && session != null)
            {
                if (remoteEvent.EventType == RemoteEventTypes.CodingSessionHistoryChanged || remoteEvent.EventType == RemoteEventTypes.OfficeSessionHistoryChanged)
                {
                    _snapshotInvalidator.MarkHistoryRewritten(session.Mode.ToString(), session.Id);
                }
                else
                {
                    _snapshotInvalidator.MarkTailChanged(session.Mode.ToString(), session.Id);
                }
            }

            if (goalEvent != null) await _sink.PublishAsync(goalEvent, cancellationToken).ConfigureAwait(false);
            await _sink.PublishAsync(remoteEvent, cancellationToken).ConfigureAwait(false);
        }

        public async Task ForwardQueuedSendFailureAsync(string sessionId, string threadId, string operationId, Exception failure)
        {
            if (string.IsNullOrWhiteSpace(operationId) || string.IsNullOrWhiteSpace(threadId)) return;
            try
            {
                var session = _sessionResolver(threadId);
                if (session == null || !string.Equals(session.Id, sessionId, StringComparison.Ordinal)) return;

                // No server turn exists. Give this operation its own terminal identity without
                // advancing a goal, consuming a reply or resolving another turn's pending requests.
                var id = RemoteConversationStableIdentity.CreateNoticeId("queued", sessionId, operationId);
                var failed = new AppServerEventArgs("turn_failed", failure.Message, threadId, id,
                    reason: (failure as CodingRemoteOperationException)?.ErrorCode);
                if (!CodingRemoteEventMapper.TryMap(failed, session, out var remoteEvent)) return;
                AddSessionDetails(failed, session, remoteEvent);
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                    await _sink.PublishAsync(remoteEvent, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A phone delivery failure must not block the next queued message.
                System.Diagnostics.Trace.TraceWarning("Queued send failure notification failed ({0}).", ex.GetType().Name);
            }
        }

        private void TrackReply(AppServerEventArgs appEvent)
        {
            switch ((appEvent.EventType ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "assistant":
                    // Raised once per finished agent message with its full text; the last one of
                    // the turn is the answer.
                    if (!string.IsNullOrWhiteSpace(appEvent.Content))
                    {
                        _replies[appEvent.ThreadId] = new KeyValuePair<string, string>(appEvent.TurnId ?? string.Empty, appEvent.Content);
                    }
                    break;
                case "turn_started":
                case "turn_failed":
                case "turn_interrupted":
                case "error":
                    _replies.TryRemove(appEvent.ThreadId, out _);
                    break;
            }
        }

        private void AddSessionDetails(AppServerEventArgs appEvent, ChatSession session, RemoteRelayEvent remoteEvent)
        {
            if (remoteEvent == null)
            {
                return;
            }
            remoteEvent.NoticeTitle = session?.Title;
            if (session != null && remoteEvent.Payload != null)
                remoteEvent.Payload["mode"] = session.Mode == MyCodex.Domain.Enums.AppInteractionMode.Office ? "office" : "coding";
            if (remoteEvent.EventType != RemoteEventTypes.CodingMessageCompleted &&
                remoteEvent.EventType != RemoteEventTypes.OfficeMessageCompleted)
            {
                return;
            }
            if (_replies.TryRemove(appEvent.ThreadId, out var reply) &&
                (string.IsNullOrEmpty(appEvent.TurnId) || string.IsNullOrEmpty(reply.Key) ||
                 string.Equals(reply.Key, appEvent.TurnId, StringComparison.Ordinal)))
            {
                remoteEvent.NoticeText = reply.Value;
            }
        }
    }
}
