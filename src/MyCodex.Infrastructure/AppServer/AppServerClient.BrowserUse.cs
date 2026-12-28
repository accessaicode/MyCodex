using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.BrowserUse;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    public partial class AppServerClient
    {
        private BrowserUseSessionManager _browserUse;
        private readonly Dictionary<string, string> _browserUseStatuses = new Dictionary<string, string>(StringComparer.Ordinal);

        private void InitializeBrowserUse(AppServerLaunchInfo launch)
        {
            if (launch.HostPlatform != AppServerHostPlatform.Windows) return;
            System.Diagnostics.Process process;
            long epoch;
            lock (_syncRoot)
            {
                process = _process;
                epoch = _connectionEpoch;
            }
            var executable = BrowserUseRuntimeExecutableResolver.Resolve(launch, process);
            string codexHome;
            if (!launch.EnvironmentVariables.TryGetValue("CODEX_HOME", out codexHome) || string.IsNullOrWhiteSpace(codexHome))
                codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codexHome)) codexHome = LocalSessionCatalog.GetDefaultLocalCodexHomePath();
            BrowserUseSessionManager manager;
            CancellationToken lifetime;
            lock (_syncRoot)
            {
                if (_connectionEpoch != epoch || !ReferenceEquals(process, _process)) return;
                _browserUseStatuses.Clear();
                lifetime = _lifetimeCts?.Token ?? CancellationToken.None;
                if (_isConnected)
                    _browserUse = new BrowserUseSessionManager(executable, codexHome,
                        (method, parameters, token) => SendBrowserUseScopedRequestAsync(method, parameters, token, lifetime, epoch),
                        (code, thread) => ReportBrowserUseStatus(code, thread, epoch, lifetime),
                        browserEnabled: () => _appConfigStore.Load().BrowserControlEnabled != false);
                manager = _browserUse;
            }
            if (manager != null) _ = manager.WarmupAsync(lifetime);
        }

        private async Task<IDictionary<string, object>> SendBrowserUseScopedRequestAsync(string method,
            IDictionary<string, object> parameters, CancellationToken token, CancellationToken lifetime, long epoch)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime))
            {
                EnsureBrowserUseConnection(epoch, linked.Token);
                return await SendRequestDirectAsync(method, parameters, linked.Token, DefaultRequestTimeoutMs, epoch).ConfigureAwait(false);
            }
        }

        private void EnsureBrowserUseConnection(long epoch, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (GetConnectionEpoch() != epoch) throw new OperationCanceledException("BROWSER_CONNECTION_CHANGED");
        }

        private async Task<IDictionary<string, object>> SendBrowserUseRequestAsync(string method,
            IDictionary<string, object> parameters, CancellationToken token, int timeoutMs)
        {
            if (method != "thread/start" && method != "thread/resume" && method != "thread/fork" &&
                method != "turn/start" && method != "turn/interrupt")
                return await SendRequestDirectAsync(method, parameters, token, timeoutMs).ConfigureAwait(false);
            BrowserUseSessionManager manager;
            long epoch;
            CancellationToken lifetime;
            lock (_syncRoot)
            {
                manager = _browserUse;
                epoch = _connectionEpoch;
                lifetime = _lifetimeCts?.Token ?? CancellationToken.None;
            }
            if (manager == null) return await SendRequestDirectAsync(method, parameters, token, timeoutMs).ConfigureAwait(false);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime))
            {
                token = linked.Token;
                var isThread = method == "thread/start" || method == "thread/resume" || method == "thread/fork";
                BrowserUseSessionBinding binding = null;
                try
                {
                    var preparationWatch = System.Diagnostics.Stopwatch.StartNew();
                    if (isThread) binding = await manager.PrepareAsync(parameters, token, method == "thread/resume").ConfigureAwait(false);
                    else if (method == "turn/start")
                        await manager.BeforeTurnAsync(AppServerJsonValueReader.GetString(parameters, "threadId"), AppServerJsonValueReader.GetString(parameters, "cwd"), token).ConfigureAwait(false);
                    else if (method == "turn/interrupt")
                        manager.End(AppServerJsonValueReader.GetString(parameters, "threadId"), AppServerJsonValueReader.GetString(parameters, "turnId"));
                    System.Diagnostics.Trace.TraceInformation("[SendTiming] Operation={0}; Phase=browser-use; ElapsedMs={1}",
                        method, preparationWatch.ElapsedMilliseconds);
                    EnsureBrowserUseConnection(epoch, token);
                    var result = await SendRequestDirectAsync(method, parameters, token, timeoutMs, epoch).ConfigureAwait(false);
                    EnsureBrowserUseConnection(epoch, token);
                    if (binding != null)
                        await manager.BindAsync(binding, AppServerJsonValueReader.GetString(AppServerJsonValueReader.GetDictionary(result, "thread"), "id"), token).ConfigureAwait(false);
                    return result;
                }
                catch { manager.Abandon(binding); throw; }
            }
        }

        private void HandleBrowserUseNotification(string method, IDictionary<string, object> parameters)
        {
            BrowserUseSessionManager manager;
            lock (_syncRoot) manager = _browserUse;
            if (manager == null) return;
            var thread = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turn = AppServerJsonValueReader.GetString(AppServerJsonValueReader.GetDictionary(parameters, "turn"), "id") ?? AppServerJsonValueReader.GetString(parameters, "turnId");
            if (string.IsNullOrWhiteSpace(thread)) return;
            if (method == "turn/started" && !string.IsNullOrWhiteSpace(turn)) manager.Begin(thread, turn);
            else if (method == "turn/completed" && !string.IsNullOrWhiteSpace(turn)) manager.End(thread, turn);
            else if (method == "thread/closed" || method == "thread/deleted" || method == "thread/archived") manager.Remove(thread);
        }

        private void ReportBrowserUseStatus(string code, string thread, long epoch, CancellationToken lifetime)
        {
            // A preflight without a thread is not the foreground session's availability.
            if (string.IsNullOrWhiteSpace(thread) && code != "CleanupFailed")
            {
                System.Diagnostics.Trace.TraceInformation("[BrowserUse] Preparation status. Code={0}", code);
                return;
            }
            var key = thread ?? string.Empty;
            lock (_syncRoot)
            {
                if (!_isConnected || _connectionEpoch != epoch || lifetime.IsCancellationRequested) return;
                string previous;
                if (_browserUseStatuses.TryGetValue(key, out previous) && previous == code) return;
                _browserUseStatuses[key] = code;
            }
            if (code == "Registered" || code == "BrowserDisabled") return;
            // Status is not evidence that a thread is loaded. Also never call UI subscribers
            // while holding the connection-state lock.
            var args = new AppServerEventArgs("protocol_warning",
                BrowserUseStatusText.Get(code), threadId: thread, reason: "browser_use/" + code);
            AppServerEventDiagnostics.TraceMappedEvent(args);
            EventReceived?.Invoke(this, args);
        }
    }

    internal static class BrowserUseStatusText
    {
        public static string Get(string code)
        {
            switch (code)
            {
                case "BrowserDisabled": return SharedLocalization.Text("BrowserUse.Status.Disabled", "Browser automation is disabled by the current plugin or feature settings.");
                case "BrowserServerConflict": return SharedLocalization.Text("BrowserUse.Status.ConfigConflict", "An existing browser tool configuration conflicts with MyCodex integration. Your configuration has been preserved.");
                case "BrowserReconnectRequired": return SharedLocalization.Text("BrowserUse.Status.ReconnectRequired", "Reconnect the runtime when current work finishes, then resume this session to establish a new browser binding.");
                case "CleanupFailed": return SharedLocalization.Text("BrowserUse.Status.CleanupFailed", "Browser automation stopped, but authorization host shutdown could not be confirmed. Reconnect the runtime before using browser automation again.");
                default: return SharedLocalization.Text("BrowserUse.Status.Unavailable", "Browser automation could not prepare its component package or authorization policy. Other tools remain available.");
            }
        }
    }
}
