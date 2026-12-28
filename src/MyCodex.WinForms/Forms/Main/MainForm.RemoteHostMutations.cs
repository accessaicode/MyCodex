using MyCodex.Application.CodingRemote;
using MyCodex.Application.Services;
using MyCodex.Application.DTOs;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private void HandleRemoteHostMutation(RemoteHostMutation mutation)
        {
            if (mutation == null) return;
            var plan = RemoteHostMutationRefreshPlanner.Build(mutation);

            if (plan.ShouldBeginCompaction)
                BeginRemoteHostCompaction(plan.BeginCompactionSessionId);

            if (plan.ReloadLocalStateForCurrentRuntime)
                ReloadLocalStateForCurrentRuntimeProfile();

            if (mutation.MutationType == RemoteHostMutationTypes.SessionMessagesChanged || mutation.MutationType == RemoteHostMutationTypes.SessionThreadUpdated)
            {
                var session = FindSessionById(mutation.SessionId);
                if (!string.IsNullOrWhiteSpace(session?.ThreadId))
                    AppServerClientOnEventReceived(this, new AppServerEventArgs("user_message_changed", string.Empty, session.ThreadId));
            }

            if (plan.RefreshHostSettings)
                this.BeginInvokeSafe(async () => await RefreshAfterRemoteHostSettingsUpdateAsync().ConfigureAwait(true));

            if (!string.IsNullOrWhiteSpace(plan.StatusText))
            {
                SetLowPriorityStatus(plan.StatusText);
            }
        }

        private void BeginRemoteHostCompaction(string sessionId)
        {
            var session = FindSessionById(sessionId);
            if (session == null || string.IsNullOrWhiteSpace(session.ThreadId))
            {
                return;
            }

            TryBeginThreadCompaction(session.ThreadId);
            RefreshInputState();
        }
    }
}
