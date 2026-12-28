using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using MyCodex.Application.DTOs;

namespace MyCodex.Infrastructure.BrowserUse
{
    internal static class BrowserExtensionHostProcessInspector
    {
        internal static bool? NeedsRestart(BrowserExtensionBrowser browser, string registeredExecutable)
        {
            try
            {
                var entries = new List<Entry>();
                using (var query = new ManagementObjectSearcher("root\\cimv2",
                    "SELECT ProcessId, ParentProcessId, CreationDate, Name, ExecutablePath FROM Win32_Process WHERE " +
                    "Name='extension-host.exe' OR Name='cmd.exe' OR Name='chrome.exe' OR Name='msedge.exe'"))
                {
                    query.Options.Timeout = TimeSpan.FromSeconds(2);
                    using (var results = query.Get())
                        foreach (ManagementBaseObject value in results)
                            using (value)
                                entries.Add(new Entry
                                {
                                    Id = Convert.ToInt32(value["ProcessId"]), ParentId = Convert.ToInt32(value["ParentProcessId"]),
                                    Name = value["Name"] as string, Path = value["ExecutablePath"] as string,
                                    Started = value["CreationDate"] is string created ? ManagementDateTimeConverter.ToDateTime(created).ToUniversalTime() : DateTime.MinValue
                                });
                }
                return NeedsRestart(browser, registeredExecutable, entries);
            }
            catch (Exception error) when (error is ManagementException || error is COMException || error is UnauthorizedAccessException ||
                error is SecurityException || error is InvalidOperationException || error is ArgumentException || error is IOException)
            { return null; }
        }

        internal static bool? NeedsRestart(BrowserExtensionBrowser browser, string registeredExecutable, IReadOnlyList<Entry> entries)
        {
            var processes = entries.ToDictionary(entry => entry.Id);
            var browserName = browser == BrowserExtensionBrowser.Edge ? "msedge.exe" : "chrome.exe";
            var uncertain = false;
            foreach (var host in entries.Where(entry => string.Equals(entry.Name, "extension-host.exe", StringComparison.OrdinalIgnoreCase)))
            {
                var ancestor = host;
                var visited = new HashSet<int>();
                while (visited.Add(ancestor.Id))
                {
                    if (string.Equals(ancestor.Name, browserName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrWhiteSpace(host.Path)) uncertain = true;
                        else if (!string.Equals(Path.GetFullPath(host.Path), Path.GetFullPath(registeredExecutable), StringComparison.OrdinalIgnoreCase)) return true;
                        break;
                    }
                    if (string.Equals(ancestor.Name, "chrome.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ancestor.Name, "msedge.exe", StringComparison.OrdinalIgnoreCase)) break;
                    if (!processes.TryGetValue(ancestor.ParentId, out var parent) || parent.Started == DateTime.MinValue ||
                        parent.Started > ancestor.Started) { uncertain = true; break; }
                    ancestor = parent;
                }
            }
            return uncertain ? (bool?)null : false;
        }

        internal sealed class Entry
        {
            internal int Id, ParentId;
            internal string Name, Path;
            internal DateTime Started;
        }
    }
}
