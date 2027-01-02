using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class SubAgentWorkbenchForm
    {
        private Timer _observationTimer;
        private Timer _liveReloadTimer;
        private bool _refreshingObservation;

        private string _observationHint = ObservationHint;
        private string _failureHint = FailureHint;
        private static string ObservationHint => UiLocalization.Text("SubAgentWorkbenchForm.Observation", "Updates as the agents work; Enter opens history, F5 refreshes.");
        private static string FailureHint => UiLocalization.Text("SubAgentWorkbenchForm.RefreshFailed", "Refresh failed; status may be outdated. Press F5 to retry.");

        internal void RefreshShortcutHint()
        {
            _chatWorkbench.RefreshStatusHint(_observationHint, ObservationHint);
            _chatWorkbench.RefreshStatusHint(_failureHint, FailureHint);
            _observationHint = ObservationHint;
            _failureHint = FailureHint;
        }

        private void ConfigureObservation()
        {
            var refresh = new MenuItem(UiLocalization.Text("SubAgentWorkbenchForm.Refresh", "Refresh (&R)"));
            refresh.Click += async (sender, args) => await RefreshObservedSubAgentsAsync();
            _subAgentContextMenu.MenuItems.Add(refresh);
            var work = new MenuItem(UiLocalization.Text("SubAgentWorkbenchForm.RecentWork", "View recent work (&W)"));
            work.Click += (sender, args) =>
            {
                var session = GetSelectedListSession();
                if (session == null) return;
                var content = _operations.GetRecentWork?.Invoke(session.ThreadId) ?? session.Preview;
                _operations.OpenMessageDetail?.Invoke(this, session, ChatHistoryItemFactory.CreateWithSenderName(
                    session.SubAgentNickname ?? session.Title,
                    (session.ThreadId ?? string.Empty) + Environment.NewLine + (content ?? string.Empty),
                    MyCodex.WinForms.Controls.ChatHistoryCategory.Conversation));
            };
            _subAgentContextMenu.Popup += (sender, args) => work.Enabled = GetSelectedListSession() != null && _operations.OpenMessageDetail != null;
            _subAgentContextMenu.MenuItems.Add(work);
            if (_operations.RefreshAsync == null) return;
            // The server pushes agent threads' events to this connection, so they drive updates; this read-only
            // poll only catches what an event missed, and never resumes a thread or changes its subscription.
            _observationTimer = new Timer { Interval = 30000 };
            _observationTimer.Tick += async (sender, args) => await RefreshObservedSubAgentsAsync();
            Shown += async (sender, args) =>
            {
                _observationTimer.Start();
                await RefreshObservedSubAgentsAsync();
            };
            FormClosed += (sender, args) => _observationTimer.Stop();
        }

        /// <summary>Rereads the shown agent soon after it records a change; a burst of changes costs one read.</summary>
        private void ScheduleLiveReload()
        {
            if (_liveReloadTimer == null)
            {
                _liveReloadTimer = new Timer { Interval = 750 };
                _liveReloadTimer.Tick += (sender, args) =>
                {
                    _liveReloadTimer.Stop();
                    if (!IsDisposed) _ = LoadActiveSessionHistoryAsync();
                };
            }
            if (!_liveReloadTimer.Enabled) _liveReloadTimer.Start();
        }

        internal async Task RefreshObservedSubAgentsAsync()
        {
            if (_refreshingObservation || IsDisposed || _isDeleting) return;
            _refreshingObservation = true;
            try
            {
                if (_operations.RefreshAsync != null) await _operations.RefreshAsync();
                if (IsDisposed) return;
                if (ActiveSession != null) await LoadActiveSessionHistoryAsync();
                if (!IsDisposed && ActiveSession == null)
                {
                    SetStatus(_observationHint);
                }
            }
            catch (Exception)
            {
                if (!IsDisposed)
                {
                    _runningTurns.Clear();
                    SetStatus(_failureHint);
                    RefreshActionState();
                }
            }
            finally
            {
                _refreshingObservation = false;
            }
        }

        private void ApplyObservedSnapshot(AppServerThreadDetails details)
        {
            if (details == null || string.IsNullOrWhiteSpace(details.ThreadId)) return;
            var active = details.TurnStatuses.LastOrDefault(pair => string.Equals(pair.Value, "inProgress", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(active.Key)) _runningTurns[details.ThreadId] = active.Key;
            else if (details.ThreadStatus != null)
            {
                if (string.Equals(details.ThreadStatus.Type, "active", StringComparison.Ordinal))
                    _runningTurns[details.ThreadId] = null;
                else _runningTurns.Remove(details.ThreadId);
            }
            foreach (var activity in details.Activities) ApplySubAgentActivityEvent(activity);
            SetStatus(SubAgentDisplayPlanner.BuildStatus(details.ThreadStatus, _operations.GetAgentStatus?.Invoke(details.ThreadId)) +
                "; " + _observationHint);
            RefreshActivityDisplay();
            RefreshActionState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _observationTimer?.Dispose();
                _liveReloadTimer?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
