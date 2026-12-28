using System;
using System.Collections.Generic;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;

namespace MyCodex.Application.CodingRemote
{
    public sealed class RemoteGoalEventState
    {
        private readonly Dictionary<string, bool> _managedTurns = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, RemoteRelayEvent> _latest = new Dictionary<string, RemoteRelayEvent>(StringComparer.Ordinal);

        public bool IsManagedTurn(ChatSession session)
        {
            bool managed;
            return session != null && _managedTurns.TryGetValue(session.Id, out managed) && managed;
        }

        public RemoteRelayEvent Observe(AppServerEventArgs appEvent, ChatSession session)
        {
            if (session == null || appEvent == null || appEvent.IsHistorical) return null;
            var type = appEvent.EventType;
            if (type == "turn_started")
            {
                var status = Normalize(session.ThreadGoalStatus);
                _managedTurns[session.Id] = !string.IsNullOrWhiteSpace(session.ThreadGoalObjective) && (status == "active" || status == "paused" || status == "blocked");
                if (IsManagedTurn(session)) _latest.Remove(session.Id);
            }
            if (type == "thread_goal_cleared")
            {
                _managedTurns[session.Id] = false;
                _latest.Remove(session.Id);
                return Create(session, "cleared", "none", 0);
            }
            if (type == "thread_goal_updated" && appEvent.ThreadGoal != null)
            {
                var goal = appEvent.ThreadGoal;
                var status = Normalize(goal.Status);
                var version = RemoteSessionInsights.GoalVersion(goal.Objective, goal.TokenBudget, goal.CreatedAt);
                if (status == "active") _managedTurns[session.Id] = true;
                return Remember(session, status, version, goal.UpdatedAt);
            }
            if (type == "turn_failed" && IsManagedTurn(session))
                return Remember(session, "failed", RemoteSessionInsights.GoalVersion(session), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return null;
        }

        public Dictionary<string, object> Snapshot(ChatSession session)
        {
            var version = RemoteSessionInsights.GoalVersion(session);
            RemoteRelayEvent latest;
            if (_latest.TryGetValue(session.Id, out latest) && Equals(latest.Payload["goalVersion"], version))
                return new Dictionary<string, object>(latest.Payload);
            var status = Normalize(session.ThreadGoalStatus);
            return version != "none" && IsTerminal(status)
                ? new Dictionary<string, object>(Create(session, status, version, session.ThreadGoalUpdatedAt ?? 0).Payload) : null;
        }

        private RemoteRelayEvent Remember(ChatSession session, string status, string version, long updatedAt)
        {
            RemoteRelayEvent previous;
            if (_latest.TryGetValue(session.Id, out previous) && Equals(previous.Payload["goalVersion"], version) && Equals(previous.Payload["goalStatus"], status)) return null;
            var value = Create(session, status, version, updatedAt);
            _latest[session.Id] = value;
            return value;
        }

        private static RemoteRelayEvent Create(ChatSession session, string status, string version, long updatedAt)
        {
            var identity = version + ":" + status + ":" + updatedAt;
            return new RemoteRelayEvent
            {
                EventType = (session.Mode == AppInteractionMode.Office ? "office" : "coding") + ".goal.updated",
                OperationId = identity,
                Payload = new Dictionary<string, object>
                {
                    { "sessionId", session.Id }, { "threadId", session.ThreadId }, { "goalVersion", version },
                    { "goalStatus", status }, { "goalEventId", identity }, { "goalTerminal", IsTerminal(status) }
                }
            };
        }

        public static string Normalize(string status) { return (status ?? string.Empty).Replace("_", "").Replace("-", "").ToLowerInvariant(); }
        public static bool IsTerminal(string status) { return status == "complete" || status == "completed" || status == "budgetlimited" || status == "blocked" || status == "failed"; }
    }
}
