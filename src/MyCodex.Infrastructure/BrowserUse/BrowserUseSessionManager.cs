using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.Codex;

namespace MyCodex.Infrastructure.BrowserUse
{
    internal sealed class BrowserUseSessionBinding
    {
        public readonly object Sync = new object();
        public string Slot;
        public string Thread;
        public string Turn;
        public string Workspace;
        public BrowserUseHostProcess Host;
        public IDictionary<string, object> TrustOverrides;
        public CancellationTokenSource TurnLifetime;
        public BrowserUseAccessBinding BrowserAccess;
    }

    internal sealed partial class BrowserUseSessionManager : IDisposable
    {
        private readonly string _codexPath;
        private readonly string _codexHome;
        private readonly Func<string, IDictionary<string, object>, CancellationToken, Task<IDictionary<string, object>>> _send;
        private readonly Action<string, string> _report;
        private readonly SemaphoreSlim _prepare = new SemaphoreSlim(1, 1);
        private readonly object _sync = new object();
        private readonly Dictionary<string, BrowserUseSessionBinding> _threads = new Dictionary<string, BrowserUseSessionBinding>(StringComparer.Ordinal);
        private readonly string _homeRoot;
        private BrowserUseHostProcess _host;
        private bool _disposed;
        private int _preserveAuxiliaryHome;
        private readonly Action<BrowserUseSessionBinding, string, string> _sendControl;
        private readonly Func<bool> _browserEnabled;
        private readonly Func<string, BrowserUseComponents> _loadBrowserComponents;

        public BrowserUseSessionManager(string codexPath, string codexHome,
            Func<string, IDictionary<string, object>, CancellationToken, Task<IDictionary<string, object>>> send,
            Action<string, string> report,
            Action<BrowserUseSessionBinding, string, string> sendControl = null,
            Func<bool> browserEnabled = null,
            Func<string, BrowserUseComponents> browserComponentsLoader = null)
        {
            _codexPath = codexPath;
            _codexHome = codexHome;
            _send = send;
            _report = (code, thread) =>
            {
                if (code == "CleanupFailed") Interlocked.Exchange(ref _preserveAuxiliaryHome, 1);
                report?.Invoke(code, thread);
            };
            _sendControl = sendControl;
            _browserEnabled = browserEnabled ?? (() => true);
            _loadBrowserComponents = browserComponentsLoader ?? BrowserUseRuntimeBundle.Load;
            _homeRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                "MyCodex", "browser-use", Guid.NewGuid().ToString("N"));
        }

