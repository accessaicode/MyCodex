using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Also loaded by the PowerShell 5.1 uninstall and legacy cleanup helpers.
namespace MyCodexInstaller
{
    public static class ImageLock
    {
        public static bool Blocks(string relative, bool includeManaged, bool allowLegacyNode)
        {
            if (includeManaged) return true;
            relative = relative.Replace('/', '\\').TrimStart('\\');
            var name = Path.GetFileName(relative);
            var comparison = StringComparison.OrdinalIgnoreCase;
            if (relative.StartsWith("runtime\\", comparison) &&
                (name.Equals("mycodex-auth-host.exe", comparison) || name.Equals("mycodex-relay.exe", comparison))) return false;
            if (relative.Equals(@"relay\mycodex-relay.exe", comparison)) return false;
            return !(allowLegacyNode && name.Equals("node.exe", comparison) && relative.StartsWith(@"runtime\node\", comparison));
        }

        public static bool IsLocked(string path)
        {
            return RetryBusy(new[] { path }).Count != 0;
        }

        public static string[] FindLocked(string root)
        {
            return FindLocked(root, true, false);
        }

        public static string[] FindLocked(string root, bool includeManaged, bool allowLegacyNode, bool keepNewerCodex = false)
        {
            var preserved = keepNewerCodex ? Path.Combine(root, @"runtime\codex") : null;
            var files = new List<string>();
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                try
                {
                    foreach (var entry in new DirectoryInfo(directory).GetFileSystemInfos())
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (string.Equals(entry.FullName, preserved, StringComparison.OrdinalIgnoreCase)) continue;
                        if ((entry.Attributes & FileAttributes.Directory) != 0) pending.Push(entry.FullName);
                        else if (entry.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                            entry.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                            entry.Extension.Equals(".node", StringComparison.OrdinalIgnoreCase))
                        {
                            if (Blocks(entry.FullName.Substring(root.Length), includeManaged, allowLegacyNode))
                                files.Add(entry.FullName);
                        }
                    }
                }
                catch (DirectoryNotFoundException) { }
            }

            var result = RetryBusy(files).ConvertAll(file => file.Substring(root.Length).TrimStart('\\'));
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result.ToArray();
        }

        // All candidates share the same two grace periods for transient scanner locks.
        private static List<string> RetryBusy(IEnumerable<string> files)
        {
            var busy = new List<string>();
            foreach (var file in files) if (Probe(file)) busy.Add(file);
            for (var attempt = 0; attempt < 2 && busy.Count > 0; attempt++)
            {
                Thread.Sleep(200);
                busy.RemoveAll(file => !Probe(file));
            }
            return busy;
        }

        private static bool Probe(string file)
        {
            try
            {
                try
                {
                    using (File.Open(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                        return false;
                }
                catch (UnauthorizedAccessException)
                {
                    // Read-only attributes and ACLs also deny write probes on idle images.
                    using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                    return HasRegisteredUsers(file);
                }
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException error)
            {
                var code = error.HResult & 0xffff;
                if (code == 32 || code == 33) return true;
                throw;
            }
        }

        private static bool HasRegisteredUsers(string file)
        {
            uint session;
            if (RmStartSession(out session, 0, new StringBuilder(33)) != 0)
                throw new IOException("Cannot start Restart Manager.");
            try
            {
                if (RmRegisterResources(session, 1, new[] { file }, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0)
                    throw new IOException("Cannot register image.");
                uint needed, count = 0, reasons = 0;
                int status = RmGetList(session, out needed, ref count, IntPtr.Zero, ref reasons);
                if (status != 0 && status != 234) throw new IOException("Cannot inspect image.");
                return needed != 0 || status == 234 || reasons != 0;
            }
            finally { RmEndSession(session); }
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RmStartSession(out uint session, uint flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int RmRegisterResources(uint session, uint count, string[] paths, uint apps,
            IntPtr processes, uint services, IntPtr names);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint session, out uint needed, ref uint count, IntPtr results, ref uint reasons);
        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint session);
    }
}
