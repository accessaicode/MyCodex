using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.AppServer;

namespace MyCodex.Infrastructure.AuthenticationCenter
{
    /// <summary>
    /// Lifecycle of the authentication host on a Unix target: resolve and verify the installed host, start it,
    /// send requests, and update it with rollback. WSL and Remote Unix SSH supply only their transport and scripts.
    /// </summary>
    internal abstract class UnixAuthenticationHost
    {
        protected const string ResolveScript =
            "set -eu\n" +
            "[ -n \"${HOME:-}\" ] || exit 12\n" +
            "host=\"$HOME/.local/share/MyCodex/auth-core/bin/mycodex-auth-host\"\n" +
            "[ -x \"$host\" ] || exit 11\n" +
            "exec \"$host\" --paths-json";

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private bool _started;
        private bool _updateAvailable;
        private AuthenticationHostRelease.Archive _automaticUpdate;
        internal bool UpdateRequired { get; private set; }
        private long _nextId;

        protected string Executable { get; private set; }

        protected string CodexHome { get; private set; }

        protected string DataDirectory { get; private set; }

        protected AuthenticationHostArtifact Artifact { get; private set; }

        /// <summary>Error code when the host is not installed on the target.</summary>
        protected abstract string MissingBackendCode { get; }

        /// <summary>Timeout of the short resolve and prepare commands.</summary>
        protected abstract int CommandTimeoutMilliseconds { get; }

        protected abstract string ManifestScript { get; }

        protected abstract Task<UnixCommandResult> ExecuteAsync(string script, string operationName,
            int timeoutMilliseconds, CancellationToken cancellationToken, params string[] arguments);

        /// <summary>Reads the manifest script output into the host's manifest, digest and release.</summary>
        protected abstract InstalledManifest ReadManifest(string output);

        protected abstract Task<AuthenticationHostRelease.Archive> ProbeAsync(CancellationToken cancellationToken);

        protected abstract Task InstallAsync(AuthenticationHostRelease.Archive release, bool update,
            CancellationToken cancellationToken, string verifiedBase64 = null);

        protected abstract Task FinalizeAsync(AuthenticationHostRelease.Archive release, bool rollback,
            CancellationToken cancellationToken);

        internal abstract Task<bool> HasPendingMigrationAsync();

        protected abstract Task StartAsync(CancellationToken cancellationToken);

        protected abstract Task<UnixCommandResult> RunRpcAsync(string input, CancellationToken cancellationToken);

