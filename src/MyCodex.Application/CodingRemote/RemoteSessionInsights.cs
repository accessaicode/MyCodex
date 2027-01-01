using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;

namespace MyCodex.Application.CodingRemote
{
    public sealed class RemoteSessionInsightsRequest
    {
        public string Action { get; set; }
        public string SessionId { get; set; }
        public bool Office { get; set; }
        public string Objective { get; set; }
        public long? TokenBudget { get; set; }
        public string ExpectedGoalVersion { get; set; }
        public string OperationId { get; set; }
        public string DeviceId { get; set; }
        public string ActivityId { get; set; }
        public string Cursor { get; set; }
        public bool StatusOnly { get; set; }
    }

    public interface IRemoteSessionInsights
    {
        Task<Dictionary<string, object>> ExecuteAsync(RemoteSessionInsightsRequest request, CancellationToken cancellationToken);
    }

    // Called on the host UI context, so persisted and visible sessions share one owner.
    public sealed class RemoteSessionInsights : IRemoteSessionInsights
    {
        private readonly IAppServerThreadClient _client;
        private readonly Func<string, ChatSession> _findSession;
        private readonly Func<ChatSession, WorkspaceInfo> _findWorkspace;
        private readonly Func<ChatSession, bool> _canManage;
        private readonly Func<ChatSession, Task> _ensureThread;
        private readonly Func<ChatSession, ApprovalMode> _approval;
        private readonly Func<ChatSession, string> _model;
        private readonly Func<ChatSession, string> _reasoning;
        private readonly Action<ChatSession, AppServerThreadGoal> _applyGoal;
        private readonly Func<CodingRemoteMessageSendRequest, bool, CancellationToken, Task<CodingRemoteMessageSendResult>> _send;
        private readonly RemoteGoalEventState _goalEvents;
        private readonly RemoteActivityFeed _activities;

        public RemoteSessionInsights(IAppServerThreadClient client, Func<string, ChatSession> findSession,
            Func<ChatSession, WorkspaceInfo> findWorkspace, Func<ChatSession, bool> canManage,
            Func<ChatSession, Task> ensureThread, Func<ChatSession, ApprovalMode> approval,
            Func<ChatSession, string> model, Func<ChatSession, string> reasoning,
            Action<ChatSession, AppServerThreadGoal> applyGoal,
            Func<CodingRemoteMessageSendRequest, bool, CancellationToken, Task<CodingRemoteMessageSendResult>> send,
            RemoteGoalEventState goalEvents = null, RemoteActivityFeed activities = null)
        {
            _client = client; _findSession = findSession; _findWorkspace = findWorkspace;
            _canManage = canManage; _ensureThread = ensureThread; _approval = approval;
            _model = model; _reasoning = reasoning; _applyGoal = applyGoal; _send = send;
            _goalEvents = goalEvents ?? new RemoteGoalEventState();
            _activities = activities ?? new RemoteActivityFeed();
        }

