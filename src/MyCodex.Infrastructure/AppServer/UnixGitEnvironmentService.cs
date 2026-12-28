using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Helpers;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    /// <summary>
    /// Reads and edits the global Git setup of a WSL distribution or a Remote Unix SSH host. All probes run in
    /// one command: each start of wsl.exe or ssh costs far more than the probe itself.
    /// </summary>
    internal sealed class UnixGitEnvironmentService
    {
        private const string ReadStatusScript =
            "set +e\n" +
            "encode_output() {\n" +
            "  if command -v perl >/dev/null 2>&1; then perl -MMIME::Base64=encode_base64 -e 'local $/; print encode_base64(<STDIN>, \"\")'\n" +
            "  else base64 | tr -d '\\n'; fi\n" +
            "}\n" +
            "emit_probe() {\n" +
            "  key=$1\n" +
            "  shift\n" +
            "  output=$(\"$@\" 2>&1)\n" +
            "  code=$?\n" +
            "  encoded=$(printf '%s' \"$output\" | encode_output)\n" +
            "  printf '%s\\t%s\\t%s\\n' \"$key\" \"$code\" \"$encoded\"\n" +
            "}\n" +
            "emit_shell_probe() {\n" +
            "  key=$1\n" +
            "  command_text=$2\n" +
            "  output=$(sh -c \"$command_text\" 2>&1)\n" +
            "  code=$?\n" +
            "  encoded=$(printf '%s' \"$output\" | encode_output)\n" +
            "  printf '%s\\t%s\\t%s\\n' \"$key\" \"$code\" \"$encoded\"\n" +
            "}\n" +
            "emit_probe git-version git --version\n" +
            "emit_probe git-path command -v git\n" +
            "emit_probe user-name git config --global --get user.name\n" +
            "emit_probe user-email git config --global --get user.email\n" +
            "emit_probe credential-helper git config --global --get credential.helper\n" +
            "emit_probe gcm git credential-manager --version\n" +
            "emit_probe gcm-legacy git-credential-manager --version\n" +
            "emit_shell_probe ssh-keys 'for f in \"$HOME\"/.ssh/*.pub; do [ -e \"$f\" ] || continue; basename \"$f\"; done'\n" +
            "emit_probe github-ssh ssh -o BatchMode=yes -o ConnectTimeout=5 -T git@github.com";

        private const string SetGlobalConfigScript =
            "set -u\n" +
            "key=${1:-}\n" +
            "value=${2:-}\n" +
            "if [ -z \"$key\" ] || [ -z \"$value\" ]; then exit 64; fi\n" +
            "git config --global \"$key\" \"$value\"";

        private readonly UnixCancellableCommandInvoker _execute;
        private readonly string _operationPrefix;
        private readonly int _readTimeoutMilliseconds;

        internal UnixGitEnvironmentService(UnixCancellableCommandInvoker execute, string operationPrefix, int readTimeoutMilliseconds)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _operationPrefix = operationPrefix;
            _readTimeoutMilliseconds = readTimeoutMilliseconds;
        }

        internal async Task SetGlobalConfigAsync(string key, string value, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(SharedLocalization.Text("GitEnvironmentService.Error.ValueRequired", "Value cannot be empty."));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var result = await _execute(
                SetGlobalConfigScript,
                _operationPrefix + "-git-config",
                10000,
                cancellationToken,
                key,
                value.Trim()).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(GetBestOutput(result));
            }
        }

        internal async Task<GitEnvironmentSnapshot> ReadStatusAsync(string runtimeName, CancellationToken cancellationToken)
        {
            var details = new StringBuilder();
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _execute(
                ReadStatusScript,
                _operationPrefix + "-git-env",
                _readTimeoutMilliseconds,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var probes = ParseProbeOutput(result == null ? null : result.StandardOutput);
            AppendDetails(details, "git --version", GetProbe(probes, "git-version"));
            AppendDetails(details, "command -v git", GetProbe(probes, "git-path"));
            AppendDetails(details, "git config --global --get user.name", GetProbe(probes, "user-name"));
            AppendDetails(details, "git config --global --get user.email", GetProbe(probes, "user-email"));
            AppendDetails(details, "git config --global --get credential.helper", GetProbe(probes, "credential-helper"));
            AppendDetails(details, "git credential-manager --version", GetProbe(probes, "gcm"));
            AppendDetails(details, "git-credential-manager --version", GetProbe(probes, "gcm-legacy"));
            AppendDetails(details, "find ~/.ssh/*.pub", GetProbe(probes, "ssh-keys"));
            AppendDetails(details, "ssh -T git@github.com", GetProbe(probes, "github-ssh"));

            return UnixGitEnvironmentText.BuildSnapshot(
                runtimeName,
                GetBestOutput(GetProbe(probes, "git-version")),
                GetBestOutput(GetProbe(probes, "git-path")),
                GetBestOutput(GetProbe(probes, "user-name")),
                GetBestOutput(GetProbe(probes, "user-email")),
                GetBestOutput(GetProbe(probes, "credential-helper")),
                TextValueHelper.FirstNonEmptyTrimmed(GetBestOutput(GetProbe(probes, "gcm")), GetBestOutput(GetProbe(probes, "gcm-legacy"))),
                GetBestOutput(GetProbe(probes, "ssh-keys")),
                GetBestOutput(GetProbe(probes, "github-ssh")),
                details);
        }

        private static Dictionary<string, UnixCommandResult> ParseProbeOutput(string output)
        {
            var result = new Dictionary<string, UnixCommandResult>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(output))
            {
                return result;
            }

            var lines = output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var parts = line.Split(new[] { '\t' }, 3);
                if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[0]))
                {
                    continue;
                }

                int exitCode;
                if (!int.TryParse(parts[1], out exitCode))
                {
                    exitCode = 1;
                }

                result[parts[0]] = new UnixCommandResult
                {
                    ExitCode = exitCode,
                    StandardOutput = UnixFileSystemBridgeParsers.DecodeBase64Field(parts[2]),
                    StandardError = string.Empty
                };
            }

            return result;
        }

        private static UnixCommandResult GetProbe(IDictionary<string, UnixCommandResult> probes, string key)
        {
            UnixCommandResult result;
            return probes != null && probes.TryGetValue(key, out result)
                ? result
                : new UnixCommandResult { ExitCode = 1 };
        }

        private static void AppendDetails(StringBuilder details, string title, UnixCommandResult result)
        {
            UnixGitEnvironmentText.AppendDetails(details, title, result.ExitCode, result.StandardOutput, result.StandardError);
        }

        private static string GetBestOutput(UnixCommandResult result)
        {
            return result == null ? string.Empty : UnixGitEnvironmentText.GetBestOutput(result.StandardOutput, result.StandardError);
        }
    }
}
