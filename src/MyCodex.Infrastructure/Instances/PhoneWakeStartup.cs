using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using MyCodex.Shared.Helpers;

namespace MyCodex.Infrastructure.Instances
{
    /// <summary>
    /// The user's choice to let paired phones open MyCodex, and the helper process that choice keeps running from
    /// sign-in on. Both belong to one installed executable and channel.
    /// </summary>
    public sealed class PhoneWakeStartup
    {
        public const string Argument = "--phone-wake-helper";
        /// <summary>Added by setup, which has just closed the targets, so a request from before that is not answered.</summary>
        public const string AfterInstallationArgument = "--after-installation";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string SettingsKey = @"Software\MyCodex\PhoneWake";
        private const string RunPrefix = "MyCodex.PhoneWake.";
        private const string ProcessSuffix = ".Process";
        private const string AccountSuffix = ".Account";

        private readonly RegistryKey _root;
        private readonly string _applicationPath;
        private readonly string _channelId;
        private readonly string _name;
        private readonly Action<string> _start;

        public PhoneWakeStartup(string channelId) : this(Registry.CurrentUser, CurrentExecutable(), channelId, null) { }

        internal PhoneWakeStartup(RegistryKey root, string applicationPath, string channelId, Action<string> start)
        {
            _root = root;
            _applicationPath = Path.GetFullPath(applicationPath);
            _channelId = channelId;
            _name = InstallationKey(Path.GetDirectoryName(_applicationPath)) + "." + channelId;
            _start = start ?? Start;
        }

        /// <summary>Null until the user has decided.</summary>
        public bool? Enabled
        {
            get
            {
                using (var settings = _root.OpenSubKey(SettingsKey))
                    return settings?.GetValue(_name) is int value ? value != 0 : (bool?)null;
            }
        }

        /// <summary>
        /// False for a helper that setup or MyCodex started as administrator: phones would then open MyCodex with those
        /// rights until the user signs out. Also false while an unfinished installation still needs its files repaired.
        /// The next sign-in or ordinary start of MyCodex starts the helper again.
        /// </summary>
        public bool MayRun => !TargetInstanceSecurity.IsElevated &&
            !Updates.InstallationPayload.NeedsRecovery(Path.GetDirectoryName(_applicationPath));

        public void SetEnabled(bool enabled, string accountId)
        {
            var accountKey = AccountKey(accountId);
            UpdateSettings(() =>
            {
                using (var settings = _root.CreateSubKey(SettingsKey))
                using (var run = _root.CreateSubKey(RunKey))
                {
                    // Setup finds the helper of its own installation by the quoted path.
                    if (enabled) run.SetValue(RunPrefix + _name, SignInCommand);
                    settings.SetValue(_name + AccountSuffix, accountKey);
                    settings.SetValue(_name, enabled ? 1 : 0, RegistryValueKind.DWord);
                    if (!enabled) run.DeleteValue(RunPrefix + _name, false);
                }
            });
            // A running helper reads the choice itself and leaves.
            if (enabled) _start(Arguments);
        }

        /// <summary>Back to undecided once the account is gone, however that happened. The switch cannot be reached without one.</summary>
        public void Forget() => ReconcileAccount(null);

        public void ReconcileAccount(string accountId)
        {
            UpdateSettings(() =>
            {
                using (var settings = _root.OpenSubKey(SettingsKey, true))
                {
                    if (accountId != null)
                    {
                        if (settings?.GetValue(_name) == null) return;
                        var owner = settings.GetValue(_name + AccountSuffix) as string;
                        // Keep existing installations opted in, and preserve a new choice made before a slow poll.
                        var current = AccountKey(accountId);
                        if (owner == null) settings.SetValue(_name + AccountSuffix, current);
                        if (owner == null || owner == current) return;
                    }
                    settings?.DeleteValue(_name, false);
                    settings?.DeleteValue(_name + AccountSuffix, false);
                }
                using (var run = _root.OpenSubKey(RunKey, true)) run?.DeleteValue(RunPrefix + _name, false);
            });
        }

        private static string AccountKey(string id) => TargetInstanceSecurity.Route("PhoneWake.Account", id);

        /// <summary>Starts the helper again after an update, or when it was closed.</summary>
        public void EnsureStarted()
        {
            if (Enabled != true) return;
            try
            {
                UpdateSettings(() =>
                {
                    if (Enabled != true) return;
                    using (var run = _root.CreateSubKey(RunKey))
                        if (!string.Equals(run.GetValue(RunPrefix + _name) as string, SignInCommand, StringComparison.OrdinalIgnoreCase))
                            run.SetValue(RunPrefix + _name, SignInCommand);
                });
            }
            finally
            {
                if (Enabled == true && !IsRunning) _start(Arguments);
            }
        }

