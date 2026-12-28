using System.Collections.Generic;
using MyCodex.Domain.Entities;

namespace MyCodex.Infrastructure.RemoteRelay
{
    internal static class CodingRemoteStateLists
    {
        // The state store treats a missing list and an empty list alike, so initializing all three is safe for every caller.
        internal static void Ensure(AppStateSnapshot snapshot)
        {
            if (snapshot.RecentWorkspaces == null)
            {
                snapshot.RecentWorkspaces = new List<WorkspaceInfo>();
            }

            if (snapshot.Sessions == null)
            {
                snapshot.Sessions = new List<ChatSession>();
            }

            if (snapshot.RuntimeProfiles == null)
            {
                snapshot.RuntimeProfiles = new List<RuntimeProfileStateSnapshot>();
            }
        }
    }
}
