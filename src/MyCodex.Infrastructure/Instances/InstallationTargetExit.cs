using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MyCodex.Infrastructure.Instances
{
    public static class InstallationTargetExit
    {
        // The installer owns SharedUpdateMutexName until file replacement finishes.
        // This process runs from the installed executable to retain authenticated IPC.
        public static async Task<int> RunAsync(string[] sharedRoots, CancellationToken cancellationToken)
        {
            // A direct/legacy invocation must not close targets without blocking new startups.
            try
            {
                using (var available = TargetInstanceCoordinator.TryReserveSharedUpdate())
                    if (available != null) return 2;
            }
            catch { return 2; }
            // It has nothing to save. Setup starts it again when it is done, also after a cancelled update.
            if (!PhoneWakeStartup.StopInstallation(AppDomain.CurrentDomain.BaseDirectory, TimeSpan.FromSeconds(15)))
                System.Diagnostics.Trace.TraceWarning("The phone wake helper did not stop in time.");
            int processId;
            using (var process = Process.GetCurrentProcess()) processId = process.Id;
            Func<TargetInstanceRecord, TargetInstanceRequest, Task<TargetInstanceReply>> send = (instance, request) =>
                Task.Run(() =>
                {
                    try { return TargetInstanceCoordinator.SendToInstance(instance, FindRoot(instance, sharedRoots), request); }
                    catch
                    {
                        // Normal shutdown can remove the record before the process finishes.
                        // Keep that process in discovery until its actual exit can be verified.
                        return new TargetInstanceReply { Instance = instance, Error = "The target's data directory cannot be verified." };
                    }
                });
            var coordinator = new TargetExitAllCoordinator(null, () =>
                TargetInstanceCoordinator.DiscoverInstallationUsers(false, processId, sharedRoots)
                    .Select(instance => send(instance, new TargetInstanceRequest { Operation = TargetInstanceOperation.Status })
                        .GetAwaiter().GetResult()).ToArray(), send);
            return await ExitTargetsAsync(coordinator, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<int> ExitTargetsAsync(TargetExitAllCoordinator coordinator, CancellationToken cancellationToken)
        {
            try
            {
                if (await coordinator.CaptureInstallationScopeAsync(cancellationToken).ConfigureAwait(false) == 0) return 0;
            }
            catch
            {
                // Never offer to kill a responsive target which has not had a chance to save.
                return coordinator.LastInspection.Count > 0 && coordinator.LastInspection.All(target => !target.Success) ? 5 : 3;
            }
            var committed = false;
            try
            {
                await coordinator.PrepareAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                await coordinator.CommitOtherTargetsAsync().ConfigureAwait(false);
                committed = true;
                return (await coordinator.WaitForOtherTargetsAsync(cancellationToken).ConfigureAwait(false)).Count == 0 ? 0 : 4;
            }
            catch { return committed ? 4 : 3; } // After commit, Setup must check the actual processes.
            finally { await coordinator.AbortAsync().ConfigureAwait(false); }
        }

        private static string FindRoot(TargetInstanceRecord instance, IEnumerable<string> roots)
        {
            var name = TargetInstanceSecurity.Route(instance.ChannelId, instance.TargetId) + ".json";
            var matches = roots.Where(root => File.Exists(Path.Combine(root, "targets", ".instances", name))).ToArray();
            if (matches.Length != 1) throw new InvalidDataException("The target's data directory cannot be verified.");
            return matches[0];
        }
    }
}
