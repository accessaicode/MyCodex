using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;

namespace MyCodex.Infrastructure.AuthenticationCenter
{
    internal sealed class RemoteAuthenticationHost : UnixAuthenticationHost
    {
        private const string RemoteManifestScript =
            "set -eu\n" +
            "[ -n \"${HOME:-}\" ] || exit 12\n" +
            "host=\"$HOME/.local/share/MyCodex/auth-core/bin/mycodex-auth-host\"\n" +
            "[ -x \"$host\" ] || exit 11\n" +
            "uname -s\n" +
            "uname -m\n" +
            "if command -v sha256sum >/dev/null 2>&1; then sha256sum \"$host\" | cut -c1-64; " +
            "else shasum -a 256 \"$host\" | cut -c1-64; fi\n" +
            "cat \"$HOME/.local/share/MyCodex/auth-core/bin/mycodex-auth-host.manifest.json\"";
        internal const string StartScript =
            "set -eu\n" +
            "ready_file=$(mktemp)\nerror_file=$(mktemp)\n" +
            "trap 'rm -f \"$ready_file\" \"$error_file\"' EXIT\n" +
            "nohup \"$1\" serve --data-dir \"$2\" --codex-home \"$3\" " +
            "</dev/null >\"$ready_file\" 2>\"$error_file\" &\n" +
            "pid=$!\ni=0\n" +
            "while [ \"$i\" -lt 120 ]; do\n" +
            "  if IFS= read -r ready < \"$ready_file\"; then printf '%s\\n' \"$ready\"; exit 0; fi\n" +
            "  if ! kill -0 \"$pid\" 2>/dev/null; then\n" +
            "    if grep -q 'backend_already_running' \"$error_file\"; then " +
            "printf '{\"event\":\"already_running\"}\\n'; exit 0; fi\n" +
            "    cat \"$error_file\" >&2; exit 1\n" +
            "  fi\n" +
            "  i=$((i+1)); sleep 0.25\n" +
            "done\necho '{\"error\":\"host_start_failed\"}' >&2\nexit 1";
        private const string RpcScript =
            "set -eu\nexec \"$1\" rpc --data-dir \"$2\" --codex-home \"$3\"";

        private readonly RemoteMacSshConfigSnapshot _config;
        private readonly IRemoteSshCommandExecutor _executor;
        private readonly UnixCancellableCommandInvoker _execute;

        internal RemoteAuthenticationHost(RemoteMacSshConfigSnapshot config, IRemoteSshCommandExecutor executor = null)
        {
            _config = config ?? new RemoteMacSshConfigSnapshot();
            _executor = executor ?? new RemoteSshCommandExecutor();
            _execute = UnixCommandInvokers.ForRemoteCancellable(_config, _executor);
        }

        protected override string MissingBackendCode
        {
            get { return "remote_backend_missing"; }
        }

        protected override int CommandTimeoutMilliseconds
        {
            get { return 30000; }
        }

        protected override string ManifestScript
        {
            get { return RemoteManifestScript; }
        }

        internal override Task<bool> HasPendingMigrationAsync()
        {
            return AuthenticationMigrationJournal.IsPendingRemoteAsync(_config, _executor);
        }

        protected override Task<UnixCommandResult> ExecuteAsync(string script, string operationName,
            int timeoutMilliseconds, CancellationToken cancellationToken, params string[] arguments)
        {
            return _execute(script, operationName, timeoutMilliseconds, cancellationToken, arguments);
        }

        protected override InstalledManifest ReadManifest(string output)
        {
            var lines = output.Split(new[] { '\n' }, 4);
            if (lines.Length != 4) throw new AuthenticationCenterException("backend_manifest_invalid");
            var system = lines[0].Trim();
            var architecture = lines[1].Trim();
            return new InstalledManifest(lines[3], lines[2].Trim(), TargetTriple(system, architecture),
                () => AuthenticationHostRelease.ForTarget(system, architecture));
        }

        protected override Task<AuthenticationHostRelease.Archive> ProbeAsync(CancellationToken cancellationToken)
        {
            return AuthenticationHostDeployment.ProbeRemoteAsync(_config, _executor, cancellationToken);
        }

        protected override Task InstallAsync(AuthenticationHostRelease.Archive release, bool update,
            CancellationToken cancellationToken, string verifiedBase64 = null)
        {
            return AuthenticationHostDeployment.InstallRemoteAsync(_config, _executor, release, update ? Artifact.ExecutableHash : null, cancellationToken, verifiedBase64);
        }

        protected override Task FinalizeAsync(AuthenticationHostRelease.Archive release, bool rollback,
            CancellationToken cancellationToken)
        {
            return AuthenticationHostDeployment.FinalizeRemoteAsync(_config, _executor, release, rollback, cancellationToken);
        }

        internal static string TargetTriple(string system, string architecture)
        {
            if (system == "Linux" && architecture == "x86_64") return "x86_64-unknown-linux-gnu";
            if (system == "Linux" && (architecture == "aarch64" || architecture == "arm64")) return "aarch64-unknown-linux-gnu";
            if (system == "Darwin" && architecture == "x86_64") return "x86_64-apple-darwin";
            if (system == "Darwin" && (architecture == "aarch64" || architecture == "arm64")) return "aarch64-apple-darwin";
            throw new AuthenticationCenterException("unsupported_platform");
        }

        protected override async Task StartAsync(CancellationToken cancellationToken)
        {
            var result = await _executor.ExecuteAsync(_config, StartScript,
                "mycodex-auth-start", 45000, cancellationToken,
                Executable, DataDirectory, CodexHome).ConfigureAwait(false);
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1048576 };
            if (result.ExitCode != 0)
            {
                throw new AuthenticationCenterException(LocalAuthenticationHost.ReadErrorCode(serializer, result.StandardError));
            }
            var ready = serializer.DeserializeObject(result.StandardOutput) as IDictionary<string, object>;
            if (ready == null || !ready.TryGetValue("event", out var name))
            {
                throw new AuthenticationCenterException("protocol_mismatch");
            }
            if (Equals(name, "already_running")) return;
            if (!Equals(name, "ready")) throw new AuthenticationCenterException("protocol_mismatch");
            ValidateReady(ready);
        }

        protected override async Task<UnixCommandResult> RunRpcAsync(string input, CancellationToken cancellationToken)
        {
            var result = await _executor.ExecuteWithInputAsync(_config, RpcScript,
                "mycodex-auth-rpc", 110000, cancellationToken, input,
                Executable, DataDirectory, CodexHome).ConfigureAwait(false);
            return new UnixCommandResult { ExitCode = result.ExitCode, StandardOutput = result.StandardOutput, StandardError = result.StandardError };
        }
    }
}
