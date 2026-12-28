using System;
using MyCodex.Shared.Helpers;

namespace MyCodex.Application.Services
{
    public sealed class SendOperationContext
    {
        public SendOperationContext(
            string runtimeSource,
            string runtimeProfileId,
            string workspaceId,
            string sessionId)
        {
            RuntimeSource = TextValueHelper.TrimToEmpty(runtimeSource);
            RuntimeProfileId = TextValueHelper.TrimToEmpty(runtimeProfileId);
            WorkspaceId = TextValueHelper.TrimToEmpty(workspaceId);
            SessionId = TextValueHelper.TrimToEmpty(sessionId);
        }

        public string RuntimeSource { get; }

        public string RuntimeProfileId { get; }

        public string WorkspaceId { get; }

        public string SessionId { get; }

        public bool Matches(
            string runtimeSource,
            string runtimeProfileId,
            string workspaceId,
            string sessionId)
        {
            return string.Equals(RuntimeSource, TextValueHelper.TrimToEmpty(runtimeSource), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(RuntimeProfileId, TextValueHelper.TrimToEmpty(runtimeProfileId), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(WorkspaceId, TextValueHelper.TrimToEmpty(workspaceId), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(SessionId, TextValueHelper.TrimToEmpty(sessionId), StringComparison.OrdinalIgnoreCase);
        }

        public bool MatchesRuntime(
            string runtimeSource,
            string runtimeProfileId)
        {
            return string.Equals(RuntimeSource, TextValueHelper.TrimToEmpty(runtimeSource), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(RuntimeProfileId, TextValueHelper.TrimToEmpty(runtimeProfileId), StringComparison.OrdinalIgnoreCase);
        }
    }
}
