using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using MyCodex.Application.Services;

namespace MyCodex.Infrastructure
{
    public static class WindowsMessageFileLocator
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr ILCreateFromPathW(string path);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr children, uint flags);

        public static bool Reveal(string path)
        {
            if (!WorkspacePathUtilities.LooksLikeWindowsDriveAbsolutePath(path) ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOf(':', 2) >= 0) return false;
            var drive = new DriveInfo(path.Substring(0, 1));
            if (drive.DriveType == DriveType.Network) return false;
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = false
                });
                return true;
            }
            if (!File.Exists(path)) return false;
            // With no child array the absolute item is selected in its parent. Never launch the linked file.
            var item = ILCreateFromPathW(path);
            if (item == IntPtr.Zero) return false;
            try { return SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0; }
            finally { Marshal.FreeCoTaskMem(item); }
        }
    }
}
