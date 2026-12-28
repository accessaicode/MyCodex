using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using MyCodex.Application.DTOs;

namespace MyCodex.Infrastructure.BrowserUse
{
    internal sealed class BrowserExtensionBridgeInspector
    {
        private const string HostName = "com.openai.codexextension";
        private readonly string _root;
        private readonly Func<string, string> _readRegistry;
        private readonly BrowserExtensionHostBundle.Pin _pin;

        internal BrowserExtensionBridgeInspector(string localAppData, Func<string, string> readRegistry,
            BrowserExtensionHostBundle.Pin pin)
        {
            _root = Path.GetFullPath(Path.Combine(localAppData, "MyCodex", "browser-host"));
            _readRegistry = readRegistry;
            _pin = pin;
        }

        internal Result Read(BrowserExtensionBrowser browser)
        {
            var result = new Result();
            try
            {
                result.ManifestPath = FindManifest(browser);
                if (result.ManifestPath == null) return result;
                result.State = BrowserExtensionBridgeState.Invalid;
                if (!Path.IsPathRooted(result.ManifestPath)) return result;
                var revision = ManagedRevision(result.ManifestPath);
                result.Source = revision.HasValue ? BrowserExtensionBridgeSource.MyCodex : BrowserExtensionBridgeSource.OtherApplication;
                // Older clients must not repair a newer generation with their older payload.
                var newer = revision > Revision(_pin.bundleId);
                if (!File.Exists(result.ManifestPath))
                {
                    if (newer) result.State = BrowserExtensionBridgeState.Unknown;
                    return result;
                }
                var manifest = WindowsBrowserExtensionSetupService.ReadJson(result.ManifestPath, 64 * 1024);
                manifest.TryGetValue("name", out var name);
                manifest.TryGetValue("type", out var type);
                manifest.TryGetValue("path", out var executable);
                manifest.TryGetValue("allowed_origins", out var origins);
                result.ExecutablePath = executable as string;
                if (!Equals(name, HostName) || !Equals(type, "stdio") || string.IsNullOrEmpty(result.ExecutablePath) ||
                    !Path.IsPathRooted(result.ExecutablePath) || !File.Exists(result.ExecutablePath) || !(origins is IList allowed) ||
                    !WindowsBrowserExtensionSetupService.ExtensionIds.All(id => allowed.Cast<object>().Contains("chrome-extension://" + id + "/")))
                {
                    if (newer) result.State = BrowserExtensionBridgeState.Unknown;
                    return result;
                }
                result.State = BrowserExtensionBridgeState.Registered;
                if (!revision.HasValue) return result;
                BrowserExtensionHostBundle.RejectLinkedAncestors(result.ManifestPath);
                var expected = Path.Combine(Path.GetDirectoryName(result.ManifestPath), "extension-host.exe");
                if (!string.Equals(Path.GetFullPath(result.ExecutablePath), expected, StringComparison.OrdinalIgnoreCase))
                {
                    result.Source = BrowserExtensionBridgeSource.OtherApplication;
                    return result;
                }
                BrowserExtensionHostBundle.RejectLinkedAncestors(result.ExecutablePath);
                if (newer)
                {
                    result.State = BrowserExtensionBridgeState.NewerVersion;
                    return result;
                }
                try { BrowserExtensionHostBundle.VerifyFile(result.ExecutablePath, _pin.sha256); }
                catch (InvalidDataException) { result.State = BrowserExtensionBridgeState.UpdateAvailable; }
                return result;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SecurityException ||
                error is ArgumentException || error is InvalidOperationException || error is NotSupportedException)
            {
                result.State = BrowserExtensionBridgeState.Unknown;
                return result;
            }
        }

        private string FindManifest(BrowserExtensionBrowser browser)
        {
            var vendors = browser == BrowserExtensionBrowser.Edge ? new[] { "Microsoft\\Edge", "Google\\Chrome" } : new[] { "Google\\Chrome" };
            foreach (var vendor in vendors)
                foreach (var hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
                {
                    var path = _readRegistry(hive + "\\Software\\" + vendor + "\\NativeMessagingHosts\\" + HostName);
                    if (path != null) return path;
                }
            return null;
        }

        private int? ManagedRevision(string manifest)
        {
            var path = Path.GetFullPath(manifest);
            if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
            var parts = path.Substring(_root.Length + 1).Split(Path.DirectorySeparatorChar);
            if (parts.Length != 3 || !Regex.IsMatch(parts[1], "^[0-9a-fA-F]{32}$", RegexOptions.CultureInvariant) ||
                !string.Equals(parts[2], HostName + ".json", StringComparison.OrdinalIgnoreCase)) return null;
            return Revision(parts[0]);
        }

        private static int? Revision(string id)
        {
            return Regex.IsMatch(id ?? "", "^h[0-9]+$", RegexOptions.CultureInvariant) &&
                int.TryParse(id.Substring(1), out var value) ? value : (int?)null;
        }

        internal sealed class Result
        {
            internal BrowserExtensionBridgeState State;
            internal BrowserExtensionBridgeSource Source;
            internal string ManifestPath;
            internal string ExecutablePath;

            internal bool Matches(Result other)
            {
                return other != null && State == other.State && Source == other.Source &&
                    string.Equals(ManifestPath, other.ManifestPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(ExecutablePath, other.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