        internal async Task<IDictionary<string, object>> RequestAsync(string method,
            IDictionary<string, object> parameters, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!_started)
                {
                    await ResolveAsync(cancellationToken).ConfigureAwait(false);
                    await StartAsync(cancellationToken).ConfigureAwait(false);
                    var status = await SendAsync("status", new Dictionary<string, object>(), cancellationToken).ConfigureAwait(false);
                    Artifact.ValidateIdentity(status);
                    if (!_updateAvailable)
                        await AuthenticationHostRelease.CleanupCacheAsync((string)status["target"]).ConfigureAwait(false);
                    status["backendUpdateAvailable"] = _updateAvailable;
                    status["startupRecoveryReady"] = false;
                    status["manualRestartRequired"] = true;
                    _started = true;
                    if (method == "status") return status;
                }
                var response = await SendAsync(method, parameters, cancellationToken).ConfigureAwait(false);
                if (method == "status")
                {
                    Artifact.ValidateIdentity(response);
                    response["backendUpdateAvailable"] = _updateAvailable;
                    response["startupRecoveryReady"] = false;
                    response["manualRestartRequired"] = true;
                }
                return response;
            }
            catch (AuthenticationCenterException)
            {
                _started = false;
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                _started = false;
                throw new AuthenticationCenterException("backend_unavailable");
            }
            finally
            {
                _gate.Release();
            }
        }

        // Download before taking the runtime transition lease, then recheck the target before executing it.
        internal async Task<Func<Task>> PrepareAutomaticUpdateAsync(CancellationToken cancellationToken)
        {
            var release = _automaticUpdate;
            if (release == null) return null;
            var package = await AuthenticationHostRelease.ReadVerifiedBase64Async(release, cancellationToken).ConfigureAwait(false);
            return () => UpdateCoreAsync(cancellationToken, release, package);
        }

        internal Task UpdateAsync(CancellationToken cancellationToken) => UpdateCoreAsync(cancellationToken, null, null);

        private async Task UpdateCoreAsync(CancellationToken cancellationToken,
            AuthenticationHostRelease.Archive prepared, string verifiedBase64)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                try
                {
                    await ResolveAsync(cancellationToken, true, prepared).ConfigureAwait(false);
                    return;
                }
                catch (AuthenticationCenterException error) when (error.Code == "backend_update_available") { }
                await PrepareDataDirectoryAsync(cancellationToken).ConfigureAwait(false);
                var release = await ProbeAsync(cancellationToken).ConfigureAwait(false);
                if (prepared == null)
                    verifiedBase64 = await AuthenticationHostRelease.ReadVerifiedBase64Async(release, cancellationToken).ConfigureAwait(false);
                else if (prepared.Target != release.Target || prepared.Sha256 != release.Sha256)
                    throw new AuthenticationCenterException("backend_update_unsafe");
                try
                {
                    Artifact.ValidateIdentity(await SendAsync("status", new Dictionary<string, object>(), cancellationToken).ConfigureAwait(false));
                }
                catch (AuthenticationCenterException error) when (error.Code == "backend_unavailable")
                {
                    await StartAsync(cancellationToken).ConfigureAwait(false);
                    Artifact.ValidateIdentity(await SendAsync("status", new Dictionary<string, object>(), cancellationToken).ConfigureAwait(false));
                }
                // Do not lose the shutdown reply to cancellation once the target may have accepted it.
                cancellationToken.ThrowIfCancellationRequested();
                var result = await SendAsync("backend/shutdown", new Dictionary<string, object> { { "forUpdate", true } },
                    CancellationToken.None).ConfigureAwait(false);
                if (!result.TryGetValue("status", out var state) || !Equals(state, "shutting_down"))
                    throw new AuthenticationCenterException("backend_update_unsafe");
                // Once shutdown succeeds, finish or roll back even if the dialog closes.
                var maintenanceToken = CancellationToken.None;
                var oldArtifact = Artifact;
                var installed = false;
                try
                {
                    await WaitForExitAsync(maintenanceToken).ConfigureAwait(false);
                    await InstallAsync(release, true, maintenanceToken, verifiedBase64).ConfigureAwait(false);
                    installed = true;
                    _started = false;
                    await ResolveAsync(maintenanceToken).ConfigureAwait(false);
                    await StartAsync(maintenanceToken).ConfigureAwait(false);
                    Artifact.ValidateIdentity(await SendAsync("status", new Dictionary<string, object>(), maintenanceToken).ConfigureAwait(false));
                }
                catch
                {
                    _started = false;
                    if (installed)
                    {
                        await StopReplacementAsync(maintenanceToken).ConfigureAwait(false);
                        await FinalizeAsync(release, true, maintenanceToken).ConfigureAwait(false);
                    }
                    Artifact = oldArtifact;
                    try { await StartAsync(maintenanceToken).ConfigureAwait(false); } catch { }
                    throw;
                }
                _started = true;
                // The new backend already runs; the next install removes a rollback copy a failed commit leaves.
                try { await FinalizeAsync(release, false, maintenanceToken).ConfigureAwait(false); }
                catch { }
                await AuthenticationHostRelease.CleanupCacheAsync(release.Target).ConfigureAwait(false);
            }
            finally { _gate.Release(); }
        }

        /// <summary>Validates the "ready" line the host prints after it starts.</summary>
        protected void ValidateReady(IDictionary<string, object> ready)
        {
            Artifact.ValidateIdentity(ready);
        }

        private async Task StopReplacementAsync(CancellationToken cancellationToken)
        {
            try
            {
                await SendAsync("status", new Dictionary<string, object>(), cancellationToken).ConfigureAwait(false);
                await SendAsync("backend/shutdown", new Dictionary<string, object> { { "forUpdate", true } },
                    cancellationToken).ConfigureAwait(false);
                await WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (AuthenticationCenterException error) when (error.Code == "backend_unavailable") { }
        }

        private async Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                try { await SendAsync("status", new Dictionary<string, object>(), cancellationToken).ConfigureAwait(false); }
                catch (AuthenticationCenterException error) when (error.Code == "backend_unavailable") { return; }
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
            throw new AuthenticationCenterException("backend_update_unsafe");
        }

        private async Task ResolveAsync(CancellationToken cancellationToken, bool forUpdate = false,
            AuthenticationHostRelease.Archive prepared = null)
        {
            _automaticUpdate = null;
            UpdateRequired = false;
            // Check the installed host against the pinned release before running it at all.
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1048576 };
            var package = await ExecuteAsync(ManifestScript, "mycodex-auth-package", CommandTimeoutMilliseconds,
                cancellationToken).ConfigureAwait(false);
            if (package.ExitCode == 11)
            {
                if (prepared != null) throw new AuthenticationCenterException("backend_update_unsafe");
                var release = await ProbeAsync(cancellationToken).ConfigureAwait(false);
                await InstallAsync(release, false, cancellationToken).ConfigureAwait(false);
                package = await ExecuteAsync(ManifestScript, "mycodex-auth-package", CommandTimeoutMilliseconds,
                    cancellationToken).ConfigureAwait(false);
            }
            if (package.ExitCode != 0)
            {
                throw new AuthenticationCenterException(package.ExitCode == 11 ? MissingBackendCode :
                    package.ExitCode == 12 ? LocalAuthenticationHost.ReadErrorCode(serializer, package.StandardError) : "backend_manifest_missing");
            }
            var manifest = ReadManifest(package.StandardOutput ?? string.Empty);
            var outdated = false;
            try { Artifact = AuthenticationHostArtifact.LoadTarget(manifest.Json, manifest.Sha256, manifest.Target); }
            catch (AuthenticationCenterException error) when (error.Code == "backend_incompatible")
            {
                Artifact = AuthenticationHostArtifact.LoadTargetForUpdate(manifest.Json, manifest.Sha256, manifest.Target);
                outdated = true;
            }
            outdated = outdated || !AuthenticationHostRelease.IsInstalledRelease(manifest.Json, manifest.Sha256, manifest.Release());
            // Besides the pinned release, only known compatible releases serve requests.
            // Any other host runs only during an update, to shut it down.
            UpdateRequired = outdated && !AuthenticationHostRelease.IsCompatibleRelease(manifest.Json, manifest.Sha256);
            if (outdated && Artifact.IsKnownUpgradeSource)
                _automaticUpdate = manifest.Release();
            if (prepared != null && outdated && (_automaticUpdate == null || prepared.Target != manifest.Target))
                throw new AuthenticationCenterException("backend_update_unsafe");
            if (UpdateRequired && !forUpdate) throw new AuthenticationCenterException("backend_update_available");
            var paths = await ExecuteAsync(ResolveScript, "mycodex-auth-paths", CommandTimeoutMilliseconds,
                cancellationToken).ConfigureAwait(false);
            if (paths.ExitCode != 0)
            {
                throw new AuthenticationCenterException(paths.ExitCode == 11 ? MissingBackendCode :
                    LocalAuthenticationHost.ReadErrorCode(serializer, paths.StandardError));
            }
            var values = serializer.DeserializeObject(paths.StandardOutput) as IDictionary<string, object>;
            if (values == null || !UnixPath(values, "codexHome", out var codexHome) ||
                !UnixPath(values, "dataDir", out var dataDirectory) ||
                !UnixPath(values, "executablePath", out var executable))
            {
                throw new AuthenticationCenterException("invalid_response");
            }
            CodexHome = codexHome;
            DataDirectory = dataDirectory;
            Executable = executable;
            if (outdated && forUpdate) throw new AuthenticationCenterException("backend_update_available");
            _updateAvailable = outdated;
            await PrepareDataDirectoryAsync(cancellationToken).ConfigureAwait(false);
        }

        private async Task PrepareDataDirectoryAsync(CancellationToken cancellationToken)
        {
            var prepared = await ExecuteAsync("set -eu\numask 077\nmkdir -p -- \"$1\"",
                "mycodex-auth-prepare", CommandTimeoutMilliseconds, cancellationToken, DataDirectory).ConfigureAwait(false);
            if (prepared.ExitCode != 0) throw new AuthenticationCenterException("invalid_data_dir");
        }

        private static bool UnixPath(IDictionary<string, object> values, string name, out string path)
        {
            path = values.TryGetValue(name, out var value) ? value as string : null;
            return !string.IsNullOrEmpty(path) && path[0] == '/' &&
                path.IndexOfAny(new[] { '\0', '\r', '\n' }) < 0;
        }

        private async Task<IDictionary<string, object>> SendAsync(string method,
            IDictionary<string, object> parameters, CancellationToken cancellationToken)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1048576 };
            var id = Interlocked.Increment(ref _nextId);
            var input = serializer.Serialize(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" }, { "id", id }, { "method", method }, { "params", parameters }
            });
            var result = await RunRpcAsync(input, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new AuthenticationCenterException(LocalAuthenticationHost.ReadErrorCode(serializer, result.StandardError));
            }
            return LocalAuthenticationHost.ReadResponse(serializer, result.StandardOutput, id);
        }

        /// <summary>The installed host's manifest JSON, its executable digest, and the release it should match.</summary>
        protected sealed class InstalledManifest
        {
            internal InstalledManifest(string json, string sha256, string target, Func<AuthenticationHostRelease.Archive> release)
            {
                Json = json;
                Sha256 = sha256;
                Target = target;
                Release = release;
            }

            internal string Json { get; }

            internal string Sha256 { get; }

            internal string Target { get; }

            // Resolved after the manifest loads, so a manifest error is reported before a platform error.
            internal Func<AuthenticationHostRelease.Archive> Release { get; }
        }
    }
}