        // Other target processes can disable phone wake while this one repairs the sign-in command.
        private void UpdateSettings(Action update)
        {
            using (var gate = new Mutex(false, @"Global\" + HelperRoute + ".Settings", out _, TargetInstanceSecurity.MutexSecurity()))
            {
                try { if (!gate.WaitOne(TimeSpan.FromSeconds(3))) throw new IOException("Phone wake settings are busy."); }
                catch (AbandonedMutexException) { }
                try { update(); }
                finally { gate.ReleaseMutex(); }
            }
        }

        /// <summary>Held by the helper for its whole life. Waits for a helper that is just leaving; null if one stays.</summary>
        public IDisposable TryBecomeHelper(TimeSpan wait)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                var gate = TargetInstanceGate.TryAcquire(HelperRoute);
                if (gate != null)
                {
                    using (var settings = _root.CreateSubKey(SettingsKey))
                    using (var process = Process.GetCurrentProcess())
                        settings.SetValue(_name + ProcessSuffix, process.Id, RegistryValueKind.DWord);
                    return gate;
                }
                Thread.Sleep(200);
            } while (elapsed.Elapsed < wait);
            return null;
        }

        /// <summary>Signalled when this installation is about to change its files.</summary>
        public EventWaitHandle OpenStopSignal() => StopSignal(Path.GetDirectoryName(_applicationPath));

        /// <summary>Ends the helpers of an installation before its files change. True once none is left.</summary>
        internal static bool StopInstallation(string installationRoot, TimeSpan wait, RegistryKey root = null)
        {
            var prefix = InstallationKey(installationRoot) + ".";
            using (var settings = (root ?? Registry.CurrentUser).OpenSubKey(SettingsKey))
            {
                if (settings == null) return true;
                using (var stop = StopSignal(installationRoot))
                {
                    stop.Set();
                    var elapsed = Stopwatch.StartNew();
                    var stopped = true;
                    foreach (var name in settings.GetValueNames().Where(value =>
                        value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && value.EndsWith(ProcessSuffix, StringComparison.Ordinal)))
                    {
                        var channel = name.Substring(prefix.Length, name.Length - prefix.Length - ProcessSuffix.Length);
                        // A free gate means that the recorded process ended earlier; its number may be in use again.
                        using (var gate = TargetInstanceGate.TryAcquire(Route(channel, installationRoot)))
                            if (gate != null) continue;
                        try
                        {
                            using (var process = Process.GetProcessById((int)settings.GetValue(name)))
                                stopped &= process.WaitForExit((int)Math.Max(1, (wait - elapsed.Elapsed).TotalMilliseconds));
                        }
                        catch (ArgumentException) { }
                    }
                    return stopped;
                }
            }
        }

        internal static void ClearInstallation(string installationRoot, RegistryKey root = null)
        {
            var prefix = InstallationKey(installationRoot) + ".";
            root = root ?? Registry.CurrentUser;
            using (var settings = root.OpenSubKey(SettingsKey, true))
            using (var run = root.OpenSubKey(RunKey, true))
            {
                foreach (var name in (settings?.GetValueNames() ?? new string[0]).Where(value => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    settings.DeleteValue(name, false);
                foreach (var name in (run?.GetValueNames() ?? new string[0]).Where(value => value.StartsWith(RunPrefix + prefix, StringComparison.OrdinalIgnoreCase)))
                    run.DeleteValue(name, false);
            }
        }

        private string Arguments => Argument + " --channel " + _channelId;
        private string SignInCommand => WindowsCommandLineArgumentEscaper.Quote(_applicationPath, true) + " " + Arguments;

        private string HelperRoute => Route(_channelId, Path.GetDirectoryName(_applicationPath));

        private bool IsRunning
        {
            get { using (var gate = TargetInstanceGate.TryAcquire(HelperRoute)) return gate == null; }
        }

        private static string Route(string channelId, string installationRoot) =>
            TargetInstanceSecurity.Route("PhoneWake." + channelId, InstallationKey(installationRoot));

        private static EventWaitHandle StopSignal(string installationRoot) => new EventWaitHandle(false, EventResetMode.ManualReset,
            @"Global\" + TargetInstanceSecurity.Route("PhoneWakeStop", InstallationKey(installationRoot)));

        private static string InstallationKey(string installationRoot) =>
            AuthenticationCenter.AuthenticationHostStartup.KeyFor(installationRoot);

        private static string CurrentExecutable()
        {
            using (var process = Process.GetCurrentProcess()) return process.MainModule.FileName;
        }

        private void Start(string arguments)
        {
            using (Process.Start(new ProcessStartInfo { FileName = _applicationPath, Arguments = arguments, UseShellExecute = false })) { }
        }
    }
}
