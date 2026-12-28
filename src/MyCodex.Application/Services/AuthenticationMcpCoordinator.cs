using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;

namespace MyCodex.Application.Services
{
    public sealed class AuthenticationMcpCoordinator
    {
        private readonly IAuthenticationCenterClient _client;
        private readonly IAppServerMcpClient _runtime;
        private readonly Func<IDisposable> _acquireTransition;
        private AuthenticationMcpSnapshot _snapshot;

        /// <param name="acquireTransition">
        /// Holds the runtime while a change is written and loaded. MainForm passes a runtime operation: MCP rows change
        /// beside running conversations, and only a provider or runtime switch has to finish first.
        /// </param>
        public AuthenticationMcpCoordinator(IAuthenticationCenterClient client, IAppServerMcpClient runtime,
            Func<IDisposable> acquireTransition)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _acquireTransition = acquireTransition ?? throw new ArgumentNullException(nameof(acquireTransition));
        }

        public bool ReloadPending { get; private set; }
        /// <summary>Counts writes the backend accepted, so a failed batch can tell whether part of it was saved.</summary>
        public int CompletedWrites { get; private set; }
        public bool CanWrite => _snapshot != null && !ReloadPending;
        public bool IsManaged(string id) => Find(id) != null;

        /// <summary>Other applications the backend offers, as last read; empty for a backend that offers none.</summary>
        public IReadOnlyList<AuthenticationMcpApplication> Applications { get; private set; } = new List<AuthenticationMcpApplication>();
        public bool ApplicationsOwnedElsewhere { get; private set; }
        public bool ExternalChangesPending { get; private set; }
        /// <summary>The backend takes in what the configuration files say; older ones needed an explicit import.</summary>
        public bool FollowsConfigurationFiles { get; private set; }

        /// <summary>The applications a managed server is written into, Codex first.</summary>
        public IReadOnlyDictionary<string, bool> GetApplications(string id)
        {
            return Find(id)?.Applications ?? new Dictionary<string, bool>(StringComparer.Ordinal);
        }

        public async Task<List<AppServerMcpServerStatus>> ReadAsync(CancellationToken token)
        {
            _snapshot = null;
            var snapshot = await _client.ReadMcpAsync(token);
            var runtime = await _runtime.ListMcpServerStatusesAsync();
            token.ThrowIfCancellationRequested();
            var result = (runtime ?? new List<AppServerMcpServerStatus>()).ToList();
            // Runtime entries keep their runtime config: McpServerOwnershipResolver decides whether
            // they can be changed directly (user config) or only where they are defined.
            foreach (var archived in snapshot.Servers)
            {
                var server = result.FirstOrDefault(item => string.Equals(item.ServerName, archived.Id, StringComparison.Ordinal));
                if (server == null)
                {
                    server = new AppServerMcpServerStatus { ServerName = archived.Id };
                    result.Add(server);
                }
                server.Enabled = archived.Enabled;
                server.ConfigValues = new Dictionary<string, object>(archived.Config) { ["enabled"] = archived.Enabled };
                if (archived.Config.TryGetValue("required", out var required) && required is bool isRequired)
                    server.IsRequired = isRequired;
            }
            _snapshot = snapshot;
            Applications = snapshot.Applications;
            ApplicationsOwnedElsewhere = snapshot.ApplicationsOwnedElsewhere;
            ExternalChangesPending = snapshot.ExternalChangesPending;
            FollowsConfigurationFiles = snapshot.FollowsConfigurationFiles;
            return result;
        }

