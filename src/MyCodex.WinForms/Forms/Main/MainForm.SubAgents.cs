using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private int _subAgentRuntimeVersion;
        private readonly SubAgentRuntimeState _subAgentState = new SubAgentRuntimeState();

        private string GetSubAgentRequesterName(string threadId) =>
            SubAgentDisplayPlanner.BuildRequesterName(FindSessionByThreadId(threadId), _subAgentState.Summaries, threadId);

        private async Task<AppServerThreadDetails> ReadSubAgentThreadAsync(string threadId)
        {
            var version = _subAgentRuntimeVersion;
            var eventVersion = _subAgentState.GetEventVersion(threadId);
            var details = await _appServerClient.ReadThreadAsync(threadId);
            if (IsDisposed || version != _subAgentRuntimeVersion) throw new OperationCanceledException();
            if (details != null && !string.Equals(details.ThreadId, threadId, StringComparison.Ordinal)) throw new InvalidOperationException("Thread identity mismatch.");
            if (details != null && !_subAgentState.DeletedThreads.Contains(threadId) && eventVersion == _subAgentState.GetEventVersion(threadId))
            {
                _subAgentState.RecordThread(threadId, details);
                UpdateSubAgentBusyState(threadId, details.ThreadStatus);
            }
            return details;
        }

        private async Task RefreshSubAgentParentAsync(ChatSession parent)
        {
            var client = _appServerClient as IAppServerSubAgentClient;
            if (client == null) throw new NotSupportedException();
            var version = _subAgentRuntimeVersion;
            var threads = await client.ListSubAgentThreadsAsync(parent.ThreadId, CancellationToken.None);
            if (IsDisposed || version != _subAgentRuntimeVersion || !_sessions.Contains(parent)) throw new OperationCanceledException();
            var changed = MergeSubAgentSessions(parent, LocalSubAgentThreadSyncPlanner.FilterCurrentParentSubAgents(
                threads, parent.ThreadId, _projectInstructionsHelperThreadIds));
            if (!_subAgentState.PrimedParents.Contains(parent.ThreadId))
            {
                var history = await _appServerClient.ReadThreadAsync(parent.ThreadId);
                if (IsDisposed || version != _subAgentRuntimeVersion) throw new OperationCanceledException();
                if (history != null)
                {
                    foreach (var activity in history.Activities.AsEnumerable().Reverse()) TrackSubAgentWork(activity, true);
                }
                _subAgentState.PrimedParents.Add(parent.ThreadId);
            }
            if (changed) RefreshSessionList();
            else RefreshOpenSubAgentWorkbenchLists();
        }

        private void TrackSubAgentWork(AppServerEventArgs e, bool historical = false)
        {
            if (e == null) return;
            historical |= e.IsHistorical;
            var route = AppServerEventRouting.Resolve(e);
            if (!historical && (e.SubAgentActivity != null || e.ThreadStatus != null || e.Collaboration != null ||
                route == AppServerEventRoute.TurnStarted || AppServerEventRouting.IsTurnTerminal(route)))
                _subAgentState.CountEvent(e);
            var agentActivity = e.SubAgentActivity;
            if (agentActivity != null && _subAgentState.DeletedThreads.Contains(agentActivity.AgentThreadId))
                agentActivity = null;
            if (agentActivity != null && !string.IsNullOrWhiteSpace(agentActivity.AgentThreadId))
            {
                _subAgentState.RecordActivity(agentActivity, historical);
                if (!historical)
                {
                    if (agentActivity.Kind == "started") MarkThreadBusy(agentActivity.AgentThreadId);
                    else if (agentActivity.Kind == "completed" || agentActivity.Kind == "interrupted") ClearThreadBusy(agentActivity.AgentThreadId);
                    _ = RefreshAgentWorkAsync(agentActivity.AgentThreadId);
                }
            }
            if (e.ThreadStatus != null && !string.IsNullOrWhiteSpace(e.ThreadId)) _subAgentState.RecordThreadStatus(e.ThreadId, e.ThreadStatus);
            if (!historical && e.ThreadStatus != null && !string.IsNullOrWhiteSpace(e.ThreadId) &&
                (_subAgentState.Statuses.ContainsKey(e.ThreadId) || FindSessionByThreadId(e.ThreadId)?.IsSubAgent == true))
                UpdateSubAgentBusyState(e.ThreadId, e.ThreadStatus);
            if (LocalSubAgentThreadSyncPlanner.IsUserSubAgent(e.ThreadSummary) && !string.IsNullOrWhiteSpace(e.ThreadSummary.ParentThreadId) &&
                !_projectInstructionsHelperThreadIds.Contains(e.ThreadSummary.ThreadId))
            {
                var parent = FindSessionByThreadId(e.ThreadSummary.ParentThreadId);
                if (parent != null) MergeSubAgentSessions(parent, new[] { e.ThreadSummary });
            }
            _subAgentState.RecordCollaboration(e.Collaboration, historical);
            // A spawned agent is listed as soon as its thread exists rather than on the next timer tick.
            if (!historical && IsCurrentSessionThread(e.ThreadId) && (e.Collaboration?.Tool == "spawnAgent" && e.Collaboration.Status != "inProgress" ||
                agentActivity?.Kind == "started" && FindSessionByThreadId(agentActivity.AgentThreadId) == null))
                _ = RunLocalCurrentSubAgentThreadSyncAsync();
        }

        private async Task RefreshAgentWorkAsync(string threadId)
        {
            try { await ReadSubAgentThreadAsync(threadId); }
            catch (Exception ex) { Trace.TraceWarning("Subagent work refresh failed: {0}", ex.Message); }
        }

        private void UpdateSubAgentBusyState(string threadId, AppServerThreadStatus status)
        {
            switch (status?.Type)
            {
                case "active":
                    MarkThreadBusy(threadId);
                    break;
                case "idle":
                case "notLoaded":
                case "systemError":
                    ClearThreadBusy(threadId);
                    break;
            }
        }

        private async Task RunLocalCurrentSubAgentThreadSyncAsync()
        {
            if (_isLocalSubAgentThreadSyncRunning || _isRuntimeWindowTransitionInProgress ||
                _currentInteractionMode == AppInteractionMode.Office) return;
            var client = _appServerClient as IAppServerSubAgentClient;
            if (client == null) return;
            var parents = _sessions.Where(session => session.Mode == AppInteractionMode.Coding &&
                    !string.IsNullOrWhiteSpace(session.ThreadId) &&
                    ReferenceEquals(session, _currentSession) && !_subAgentWorkbenches.ContainsKey(session.Id))
                .ToArray();
            if (parents.Length == 0) return;
            var version = _subAgentRuntimeVersion;
            _isLocalSubAgentThreadSyncRunning = true;
            try
            {
                var changed = false;
                foreach (var parent in parents)
                {
                    var threads = await client.ListSubAgentThreadsAsync(parent.ThreadId, CancellationToken.None);
                    if (IsDisposed || version != _subAgentRuntimeVersion || _isRuntimeWindowTransitionInProgress ||
                        !_sessions.Contains(parent)) return;
                    var descendants = LocalSubAgentThreadSyncPlanner.FilterCurrentParentSubAgents(
                        threads, parent.ThreadId, _projectInstructionsHelperThreadIds);
                    changed |= MergeSubAgentSessions(parent, descendants);
                }
                if (changed) RefreshSessionList();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Subagent discovery failed: {0}", ex.Message);
            }
            finally
            {
                if (version == _subAgentRuntimeVersion) _isLocalSubAgentThreadSyncRunning = false;
            }
        }

        private bool MergeSubAgentSessions(ChatSession parent, IEnumerable<AppServerThreadSummary> threads)
        {
            var workspace = FindWorkspaceById(parent.WorkspaceId);
            if (workspace == null) return false;
            var changed = false;
            foreach (var thread in threads)
            {
                if (thread == null || _subAgentState.DeletedThreads.Contains(thread.ThreadId)) continue;
                (_appServerClient as IAppServerSubAgentClient)?.RememberSubAgentParent(thread.ThreadId, thread.ParentThreadId);
                _subAgentState.Summaries[thread.ThreadId] = thread;
                var session = _sessions.FirstOrDefault(candidate =>
                    string.Equals(candidate.ThreadId, thread.ThreadId, StringComparison.OrdinalIgnoreCase));
                if (session == null)
                {
                    // Group under the parent workspace; never use this grouping to override the agent's runtime cwd.
                    session = _sessionService.CreateImportedSession(workspace, thread);
                    session.Mode = AppInteractionMode.Coding;
                    _sessions.Add(session);
                    changed = true;
                }
                var nickname = string.IsNullOrWhiteSpace(thread.AgentNickname) ? session.SubAgentNickname : thread.AgentNickname;
                var role = string.IsNullOrWhiteSpace(thread.AgentRole) ? session.SubAgentRole : thread.AgentRole;
                var depth = thread.SubagentDepth ?? session.SubAgentDepth;
                changed |= (thread.UpdatedAt != default(DateTime) && session.LastActiveAt != thread.UpdatedAt) || session.Preview != thread.Preview ||
                    session.ParentThreadId != thread.ParentThreadId || session.SubAgentNickname != nickname ||
                    session.SubAgentRole != role || session.SubAgentDepth != depth || !session.IsSubAgent;
                session.IsSubAgent = true;
                session.ParentThreadId = thread.ParentThreadId;
                session.SubAgentDepth = depth;
                session.SubAgentNickname = nickname;
                session.SubAgentRole = role;
                session.Preview = thread.Preview;
                if (thread.UpdatedAt != default(DateTime)) session.LastActiveAt = thread.UpdatedAt;
                if (!string.IsNullOrWhiteSpace(thread.SessionPath)) session.SessionPath = thread.SessionPath;
            }
            if (changed) _backgroundStateSave.Request();
            return changed;
        }
    }
}
