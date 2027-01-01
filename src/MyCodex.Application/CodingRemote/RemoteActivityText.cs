using System;
using System.Text;
using System.Text.RegularExpressions;

namespace MyCodex.Application.CodingRemote
{
    // Redact whole lines before shortening them or splitting them into phone-sized pages.
    internal static class RemoteActivityText
    {
        private static readonly Regex Escape = new Regex(@"\x1b\[[0-?]*[ -/]*[@-~]|[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        private static readonly Regex Sensitive = new Regex(
            @"(?:authorization|proxy-authorization|cookie|set-cookie|(?:api|access|private|secret)[_-]?key|password|passwd|pwd|secret|token|credential|connectionstring)\b[""']?\s*(?:[:=]|\s)|" +
            @"(?:--?(?:p|u|user|pass|token|key)(?:\s+|=)|(?<!\S)-u\S+:\S|(?:bearer|basic|sshpass)\s+)|://[^\s/]+@|(?:sk-|gh[pousr]_|github_pat_|xox[baprs]-)[a-z0-9_-]{8,}|\bAKIA[A-Z0-9]{16}\b|eyJ[A-Z0-9_-]+\.[A-Z0-9_-]+\.",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

        internal static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            try
            {
                var result = new StringBuilder();
                var inKey = false;
                foreach (var line in Escape.Replace(text, "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    if (line.Contains("-----BEGIN ") && line.Contains("PRIVATE KEY")) inKey = true;
                    result.Append(inKey || Sensitive.IsMatch(line) ? "[REDACTED]" : line).Append('\n');
                    if (line.Contains("-----END ") && line.Contains("PRIVATE KEY")) inKey = false;
                }
                return result.ToString(0, result.Length - 1);
            }
            catch (RegexMatchTimeoutException) { return "[REDACTED]"; }
        }

        internal static string Limit(string value, int length)
        {
            if (string.IsNullOrEmpty(value) || length <= 0) return string.Empty;
            var end = Math.Min(length, value.Length);
            if (char.IsHighSurrogate(value[end - 1])) end--;
            return value.Substring(0, end);
        }
    }
}