        public Task<bool> SaveAsync(string id, IDictionary<string, object> config, CancellationToken token)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            var enabled = !config.TryGetValue("enabled", out var value) || !(value is bool flag) || flag;
            return MutateAsync(version => _client.SaveMcpAsync(id, config, enabled, version, token), true, token);
        }

        public Task<bool> DeleteAsync(string id, CancellationToken token)
        {
            if (!IsManaged(id)) throw new AuthenticationCenterException("mcp_not_found");
            return MutateAsync(version => _client.DeleteMcpAsync(id, version, token), true, token);
        }

        public Task<bool> WriteAsync(string id, IReadOnlyCollection<AppServerConfigWriteEdit> edits, CancellationToken token)
        {
            if (!CanWrite) throw new AuthenticationCenterException("version_conflict");
            var key = "mcp_servers." + id;
            if (edits == null || edits.Count == 0) throw new AuthenticationCenterException("invalid_params");
            if (edits.Count == 1 && edits.First()?.KeyPath == key && edits.First().Value == null && edits.First().MergeStrategy == "replace")
                return DeleteAsync(id, token);
            var previous = _snapshot.Servers.FirstOrDefault(server => string.Equals(server.Id, id, StringComparison.Ordinal));
            var config = previous == null ? new Dictionary<string, object>() : new Dictionary<string, object>(previous.Config);
            if (previous != null) config["enabled"] = previous.Enabled;
            foreach (var edit in edits)
            {
                if (edit == null || edit.MergeStrategy != "replace" ||
                    edit.KeyPath == null || !edit.KeyPath.StartsWith(key + ".", StringComparison.Ordinal))
                    throw new AuthenticationCenterException("invalid_params");
                var field = edit.KeyPath.Substring(key.Length + 1);
                if (field.Length == 0) throw new AuthenticationCenterException("invalid_params");
                if (edit.Value == null) config.Remove(field);
                else config[field] = edit.Value;
            }
            return SaveAsync(id, config, token);
        }

        /// <summary>
        /// Writes the server into, or removes it from, each listed application. Codex needs no permission; another
        /// application is allowed first when <paramref name="allowApplications"/> says the user agreed to it.
        /// </summary>
        public async Task<bool> SetApplicationsAsync(string id, IReadOnlyDictionary<string, bool> wanted,
            bool allowApplications, CancellationToken token)
        {
            if (wanted == null) throw new ArgumentNullException(nameof(wanted));
            if (!IsManaged(id)) throw new AuthenticationCenterException("mcp_not_found");
            // Only what the user changed is written: a refresh between steps can show other edits, which stay theirs.
            var initial = GetApplications(id);
            var changes = wanted.Where(item => (initial.TryGetValue(item.Key, out var was) && was) != item.Value)
                .OrderBy(item => item.Key == AuthenticationMcpApplication.Codex ? 0 : 1).ToList();
            // The runtime loads MCP once, after every application is written.
            var codexChanged = false;
            try
            {
                foreach (var change in changes)
                {
                    var current = GetApplications(id);
                    if ((current.TryGetValue(change.Key, out var on) && on) == change.Value) continue;
                    var isCodex = change.Key == AuthenticationMcpApplication.Codex;
                    if (!isCodex && change.Value && Applications.FirstOrDefault(item => item.Id == change.Key)?.Authorized != true)
                    {
                        if (!allowApplications) throw new AuthenticationCenterException("mcp_app_not_authorized");
                        await MutateAsync(version => _client.SetMcpApplicationAuthorizedAsync(change.Key, true, version, token), false, token);
                        await RefreshAsync(token);
                    }
                    // Set before the write: a Codex write with an unknown outcome still needs the runtime to load MCP.
                    codexChanged |= isCodex;
                    await MutateAsync(version => _client.ToggleMcpApplicationAsync(id, change.Key, change.Value, version, token), false, token);
                    await RefreshAsync(token);
                }
            }
            catch
            {
                if (codexChanged) ReloadPending = true;
                throw;
            }
            if (!codexChanged) return true;
            ReloadPending = true;
            return await RetryReloadAsync(token);
        }

        /// <summary>
        /// Starts or stops managing other applications. Starting imports what the application's file lists;
        /// stopping leaves its file as it is and the servers forget it.
        /// </summary>
        public async Task<bool> SetManagedApplicationsAsync(IReadOnlyDictionary<string, bool> wanted, CancellationToken token)
        {
            if (wanted == null) throw new ArgumentNullException(nameof(wanted));
            foreach (var change in wanted)
            {
                if (change.Key == AuthenticationMcpApplication.Codex) throw new AuthenticationCenterException("invalid_params");
                if (Applications.FirstOrDefault(item => item.Id == change.Key)?.Authorized == change.Value) continue;
                await MutateAsync(version => _client.SetMcpApplicationAuthorizedAsync(change.Key, change.Value, version, token), false, token);
                await RefreshAsync(token);
            }
            return true;
        }

        private AuthenticationMcpServer Find(string id)
        {
            return _snapshot?.Servers.FirstOrDefault(server => string.Equals(server.Id, id, StringComparison.Ordinal));
        }

        // A multi-step change needs the version each step leaves behind.
        private async Task RefreshAsync(CancellationToken token)
        {
            var snapshot = await _client.ReadMcpAsync(token);
            _snapshot = snapshot;
            Applications = snapshot.Applications;
            ApplicationsOwnedElsewhere = snapshot.ApplicationsOwnedElsewhere;
            ExternalChangesPending = snapshot.ExternalChangesPending;
            FollowsConfigurationFiles = snapshot.FollowsConfigurationFiles;
        }

        // Only a change to the Codex file needs the runtime to load MCP again.
        private async Task<bool> MutateAsync(Func<string, Task> mutation, bool reloadRuntime, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!CanWrite) throw new AuthenticationCenterException("version_conflict");
            using (var lease = _acquireTransition())
            {
                if (lease == null) throw new AuthenticationCenterException("runtime_busy");
                var version = _snapshot.Version;
                _snapshot = null;
                try { await mutation(version); }
                catch (AuthenticationCenterException error) when (IsPrewriteRejection(error.Code)) { throw; }
                catch
                {
                    ReloadPending = reloadRuntime;
                    throw new AuthenticationCenterException("operation_unknown");
                }
                CompletedWrites++;
                if (!reloadRuntime) return true;
                ReloadPending = true;
                return await ReloadCoreAsync();
            }
        }

        public async Task<bool> RetryReloadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var lease = _acquireTransition())
            {
                if (lease == null) throw new AuthenticationCenterException("runtime_busy");
                return await ReloadCoreAsync();
            }
        }

        private async Task<bool> ReloadCoreAsync()
        {
            try
            {
                await _runtime.ReloadMcpServerConfigAsync();
                ReloadPending = false;
                return true;
            }
            catch { return false; }
        }

        private static bool IsPrewriteRejection(string code)
        {
            return code == "version_conflict" || code == "invalid_params" || code == "invalid_mcp_config" ||
                code == "mcp_not_found" || code == "route_requests_active" || code == "unsupported_target" ||
                code == "mcp_not_imported" || code == "mcp_app_not_authorized" || code == "mcp_app_not_detected" ||
                code == "mcp_apps_owned_elsewhere" || code == "mcp_sync_pending" ||
                code == "method_not_supported" || code == "backend_version_mismatch" || code == "backend_incompatible" ||
                code == "backend_newer_than_app";
        }
    }
}
