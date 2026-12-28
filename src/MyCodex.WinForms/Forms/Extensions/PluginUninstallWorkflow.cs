using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Shared.Helpers;

namespace MyCodex.WinForms.Forms
{
    internal static class PluginUninstallWorkflow
    {
        public static async Task ExecuteAsync(
            Func<Task> uninstallFromRuntimeAsync,
            Action removeTrackedPlugin)
        {
            if (uninstallFromRuntimeAsync == null)
            {
                throw new ArgumentNullException(nameof(uninstallFromRuntimeAsync));
            }

            await uninstallFromRuntimeAsync();
            removeTrackedPlugin?.Invoke();
        }

        public static bool IsStillInstalled(
            AppServerPluginSummary target,
            IEnumerable<AppServerPluginSummary> refreshedPlugins)
        {
            if (target == null || refreshedPlugins == null)
            {
                return false;
            }

            return refreshedPlugins.Any(candidate =>
                candidate != null &&
                candidate.Installed &&
                RefersToSamePlugin(target, candidate));
        }

        private static bool RefersToSamePlugin(
            AppServerPluginSummary target,
            AppServerPluginSummary candidate)
        {
            var targetRemoteId = TextValueHelper.TrimToNull(target.RemotePluginId);
            var candidateRemoteId = TextValueHelper.TrimToNull(candidate.RemotePluginId);
            if (!string.IsNullOrWhiteSpace(targetRemoteId) &&
                !string.IsNullOrWhiteSpace(candidateRemoteId))
            {
                return string.Equals(targetRemoteId, candidateRemoteId, StringComparison.OrdinalIgnoreCase);
            }

            var targetId = TextValueHelper.TrimToNull(target.PluginId);
            var candidateId = TextValueHelper.TrimToNull(candidate.PluginId);
            if (!string.IsNullOrWhiteSpace(targetId) &&
                string.Equals(targetId, candidateId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (AppServerPluginIdentity.HasMarketplaceQualifier(targetId) && AppServerPluginIdentity.HasMarketplaceQualifier(candidateId))
            {
                return false;
            }

            var targetMarketplace = PluginAppServerInstallSourceResolver.ResolveRemoteMarketplaceName(target);
            var candidateMarketplace = PluginAppServerInstallSourceResolver.ResolveRemoteMarketplaceName(candidate);
            var targetName = TextValueHelper.TrimToNull(target.Name);
            var candidateName = TextValueHelper.TrimToNull(candidate.Name);
            if (!string.IsNullOrWhiteSpace(targetMarketplace) &&
                !string.IsNullOrWhiteSpace(candidateMarketplace) &&
                !string.IsNullOrWhiteSpace(targetName) &&
                !string.IsNullOrWhiteSpace(candidateName))
            {
                return string.Equals(targetMarketplace, candidateMarketplace, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(targetName, candidateName, StringComparison.OrdinalIgnoreCase);
            }

            var targetKeys = new HashSet<string>(
                PluginAppServerInstallSourceResolver.BuildCacheKeys(target),
                StringComparer.OrdinalIgnoreCase);
            return PluginAppServerInstallSourceResolver.BuildCacheKeys(candidate)
                .Any(targetKeys.Contains);
        }
    }
}
