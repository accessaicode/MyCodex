using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.Processes;

namespace MyCodex.Infrastructure.AuthenticationCenter
{
    internal sealed class WslAuthenticationHost : UnixAuthenticationHost
    {
        private const string WslManifestScript =
            "set -eu\n" +
            "[ -n \"${HOME:-}\" ] || exit 12\n" +
            "host=\"$HOME/.local/share/MyCodex/auth-core/bin/mycodex-auth-host\"\n" +
            "[ -x \"$host\" ] || exit 11\n" +
            "uname -m\n" +
            "sha256sum \"$host\" | cut -c1-64\n" +
            "cat \"$HOME/.local/share/MyCodex/auth-core/bin/mycodex-auth-host.manifest.json\"";

        private readonly WslAppServerConfigSnapshot _config;
        private readonly IWslCommandExecutor _executor;
        private readonly UnixCancellableCommandInvoker _execute;

        internal WslAuthenticationHost(WslAppServerConfigSnapshot config, IWslCommandExecutor executor = null)
        {
            _config = config ?? new WslAppServerConfigSnapshot();
            _executor = executor ?? new WslCommandExecutor();
            _execute = UnixCommandInvokers.ForWslCancellable(_config, _executor);
        }

        protected override string MissingBackendCode
        {
            get { return "wsl_backend_missing"; }
        }

        protected override int CommandTimeoutMilliseconds
        {
            get { return 20000; }
        }

        protected override string ManifestScript
        {
            get { return WslManifestScript; }
        }

        internal override Task<bool> HasPendingMigrationAsync()
        {
            return AuthenticationMigrationJournal.IsPendingWslAsync(_config, _executor);
        }

        protected override Task<UnixCommandResult> ExecuteAsync(string script, string operationName,
            int timeoutMilliseconds, CancellationToken cancellationToken, params string[] arguments)
        {
            return _execute(script, operationName, timeoutMilliseconds, cancellationToken, arguments);
        }

        protected override InstalledManifest ReadManifest(string output)
        {
            var lines = output.Split(new[] { '\n' }, 3);
            if (lines.Length != 3) throw new AuthenticationCenterException("backend_manifest_invalid");
            var releaseArchive = AuthenticationHostRelease.ForTarget("Linux", lines[0].Trim());
            return new InstalledManifest(lines[2], lines[1].Trim(), releaseArchive.Target, () => releaseArchive);
        }

        protected override Task<AuthenticationHostRelease.Archive> ProbeAsync(CancellationToken cancellationToken)
        {
            return AuthenticationHostDeployment.ProbeWslAsync(_config, _executor, cancellationToken);
        }

        protected override Task InstallAsync(AuthenticationHostRelease.Archive release, bool update,
            CancellationToken cancellationToken, string verifiedBase64 = null)
        {
            return AuthenticationHostDeployment.InstallWslAsync(_config, release, update ? Artifact.ExecutableHash : null, cancellationToken, verifiedBase64);
        }

        protected override Task FinalizeAsync(AuthenticationHostRelease.Archive release, bool rollback,
            CancellationToken cancellationToken)
        {
            return AuthenticationHostDeployment.FinalizeWslAsync(_config, _executor, release, rollback, cancellationToken);
        }

        private ProcessStartInfo BuildStartInfo(string command)
        {
            return new ProcessStartInfo
            {
                FileName = "wsl.exe",
                Arguments = WslCommandLine.BuildHeadlessExecArguments(_config.DistributionName, Executable,
                    command, "--data-dir", DataDirectory, "--codex-home", CodexHome),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
        }

        protected override async Task StartAsync(CancellationToken cancellationToken)
        {
            using (var process = new Process { StartInfo = BuildStartInfo("serve") })
            {
                process.Start();
                process.StandardInput.Close();
                var lineTask = process.StandardOutput.ReadLineAsync();
                var timeout = Task.Delay(30000, cancellationToken);
                if (await Task.WhenAny(lineTask, timeout).ConfigureAwait(false) != lineTask)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new AuthenticationCenterException("host_start_failed");
                }
                var line = await lineTask.ConfigureAwait(false);
                var serializer = new JavaScriptSerializer { MaxJsonLength = 1048576 };
                if (line == null)
                {
                    var code = LocalAuthenticationHost.ReadErrorCode(serializer,
                        await process.StandardError.ReadToEndAsync().ConfigureAwait(false));
                    if (code == "backend_already_running") return;
                    throw new AuthenticationCenterException(code);
                }
                var ready = serializer.DeserializeObject(line) as IDictionary<string, object>;
                if (ready == null || !ready.TryGetValue("event", out var name) || !Equals(name, "ready"))
                {
                    throw new AuthenticationCenterException("protocol_mismatch");
                }
                ValidateReady(ready);
            }
        }

        protected override async Task<UnixCommandResult> RunRpcAsync(string input, CancellationToken cancellationToken)
        {
            var result = await Task.Run(() => ProcessExecutionRunner.Run(new ProcessExecutionRequest
            {
                StartInfo = BuildStartInfo("rpc"),
                StandardInput = input,
                CancellationToken = cancellationToken,
                TimeoutMilliseconds = 100000,
                TimeoutMessage = "backend_unavailable"
            }), cancellationToken).ConfigureAwait(false);
            return new UnixCommandResult { ExitCode = result.ExitCode, StandardOutput = result.StandardOutput, StandardError = result.StandardError };
        }
    }
}
