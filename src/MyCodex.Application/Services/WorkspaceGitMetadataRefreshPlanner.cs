using System;
using System.Collections.Generic;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.Services
{
    public static class WorkspaceGitMetadataRefreshPlanner
    {
        public static IEnumerable<string[]> PlanUnixBatches(IEnumerable<string> workspacePaths, WorkspaceService workspaceService)
        {
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in workspacePaths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                string normalized;
                try { normalized = workspaceService.NormalizeWorkspacePath(path); }
                catch { continue; }
                if (WorkspacePathUtilities.LooksLikeUnixAbsolutePath(normalized) && seen.Add(normalized))
                    paths.Add(normalized);
            }

            for (var start = 0; start < paths.Count;)
            {
                // Bound both the remote work per request and the quoted Windows command line.
                var end = start + 1;
                var length = paths[start].Length;
                while (end < paths.Count && end - start < 16 && length + paths[end].Length <= 4096)
                    length += paths[end++].Length;
                yield return  paths.GetRange(start, end - start).ToArray();
                start = end;
            }
        }

        public static bool Apply(IList<WorkspaceInfo> recentWorkspaces, WorkspaceInfo currentWorkspace, WorkspaceInfo refreshedWorkspace)
        {
            if (refreshedWorkspace == null || string.IsNullOrWhiteSpace(refreshedWorkspace.Id))
            {
                return false;
            }

            var changed = false;
            if (IsSameWorkspace(currentWorkspace, refreshedWorkspace))
            {
                changed |= CopyGitMetadata(currentWorkspace, refreshedWorkspace);
            }

            if (recentWorkspaces == null)
            {
                return changed;
            }

            for (var i = 0; i < recentWorkspaces.Count; i++)
            {
                var workspace = recentWorkspaces[i];
                if (ReferenceEquals(workspace, currentWorkspace) || !IsSameWorkspace(workspace, refreshedWorkspace))
                {
                    continue;
                }

                changed |= CopyGitMetadata(workspace, refreshedWorkspace);
            }

            return changed;
        }

        private static bool IsSameWorkspace(WorkspaceInfo left, WorkspaceInfo right)
        {
            return left != null &&
                   right != null &&
                   !string.IsNullOrWhiteSpace(left.Id) &&
                   !string.IsNullOrWhiteSpace(right.Id) &&
                   string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase);
        }

        private static bool CopyGitMetadata(WorkspaceInfo target, WorkspaceInfo source)
        {
            if (target == null || source == null)
            {
                return false;
            }

            if (string.Equals(target.GitBranch, source.GitBranch, StringComparison.Ordinal))
            {
                return false;
            }

            target.GitBranch = source.GitBranch;
            return true;
        }
    }
}