        public async Task<Dictionary<string, object>> ExecuteAsync(RemoteSessionInsightsRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var session = _findSession(request.SessionId);
            var mode = request.Office ? AppInteractionMode.Office : AppInteractionMode.Coding;
            if (session == null || session.Mode != mode) throw Error("session_not_found");
            if (request.Action == "activities")
            {
                var activityThread = session.ThreadId;
                var reading = _activities.BeginHistory(session);
                if (reading != null)
                {
                    AppServerThreadDetails history = null;
                    try { history = await _client.ReadThreadAsync(activityThread, cancellationToken); }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception) { /* The live timeline is still available without history. */ }
                    finally { _activities.Restore(session, activityThread, reading, history); }
                    cancellationToken.ThrowIfCancellationRequested();
                    var current = _findSession(request.SessionId);
                    if (current == null || current.Mode != mode || current.ThreadId != activityThread) throw Error("session_not_found");
                }
                return _activities.Read(session, request.ActivityId, request.Cursor, request.StatusOnly);
            }
            if (request.Action == "statistics") return Build(session);
            if (request.Action != "get" && request.Action != "set" && request.Action != "clear") throw Error("invalid_command");
            if (!SupportsGoals()) throw Error("goal_not_supported");
            var workspace = _findWorkspace(session);
            if (workspace == null) throw Error("workspace_not_found");
            if (!string.IsNullOrWhiteSpace(session.ThreadId))
            {
                var original = session.ThreadId;
                var current = await _client.GetThreadGoalAsync(original, workspace.RootPath, _approval(session));
                cancellationToken.ThrowIfCancellationRequested();
                if (original != session.ThreadId || (current?.ThreadId != null && current.ThreadId != original)) throw Error("goal_changed");
                _applyGoal(session, current);
            }
            if (request.Action == "get") return Build(session);
            if (!_canManage(session)) throw Error("session_busy");
            if (!string.Equals(request.ExpectedGoalVersion, GoalVersion(session), StringComparison.Ordinal)) throw Error("goal_changed");
            if (request.Action == "clear")
            {
                var original = session.ThreadId;
                if (!string.IsNullOrWhiteSpace(original))
                    await _client.ClearThreadGoalAsync(original, workspace.RootPath, _approval(session));
                if (original != session.ThreadId) throw Error("goal_changed");
                _applyGoal(session, null);
                var cleared = Build(session);
                cleared["cleared"] = true;
                return cleared;
            }
            var objective = (request.Objective ?? string.Empty).Trim();
            if (objective.Length < 6 || objective.Length > 4000 ||
                (request.TokenBudget.HasValue && (request.TokenBudget.Value <= 0 || request.TokenBudget.Value > 10000000)))
                throw Error("invalid_goal");
            await _ensureThread(session);
            cancellationToken.ThrowIfCancellationRequested();
            if (!_canManage(session)) throw Error("session_busy");
            var thread = session.ThreadId;
            if (string.IsNullOrWhiteSpace(thread)) throw Error("goal_not_confirmed");
            var goal = await _client.SetThreadGoalAsync(thread, workspace.RootPath, _approval(session), objective, request.TokenBudget);
            if (goal == null) goal = await _client.GetThreadGoalAsync(thread, workspace.RootPath, _approval(session));
            if (goal == null || thread != session.ThreadId || goal.Objective != objective ||
                (goal.ThreadId != null && goal.ThreadId != thread) ||
                (request.TokenBudget.HasValue && goal.TokenBudget != request.TokenBudget))
                throw Error("goal_not_confirmed");
            _applyGoal(session, goal);
            var result = Build(session);
            result["goalSaved"] = true;
            result["started"] = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_canManage(session)) throw Error("session_busy");
                var sent = await _send(new CodingRemoteMessageSendRequest
                {
                    SessionId = session.Id, OperationId = request.OperationId, DeviceId = request.DeviceId,
                    RequiredThreadId = thread, Text = "Please start working on the current goal."
                }, request.Office, cancellationToken);
                result["started"] = sent != null && sent.Accepted && !sent.RecreatedThread;
                if (sent?.RecreatedThread == true) result["startError"] = "goal_start_failed";
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                result["startError"] = "goal_start_failed";
            }
            return result;
        }

        private bool SupportsGoals()
        {
            var connection = _client as IAppServerConnectionClient;
            return connection == null || (connection.ProtocolCapabilities != null && connection.ProtocolCapabilities.SupportsExperimentalApi);
        }

        private Dictionary<string, object> Build(ChatSession session)
        {
            var data = RemoteSessionInsightsPayload.Build(session, _model(session), _reasoning(session));
            data["goalSupported"] = SupportsGoals();
            data["canManageGoal"] = _canManage(session);
            data["goalNotification"] = _goalEvents.Snapshot(session);
            return data;
        }

        public static string GoalVersion(ChatSession session)
        {
            return GoalVersion(session.ThreadGoalObjective, session.ThreadGoalTokenBudget, session.ThreadGoalCreatedAt);
        }

        public static string GoalVersion(string objective, long? budget, long? createdAt)
        {
            if (string.IsNullOrWhiteSpace(objective)) return "none";
            var value = Convert.ToString(createdAt, CultureInfo.InvariantCulture) + "\n" + objective + "\n" + Convert.ToString(budget, CultureInfo.InvariantCulture);
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }

        private static CodingRemoteOperationException Error(string code) { return new CodingRemoteOperationException(code, code); }
    }

    public static class RemoteSessionInsightsPayload
    {
        public static Dictionary<string, object> Build(ChatSession session, string model, string reasoning)
        {
            return new Dictionary<string, object>
            {
                { "sessionId", session.Id }, { "workspaceId", session.WorkspaceId }, { "title", session.Title },
                { "threadId", session.ThreadId }, { "modelId", model }, { "reasoningEffort", reasoning },
                { "createdAt", session.CreatedAt.ToString("o", CultureInfo.InvariantCulture) },
                { "lastActiveAt", session.LastActiveAt.ToString("o", CultureInfo.InvariantCulture) },
                { "queriedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                { "contextWindow", session.ThreadTokenUsageModelContextWindow },
                { "totalTokens", session.ThreadTokenUsageTotalTokens }, { "inputTokens", session.ThreadTokenUsageInputTokens },
                { "cachedInputTokens", session.ThreadTokenUsageCachedInputTokens }, { "outputTokens", session.ThreadTokenUsageOutputTokens },
                { "reasoningOutputTokens", session.ThreadTokenUsageReasoningOutputTokens },
                { "lastTotalTokens", session.ThreadTokenUsageLastTotalTokens }, { "lastInputTokens", session.ThreadTokenUsageLastInputTokens },
                { "lastCachedInputTokens", session.ThreadTokenUsageLastCachedInputTokens }, { "lastOutputTokens", session.ThreadTokenUsageLastOutputTokens },
                { "lastReasoningOutputTokens", session.ThreadTokenUsageLastReasoningOutputTokens },
                { "goalVersion", RemoteSessionInsights.GoalVersion(session) },
                { "goal", string.IsNullOrWhiteSpace(session.ThreadGoalObjective) ? null : new Dictionary<string, object>
                    {
                        { "objective", session.ThreadGoalObjective }, { "status", session.ThreadGoalStatus },
                        { "tokenBudget", session.ThreadGoalTokenBudget }, { "tokensUsed", session.ThreadGoalTokensUsed },
                        { "timeUsedSeconds", session.ThreadGoalTimeUsedSeconds }, { "createdAt", session.ThreadGoalCreatedAt },
                        { "updatedAt", session.ThreadGoalUpdatedAt }
                    }
                }
            };
        }
    }
}