        public async Task<BrowserUseSessionBinding> PrepareAsync(IDictionary<string, object> parameters, CancellationToken token, bool isResume = false)
        {
            await _prepare.WaitAsync(token).ConfigureAwait(false);
            BrowserUseSessionBinding binding = null;
            var stage = "configuration";
            try
            {
                if (_disposed) throw new OperationCanceledException(token);
                var existingThread = AppServerJsonValueReader.GetString(parameters, "threadId");
                if (isResume && await IsLoadedAsync(existingThread, token).ConfigureAwait(false))
                {
                    bool owned;
                    lock (_sync) owned = _threads.ContainsKey(existingThread);
                    if (!owned) _report("BrowserReconnectRequired", existingThread);
                    return null;
                }
                var workspace = AppServerJsonValueReader.GetString(parameters, "cwd");
                if (string.IsNullOrWhiteSpace(workspace))
                {
                    var parent = await _send("thread/read", new Dictionary<string, object>
                    {
                        { "threadId", AppServerJsonValueReader.GetString(parameters, "threadId") }, { "includeTurns", false }
                    }, token).ConfigureAwait(false);
                    workspace = AppServerJsonValueReader.GetString(AppServerJsonValueReader.GetDictionary(parent, "thread"), "cwd");
                }
                if (string.IsNullOrWhiteSpace(workspace)) return Unavailable("ConfigurationUnavailable");
                var overrides = AppServerJsonValueReader.GetDictionary(parameters, "config");
                var config = await ReadConfigAsync(workspace, token, overrides).ConfigureAwait(false);
                if (!_browserEnabled())
                {
                    overrides = BrowserUseConfigurationPlanner.SuppressBrowser(config, overrides, _codexPath);
                    parameters["config"] = overrides;
                }
                var fallback = RetiredDesktopIntegration.Suppress(config, overrides);
                if (fallback != null) parameters["config"] = fallback;
                var browserRequested = _browserEnabled() && BrowserUseConfigurationPlanner.IsRequested(config, overrides);
                if (!browserRequested) return Unavailable("BrowserDisabled");
                var requirements = await ReadRequirementsAsync(token).ConfigureAwait(false);
                stage = "components";
                await LoadBrowserComponentsAsync(token).ConfigureAwait(false);
                if (_disposed) throw new OperationCanceledException(token);
                if (_host == null || !_host.IsAlive)
                {
                    StopHost(_host);
                    stage = "host";
                    var host = CreateHost();
                    lock (_sync)
                    {
                        if (_disposed) { StopHost(host); throw new OperationCanceledException(token); }
                        _host = host;
                    }
                    await host.WaitReadyAsync(token).ConfigureAwait(false);
                }
                var current = _host;
                stage = "pipe";
                var slot = await current.RequestAsync("allocate", token: token).ConfigureAwait(false) as IDictionary<string, object>;
                binding = new BrowserUseSessionBinding
                {
                    Slot = AppServerJsonValueReader.GetString(slot, "slot"), Workspace = workspace,
                    Host = current, TrustOverrides = overrides
                };
                parameters["config"] = await PrepareBrowserAsync(binding, config, requirements, fallback, token).ConfigureAwait(false);
                if (binding.BrowserAccess == null)
                {
                    Abandon(binding);
                    return Unavailable("BrowserUnavailable");
                }
                parameters["config"] = BrowserUseConfigurationPlanner.ApplyToolInstructions(config,
                    AppServerJsonValueReader.GetDictionary(parameters, "config"));
                return binding;
            }
            catch (OperationCanceledException) { Abandon(binding); throw; }
            catch (DirectoryNotFoundException) { Abandon(binding); return Unavailable("MissingComponents"); }
            catch (InvalidDataException) { Abandon(binding); return Unavailable("InvalidComponents"); }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Browser automation preparation failed. Stage={0}; Exception={1}; Code={2}",
                    stage, ex.GetType().Name, ex.Message.StartsWith("BROWSER_", StringComparison.Ordinal) &&
                        ex.Message.All(character => character == '_' || (character >= 'A' && character <= 'Z'))
                        ? ex.Message : "unspecified");
                Abandon(binding);
                return Unavailable("PreparationFailed");
            }
            finally { _prepare.Release(); }
        }

        public async Task BindAsync(BrowserUseSessionBinding binding, string thread, CancellationToken token)
        {
            if (binding == null) return;
            try
            {
                if (string.IsNullOrWhiteSpace(thread)) throw new InvalidOperationException("BROWSER_THREAD_MISSING");
                await binding.Host.RequestAsync("bind", new Dictionary<string, object>
                {
                    { "slot", binding.Slot }, { "thread", thread }
                }, token).ConfigureAwait(false);
                BrowserUseSessionBinding previous;
                lock (_sync)
                {
                    if (_disposed) throw new ObjectDisposedException(nameof(BrowserUseSessionManager));
                    _threads.TryGetValue(thread, out previous);
                    binding.Thread = thread;
                    _threads[thread] = binding;
                }
                Abandon(previous);
                _report("Registered", thread);
            }
            catch { Abandon(binding); _report("PreparationFailed", thread); }
        }

        public async Task BeforeTurnAsync(string thread, string workspace, CancellationToken token)
        {
            try { await BeforeTurnCoreAsync(thread, workspace, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { Remove(thread); throw; }
            catch { Remove(thread); _report("PreparationFailed", thread); }
        }

        private async Task BeforeTurnCoreAsync(string thread, string workspace, CancellationToken token)
        {
            BrowserUseSessionBinding binding;
            lock (_sync) _threads.TryGetValue(thread, out binding);
            if (binding == null)
            {
                if (!string.IsNullOrWhiteSpace(workspace))
                {
                    var config = await ReadConfigAsync(workspace, token).ConfigureAwait(false);
                    if (!_browserEnabled() || !BrowserUseConfigurationPlanner.IsRequested(config, null))
                    {
                        _report("BrowserDisabled", thread);
                        return;
                    }
                }
                // A loaded thread ignores resume configuration overrides. Only a cold resume
                // may acquire a new pipe; do not misreport an unchanged loaded thread as ready.
                if (await IsLoadedAsync(thread, token).ConfigureAwait(false))
                {
                    _report("BrowserReconnectRequired", thread);
                    return;
                }
                var resume = new Dictionary<string, object> { { "threadId", thread }, { "cwd", workspace ?? binding?.Workspace }, { "excludeTurns", true } };
                var replacement = await PrepareAsync(resume, token).ConfigureAwait(false);
                if (replacement == null) { Remove(thread); return; }
                try
                {
                    await _send("thread/resume", resume, token).ConfigureAwait(false);
                    await BindAsync(replacement, thread, token).ConfigureAwait(false);
                }
                catch { Abandon(replacement); Remove(thread); _report("PreparationFailed", thread); }
                return;
            }
            binding.Workspace = workspace ?? binding.Workspace;
            token.ThrowIfCancellationRequested();
            if (binding.Host.IsAlive) return;
            await _prepare.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!binding.Host.IsAlive)
                {
                    if (binding.BrowserAccess != null)
                    {
                        binding.BrowserAccess = null;
                        _report("BrowserReconnectRequired", thread);
                    }
                    // A cold resume must publish a fresh permission pipe after host failure.
                    StopHost(binding.Host);
                }
            }
            finally { _prepare.Release(); }
        }

        public void Begin(string thread, string turn)
        {
            BrowserUseSessionBinding binding;
            lock (_sync)
            {
                if (_disposed || !_threads.TryGetValue(thread, out binding)) return;
            }
            lock (binding.Sync)
            {
                lock (_sync)
                {
                    BrowserUseSessionBinding current;
                    if (_disposed || !_threads.TryGetValue(thread, out current) || !ReferenceEquals(binding, current)) return;
                    if (binding.Turn == turn) return;
                    CancelPreparation(binding);
                    binding.TurnLifetime = new CancellationTokenSource();
                    binding.Turn = turn;
                }
                Control(binding, "begin", turn);
            }
        }

        public void End(string thread, string turn)
        {
            BrowserUseSessionBinding binding;
            lock (_sync)
            {
                if (thread == null || !_threads.TryGetValue(thread, out binding)) return;
            }
            lock (binding.Sync)
            {
                if (binding.Turn != turn) return;
                CancelPreparation(binding);
                binding.Turn = null;
                Control(binding, "end", turn);
            }
        }

        public void Remove(string thread)
        {
            BrowserUseSessionBinding binding;
            lock (_sync)
            {
                if (thread == null || !_threads.TryGetValue(thread, out binding)) return;
                _threads.Remove(thread);
            }
            Abandon(binding);
        }

        public void Abandon(BrowserUseSessionBinding binding)
        {
            if (binding != null)
                lock (binding.Sync) { CancelPreparation(binding); binding.Turn = null; Control(binding, "remove", null); }
        }

        private void Control(BrowserUseSessionBinding binding, string command, string turn)
        {
            try
            {
                if (_sendControl != null) { _sendControl(binding, command, turn); return; }
                binding.Host.RequestAsync(command, new Dictionary<string, object>
                {
                    { "slot", binding.Slot }, { "turn", turn }
                }).GetAwaiter().GetResult();
            }
            catch { StopHost(binding.Host); _report("ExecutionFailed", binding.Thread); }
        }

        private BrowserUseSessionBinding Unavailable(string code) { _report(code, null); return null; }

        private async Task<bool> IsLoadedAsync(string thread, CancellationToken token)
        {
            string cursor = null;
            do
            {
                var parameters = new Dictionary<string, object>();
                if (cursor != null) parameters["cursor"] = cursor;
                var page = await _send("thread/loaded/list", parameters, token).ConfigureAwait(false);
                object data;
                if (!page.TryGetValue("data", out data) || !(data is System.Collections.IEnumerable))
                    throw new InvalidOperationException("BROWSER_LOADED_THREADS_UNAVAILABLE");
                if (((System.Collections.IEnumerable)data).Cast<object>().OfType<string>().Contains(thread)) return true;
                cursor = AppServerJsonValueReader.GetString(page, "nextCursor");
            } while (!string.IsNullOrEmpty(cursor));
            return false;
        }

        private async Task<IDictionary<string, object>> ReadConfigAsync(string workspace, CancellationToken token,
            IDictionary<string, object> overrides = null)
        {
            var response = await _send("config/read", new Dictionary<string, object>
            {
                { "cwd", workspace }, { "includeLayers", true }
            }, token).ConfigureAwait(false);
            object value;
            if (!response.TryGetValue("config", out value) || !(value is IDictionary<string, object>))
                throw new InvalidOperationException("BROWSER_CONFIG_UNAVAILABLE");
            if (BrowserUseConfigurationPlanner.HasUnsafeDisabledLayers(response, overrides))
                throw new InvalidOperationException("BROWSER_UNSUPPORTED_PROJECT_POLICY");
            return (IDictionary<string, object>)value;
        }

        private async Task<IDictionary<string, object>> ReadRequirementsAsync(CancellationToken token)
        {
            var response = await _send("configRequirements/read", new Dictionary<string, object>(), token).ConfigureAwait(false);
            object value;
            if (!response.TryGetValue("requirements", out value) || (value != null && !(value is IDictionary<string, object>)))
                throw new InvalidOperationException("BROWSER_REQUIREMENTS_UNAVAILABLE");
            return value as IDictionary<string, object> ?? new Dictionary<string, object>();
        }

        public void Dispose()
        {
            BrowserUseHostProcess host;
            BrowserUseSessionBinding[] bindings;
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                host = _host;
                bindings = _threads.Values.ToArray();
                _threads.Clear();
            }
            foreach (var binding in bindings) lock (binding.Sync) CancelPreparation(binding);
            StopHost(host);
            Task.Run(CleanupAuxiliaryHomeAsync).Forget("Browser automation auxiliary cleanup");
        }

        private void StopHost(BrowserUseHostProcess host)
        {
            if (host == null) return;
            try { host.Dispose(); }
            finally
            {
                // A prior host may still own an executor, even after _host was replaced.
                // Concurrent Dispose also returns without proving that cleanup finished.
                if (!host.IsCleanupConfirmed) Interlocked.Exchange(ref _preserveAuxiliaryHome, 1);
            }
        }

        private async Task CleanupAuxiliaryHomeAsync()
        {
            await _prepare.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _preserveAuxiliaryHome) == 0 && Directory.Exists(_homeRoot))
                    DeleteOwnedDirectory(_homeRoot);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { _prepare.Release(); }
        }

        private void DeleteOwnedDirectory(string directory)
        {
            var fullPath = Path.GetFullPath(directory);
            var root = Path.GetFullPath(_homeRoot);
            if ((!string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase) &&
                !fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) ||
                (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("BROWSER_CLEANUP_PATH_INVALID");
            foreach (var child in Directory.GetDirectories(fullPath)) DeleteOwnedDirectory(child);
            foreach (var file in Directory.GetFiles(fullPath)) File.Delete(file);
            Directory.Delete(fullPath, false);
        }
    }
}
