using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Services;
using MyCodex.Infrastructure.Instances;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Forms;

namespace MyCodex.WinForms
{
    /// <summary>
    /// Runs without a window while MyCodex is closed: keeps this computer reachable and opens the target a paired phone
    /// asks for. Once a target window has started, that window does this work and the helper steps aside.
    /// </summary>
    internal sealed class PhoneWakeHelper
    {
        internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2.5);

        private readonly Func<bool> _enabled;
        private readonly Func<bool> _targetsOpen;
        private readonly Func<bool> _targetReady;
        private readonly Func<CancellationToken, Task> _poll;
        private readonly Action _stepAside;
        private readonly RemoteWakeGuard _guard;
        private bool _targetsWereOpen;
        private bool _accepting = true;
        private TimeSpan _sincePoll = PollInterval;

        internal PhoneWakeHelper(Func<bool> enabled, Func<bool> targetsOpen, Func<bool> targetReady, Func<CancellationToken, Task> poll,
            Action stepAside, RemoteWakeGuard guard)
        {
            _enabled = enabled;
            _targetsOpen = targetsOpen;
            _targetReady = targetReady;
            _poll = poll;
            _stepAside = stepAside;
            _guard = guard;
        }

        internal static bool IsRequested(string[] args) =>
            string.Equals(args?.FirstOrDefault(), PhoneWakeStartup.Argument, StringComparison.OrdinalIgnoreCase);

        internal static int Run(string[] args, string channelId, AppConfigService sharedPaths, TargetCatalogStore catalog)
        {
            var startup = new PhoneWakeStartup(channelId);
            if (startup.Enabled != true || !startup.MayRun) return 0;
            using (var gate = startup.TryBecomeHelper(TimeSpan.FromSeconds(10)))
            {
                if (gate == null) return 0;
                using (var stop = startup.OpenStopSignal())
                using (var life = new CancellationTokenSource())
                {
                    // Setup ends the helper through the signal; anything else that holds the reservation passes.
                    while (TargetInstanceCoordinator.IsInstallationBusy())
                        if (stop.WaitOne(CheckInterval)) return 0;
                    var registration = ThreadPool.RegisterWaitForSingleObject(stop, (state, timedOut) =>
                    {
                        try { life.Cancel(); }
                        catch (ObjectDisposedException) { } // The helper is leaving anyway.
                    }, null, Timeout.Infinite, true);
                    var guard = new RemoteWakeGuard();
                    if (args.Contains(PhoneWakeStartup.AfterInstallationArgument, StringComparer.OrdinalIgnoreCase)) guard.TargetsExited();
                    var root = catalog.GetSharedRoot();
                    var cloud = OfficialCloudOrigin.CreateClient(sharedPaths);
                    cloud.AccountChanging += startup.Forget;
                    using (var directory = new ComputerDirectoryCoordinator(
                        cloud, catalog, new TargetWindowLauncher(catalog, channelId, root),
                        null, null, acceptWake: () => startup.Enabled == true && guard.Accept(),
                        accountChanged: startup.ReconcileAccount))
                    {
                        new PhoneWakeHelper(() => startup.Enabled == true, () => TargetInstanceCoordinator.HasRegisteredTargets(root),
                            () => TargetInstanceCoordinator.Discover(channelId, root).Any(ServesPhones),
                            directory.PollDirectoryAsync, directory.Dispose, guard).RunAsync(life.Token).GetAwaiter().GetResult();
                    }
                    registration.Unregister(null);
                }
            }
            return 0;
        }

        private async Task RunAsync(CancellationToken token)
        {
            try
            {
                while (await StepAsync(token).ConfigureAwait(false))
                    await Task.Delay(CheckInterval, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        internal async Task<bool> StepAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!_enabled()) return false;
            _sincePoll += CheckInterval;
            // An unreadable record may belong to a window that is just opening.
            if (Check(_targetsOpen, true))
            {
                _targetsWereOpen = true;
                // A target can take minutes to start, or wait for an answer at the computer. Until one is ready the
                // computer must stay reachable, also for its other targets.
                if (Check(_targetReady, false))
                {
                    _stepAside();
                    return true;
                }
            }
            else if (_targetsWereOpen)
            {
                _targetsWereOpen = false;
                _guard.TargetsExited();
                _sincePoll = PollInterval;
            }
            // A phone may have been waiting for the quiet period to end.
            var accepting = _guard.Accept();
            if (accepting && !_accepting) _sincePoll = PollInterval;
            _accepting = accepting;
            if (_sincePoll < PollInterval) return true;
            _sincePoll = TimeSpan.Zero;
            await _poll(token).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// A started target does. One of another installation does not answer this process, so it is taken at its word:
        /// both share the account, and the program in use goes before one that waits in the background.
        /// </summary>
        internal static bool ServesPhones(TargetInstanceReply target) =>
            target.Status?.Lifecycle == TargetInstanceLifecycle.Running || target.Instance != null &&
            !string.Equals(Path.GetDirectoryName(target.Instance.ExecutablePath),
                AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        private static bool Check(Func<bool> targets, bool whenUnknown)
        {
            try { return targets(); }
            catch (Exception e)
            {
                Trace.TraceWarning("Phone wake helper could not check open targets ({0}).", e.GetType().Name);
                return whenUnknown;
            }
        }
    }
}
