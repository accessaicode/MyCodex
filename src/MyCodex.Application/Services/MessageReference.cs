using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MyCodex.Application.Services
{
    public static class MessageReference
    {
        private static readonly Regex Paths = new Regex(
            @"(?:(?<![a-z0-9_:/\\])file:///|(?<![\w:/\\])(?:[a-z]:[\\/]|\.{1,2}[\\/]|/(?!/)))[^\s<>""'“”‘’，。；！？、（）]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Suffix = new Regex(@"(?:#L\d+(?:C\d+)?(?:-L?\d+)?|:\d+(?::\d+)?|\(\d+,\d+\))$", RegexOptions.IgnoreCase);
        private static readonly Regex Drive = new Regex(@"^[A-Za-z]:[\\/]");
        private static readonly Regex Command = new Regex(
            @"^(?:git|gh|dotnet|adb|npm|pnpm|yarn|npx|pip3?|python3?|cargo|rustup|gradle|gradlew(?:\.bat)?|docker|kubectl|go|curl|make|cmake|node|winget|pwsh|powershell|ls|cd|dir|echo|cat|mkdir|Get-[A-Za-z]+|Set-[A-Za-z]+|Write-[A-Za-z]+)\s+\S",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Keep the preview and the executed command identical, including their visual order.
        public static bool CanReviewCommand(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var c in text)
            {
                if ((char.IsControl(c) && c != '\t' && c != '\r' && c != '\n') ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                    return false;
            }
            return true;
        }

        public static bool IsCommand(string text, string language)
        {
            if (!CanReviewCommand(text)) return false;
            if (string.IsNullOrEmpty(language))
                return text.IndexOfAny(new[] { '\n', '\r' }) < 0 && Command.IsMatch(text.Trim());
            switch (language.ToLowerInvariant())
            {
                case "powershell": case "pwsh": case "ps1": case "cmd": case "cmd.exe": case "bat":
                case "batch": case "bash": case "sh": case "shell": case "zsh": case "fish":
                    return true;
                default: return false;
            }
        }

        public static IEnumerable<(int Start, string Path)> FindPaths(string value)
        {
            foreach (Match match in Paths.Matches(value))
            {
                string path = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ']', '}');
                if (path.EndsWith(")", StringComparison.Ordinal) && path.Count(c => c == ')') > path.Count(c => c == '('))
                    path = path.Substring(0, path.Length - 1);
                yield return (match.Index, path);
            }
        }

        public static bool IsFile(string value, bool link = false)
        {
            if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) return false;
            value = Suffix.Replace(value, "");
            return Drive.IsMatch(value) || value.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("/", StringComparison.Ordinal) || value.StartsWith(@"\\", StringComparison.Ordinal)
                || Regex.IsMatch(value, @"^\.\.?[\\/]")
                || Regex.IsMatch(value, @"^[\w.-]+[\\/][^:<>""|?*\s]+\.\w+$")
                || link && value.IndexOf(':') < 0 && !value.StartsWith("#", StringComparison.Ordinal);
        }

        public static bool IsSelectedPath(string value)
        {
            return IsFile(value, true) && Regex.IsMatch(value, @"[\\/]|\.\w+$");
        }

        public static Uri ParseLocalFileUri(string value)
        {
            if (string.IsNullOrEmpty(value) || !value.StartsWith("file:///", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.IsFile || uri.IsUnc ||
                uri.Host.Length != 0 || uri.Query.Length != 0) return null;
            return uri;
        }

        public static string Resolve(string value, string workspace, bool unix)
        {
            if (!IsFile(value, true)) return null;
            string path = Suffix.Replace(value.Trim(), "");
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                var uri = ParseLocalFileUri(path);
                if (uri == null) return null;
                path = uri.LocalPath;
                if (unix && Regex.IsMatch(path, @"^/[a-zA-Z]:/")) return null;
            }
            else if (!Drive.IsMatch(path) && path.IndexOf('%') >= 0)
            {
                path = Uri.UnescapeDataString(path);
            }

            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0 ||
                path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return null;
            if (unix)
            {
                if (path.Contains("\\") || Drive.IsMatch(path)) return null;
                if (!path.StartsWith("/", StringComparison.Ordinal))
                {
                    if (string.IsNullOrEmpty(workspace) || workspace[0] != '/' || path.Contains(":")) return null;
                    path = workspace.TrimEnd('/') + "/" + path;
                }
                return path;
            }

            // A selected fragment may contain quotes or markup. Validate before Path.Combine.
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '*', '?' }) >= 0)
                return null;
            if (!Drive.IsMatch(path))
            {
                if (path[0] == '/' || path[0] == '\\' || path.Contains(":") ||
                    string.IsNullOrEmpty(workspace) || !Drive.IsMatch(workspace)) return null;
                path = Path.Combine(workspace, path);
            }
            if (path.IndexOf(':', 2) >= 0) return null;
            try { return Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return null;
            }
        }
    }
}
