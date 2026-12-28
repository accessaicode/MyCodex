using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MyCodex.Infrastructure.Instances;
using MyCodexInstaller;

namespace MyCodex.Infrastructure.Updates
{
    // Only Setup's extracted client uses this entry point. No UI or user configuration is loaded.
    public static class InstallerMaintenance
    {
        public const int ProtocolVersion = 2;

        public static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 2;
            if (args == null || args.Length == 0 || args[0] != "--installer-maintenance") return false;
            if (args.Length != 3) return true;
            try
            {
                var temp = AppDomain.CurrentDomain.BaseDirectory;
                var root = Path.GetFullPath(args[2]).TrimEnd('\\');
                if (!File.Exists(Path.Combine(temp, "payload.sha256")) || root.Length <= 3 ||
                    !Path.IsPathRooted(args[2]) || temp.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                    return true;
                InstallationPayload.CheckPath(root);
                var gateName = @"Global\" + TargetInstanceCoordinator.UpdateGateRoute(root);
                if (args[1] == "mutex")
                {
                    File.WriteAllText(Path.Combine(temp, "installation-mutex.txt"), gateName, Encoding.ASCII);
                    exitCode = 0;
                    return true;
                }
                using (var gate = Mutex.OpenExisting(gateName))
                {
                    if (gate.WaitOne(0)) { gate.ReleaseMutex(); return true; }
                    if (args[1] == "initial" || args[1] == "drain" || args[1] == "final")
                        exitCode = CheckImages(root, args[1], Path.Combine(temp, "resource-users.txt"));
                    else
                        exitCode = new InstallationPayload(root, temp).Run(args[1]);
                }
            }
            catch (Exception error)
            {
                // Never include arbitrary paths, arguments or request bodies in the Setup log.
                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "installer-error.txt"),
                        error.GetType().Name + " / " + error.HResult.ToString("X8"), Encoding.ASCII);
                }
                catch { }
            }
            return true;
        }

        private static int CheckImages(string root, string phase, string report)
        {
            var temp = AppDomain.CurrentDomain.BaseDirectory;
            var payload = new InstallationPayload(root, temp);
            var result = payload.CheckBeforeClosing(out var keepNewerCodex);
            if (result != 0) return result;
            if (keepNewerCodex && phase == "final")
                keepNewerCodex = File.ReadLines(Path.Combine(temp, "components.txt")).Contains(InstallationPayload.KeepNewerCodex);

            var watch = Stopwatch.StartNew();
            while (true)
            {
                var busy = ImageLock.FindLocked(root, phase == "final", phase == "drain", keepNewerCodex)
                    .Take(20).ToArray();
                if (busy.Length == 0) return 0;
                if (phase != "drain" || watch.Elapsed.TotalSeconds >= 5)
                {
                    File.WriteAllLines(report, busy.Select(path => "in_use path=" +
                        path.Substring(0, Math.Min(path.Length, 240)).Replace('\r', '?').Replace('\n', '?').Replace('\t', '?')),
                        new UTF8Encoding(true));
                    return 1;
                }
                Thread.Sleep(250);
            }
        }
    }
}
