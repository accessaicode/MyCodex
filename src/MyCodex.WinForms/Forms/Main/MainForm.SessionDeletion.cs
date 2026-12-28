using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private SessionDeletionBatch _activeDeletion;

        private Task<int> DeleteSubAgentsAsync(Form owner, IReadOnlyList<ChatSession> sessions)
        {
            var targets = SubAgentWorkbenchForm.NormalizeDeleteTargets(
                sessions?.Where(session => session != null && SessionListProjection.IsSubAgent(session)));
            return targets.Count > 0 ? DeleteSessionFilesAsync(targets, owner) : Task.FromResult(0);
        }

        private bool IsSubAgentDeletionPending(string id) =>
            !string.IsNullOrWhiteSpace(id) && (_activeDeletion?.Pending.Contains(id) == true || _subAgentState.DeletedThreads.Contains(id));

        private bool IsPermanentDeletionContextCurrent(int version, string profile)
        {
            return !IsTargetStopping && !IsDisposed && !_isRuntimeWindowTransitionInProgress &&
                version == _subAgentRuntimeVersion && IsConnectedStatus() &&
                _runtimeProfileService.IsSameRuntimeProfile(profile, GetConfiguredRuntimeProfileId()) &&
                ReferenceEquals(_activeDeletion.Capabilities, _appServerClient.ProtocolCapabilities);
        }

        private async Task<int> DeleteSessionFilesAsync(List<ChatSession> sessions, Form owner = null)
        {
            if (_activeDeletion != null || IsTargetExitPreparing || IsTargetStopping || _targetEditBusy ||
                _targetReconnectPending || _isRuntimeWindowTransitionInProgress)
                throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The deletion scope is unavailable or busy. Nothing was deleted."));
            var batch = new SessionDeletionBatch(_appServerClient, owner is SubAgentWorkbenchForm);
            _activeDeletion = batch;
            try { return await DeleteSessionFilesCoreAsync(sessions, owner ?? this); }
            finally
            {
                try
                {
                    if (batch.IsSubAgentDeletion && !IsDisposed && !IsTargetStopping)
                        await FlushSubAgentDeletionAsync(batch);
                }
                finally { _activeDeletion = null; }
            }
        }

        private async Task<int> DeleteSessionFilesCoreAsync(List<ChatSession> sessions, Form owner)
        {
            if (!await EnsureAppServerAvailableForActionAsync(UiLocalization.Text("MainForm.Action.DeleteSession", "Delete session")))
                throw new InvalidOperationException(UiLocalization.Text("MainForm.Exception.AppServerDisconnectedCannotDeleteSession", "App Server is not connected. Unable to delete session."));
            var targets = (sessions ?? new List<ChatSession>()).Where(session => session != null).ToList();
            if (targets.Count == 0) throw new InvalidOperationException(UiLocalization.Text("MainForm.Exception.NoSessionFilesToDeleteInWorkspace", "No session files available for permanent deletion in current workspace."));
            var profile = GetConfiguredRuntimeProfileId();
            if (targets.Any(session => !string.IsNullOrWhiteSpace(session.RuntimeProfileId) &&
                !_runtimeProfileService.IsSameRuntimeProfile(session.RuntimeProfileId, profile)))
                throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The deletion scope is unavailable or busy. Nothing was deleted."));
            var batch = _activeDeletion;
            batch.Capabilities = _appServerClient.ProtocolCapabilities;
            var version = _subAgentRuntimeVersion;
            bool Current() => IsPermanentDeletionContextCurrent(version, profile);
            batch.Pending.UnionWith(targets.Select(session => session.ThreadId).Where(id => !string.IsNullOrWhiteSpace(id)));
            var plan = await batch.ResolveAsync(targets, () => !owner.IsDisposed && !owner.Disposing && Current(), false);
            var files = SessionStorageOperationPlanner.SelectFileDeletionSessions(targets);
            if (plan.Threads.Count == 0 && files.Count == 0)
                throw new InvalidOperationException(UiLocalization.Text("MainForm.Exception.NoSessionFilesToDeleteInWorkspace", "No session files available for permanent deletion in current workspace."));
            if (!Current() || !SessionDeletionBatch.Confirm(owner, plan, files)) return 0;
            batch.Pending.UnionWith(plan.Threads.Select(thread => thread.ThreadId));
            var verified = await batch.ResolveAsync(targets, Current, true);
            if (!SessionPermanentDeletionPlanner.SameScope(plan, verified))
                throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeChanged", "The deletion scope changed. Review it again before deleting."));
            var result = await SessionPermanentDeletionPlanner.ExecuteAsync(verified, batch.DeleteThreadAsync,
                ids => { foreach (var id in ids) HandleConfirmedThreadDeletion(id); }, Current, batch.Confirmed.Contains);
            var deletedFiles = new List<string>();
            var failedFiles = new List<string>();
            foreach (var session in files)
            {
                try
                {
                    if (!Current()) throw new OperationCanceledException();
                    await DeleteSessionFileAsync(session);
                    if (!Current()) throw new OperationCanceledException();
                    RemoveConfirmedSessionLocally(session);
                    if (batch.IsSubAgentDeletion) batch.NeedsRefresh = true;
                    deletedFiles.Add(session.SessionPath);
                }
                catch { failedFiles.Add(session.SessionPath); }
            }
            if (Current() && !batch.IsSubAgentDeletion) ApplyMainFormRefreshPreset(MainFormRefreshPreset.SessionHeaderPersist);
            var deleted = result.DeletedThreadIds.Count + deletedFiles.Count;
            var failed = result.FailedThreadIds.Count + failedFiles.Count;
            var status = LocalSessionRemovalTextPlanner.BuildPermanentDeletionResultText(result, deletedFiles, failedFiles);
            if (Current()) SetHighPriorityStatus(status);
            if (failed > 0) throw new InvalidOperationException(status);
            return deleted;
        }

        private Task DeleteSessionFileAsync(ChatSession session)
        {
            if (session == null || !string.IsNullOrWhiteSpace(session.ThreadId) || string.IsNullOrWhiteSpace(session.SessionPath))
                throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The complete deletion scope is unavailable or contains active/unknown threads. Nothing was deleted."));
            return _appServerClient.DeleteThreadFileAsync(session.SessionPath);
        }

        private void HandleConfirmedThreadDeletion(string threadId)
        {
            if (string.IsNullOrWhiteSpace(threadId)) return;
            var batch = _activeDeletion;
            var inScope = batch?.Pending.Contains(threadId) == true;
            if (inScope && !batch.Confirmed.Add(threadId)) return;
            if (!_subAgentState.DeletedThreads.Add(threadId)) return;
            RemoveConfirmedThreadLocally(threadId, inScope && batch.IsSubAgentDeletion);
        }

        private void RemoveConfirmedThreadLocally(string threadId, bool deferRefresh = false)
        {
            var deletedCurrentSession = _currentSession != null && string.Equals(_currentSession.ThreadId, threadId, StringComparison.Ordinal);
            foreach (var session in _sessions.Where(item => string.Equals(item.ThreadId, threadId, StringComparison.Ordinal)).ToArray())
                RemoveConfirmedSessionLocally(session);
            _subAgentState.Forget(threadId);
            ClearThreadBusy(threadId);
            if (deletedCurrentSession) FinalizeDeletionUiState();
            else if (deferRefresh) _activeDeletion.NeedsRefresh = true;
            else ApplyMainFormRefreshPreset(MainFormRefreshPreset.SessionHeaderPersist);
        }

        private async Task FlushSubAgentDeletionAsync(SessionDeletionBatch batch)
        {
            batch.Pending.Clear();
            if (!batch.NeedsRefresh)
            {
                foreach (var workbench in _subAgentWorkbenches.Values.ToArray())
                    if (!workbench.IsDisposed) workbench.RefreshActionState();
                return;
            }

            var watch = Stopwatch.StartNew();
            RefreshSessionList();
            RefreshHeader();
            var refreshMs = watch.ElapsedMilliseconds;
            _backgroundStateSave.Cancel();
            await SaveBackgroundStateAsync();
            Trace.TraceInformation("[SessionDeletionTiming] Phase=apply; Count={0}; RefreshMs={1}; SaveMs={2}",
                batch.Confirmed.Count, refreshMs, watch.ElapsedMilliseconds - refreshMs);
        }

        private void RemoveConfirmedSessionLocally(ChatSession session)
        {
            ApplyLocalRemovalPlan(LocalSessionRemovalPlanner.BuildSessionRemoval(session, _recentWorkspaces,
                _sessions, _inactiveRuntimeSessions, _currentWorkspace, _currentSession, false));
        }
    }
}
