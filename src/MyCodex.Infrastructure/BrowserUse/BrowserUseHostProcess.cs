using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.Processes;
using MyCodex.Shared.Helpers;

namespace MyCodex.Infrastructure.BrowserUse
{
    internal sealed class BrowserUseHostProcess : IDisposable
    {
        private readonly object _sync = new object();
        private readonly SemaphoreSlim _write = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, TaskCompletionSource<object>> _pending = new Dictionary<string, TaskCompletionSource<object>>();
        private readonly TaskCompletionSource<bool> _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Process _process;
        private readonly StreamWriter _inputWriter;
        private BrowserUseProcessJob _job;
        private readonly Action<string, string> _report;
        private readonly Func<string, string, string, CancellationToken, Task<bool>> _prepareBrowser;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private int _sequence;
        private int _disposed;
        private int _cleanupConfirmed;

        public bool IsAlive { get { return Volatile.Read(ref _disposed) == 0 && !_process.HasExited; } }
        public bool IsCleanupConfirmed { get { return Volatile.Read(ref _cleanupConfirmed) != 0; } }

        public BrowserUseHostProcess(BrowserUseComponents components, string workingDirectory, Action<string, string> report,
            Func<string, string, string, CancellationToken, Task<bool>> prepareBrowser = null)
        {
            _report = report;
            _prepareBrowser = prepareBrowser;
            var script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "browser-use-host", "main.mjs");
            if (!File.Exists(script)) throw new InvalidOperationException("BROWSER_HOST_MISSING");
            var start = AppServerProcessLifecycle.BuildStartInfo(components.NodePath,
                WindowsCommandLineArgumentEscaper.Quote(script), workingDirectory, null, null);
            _process = new Process { StartInfo = start };
            try
            {
                _process.Start();
                _job = new BrowserUseProcessJob(_process);
                _inputWriter = ProcessInputWriter.CreateUtf8(_process);
                Task.Run(ReadAsync);
                // Component stderr can contain application data. Drain, never log it.
                Task.Run(async () => { try { while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) != null) { } } catch { } });
            }
            catch { Dispose(); throw; }
        }

        public async Task WaitReadyAsync(CancellationToken token)
        {
            if (await Task.WhenAny(_ready.Task, Task.Delay(10000, token)).ConfigureAwait(false) != _ready.Task)
            {
                TraceHostFailure("host_start", token.IsCancellationRequested ? "cancelled" : "timeout", null);
                Dispose();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("BROWSER_HOST_START_TIMEOUT");
            }
            await _ready.Task.ConfigureAwait(false);
        }

        public async Task<object> RequestAsync(string command, IDictionary<string, object> parameters = null, CancellationToken token = default(CancellationToken))
        {
            var id = Interlocked.Increment(ref _sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var message = parameters == null ? new Dictionary<string, object>() : new Dictionary<string, object>(parameters);
            message["id"] = id;
            message["command"] = command;
            var waiter = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sync)
            {
                if (_disposed != 0) throw new InvalidOperationException("BROWSER_HOST_STOPPED");
                _pending.Add(id, waiter);
            }
            try
            {
                await _write.WaitAsync(token).ConfigureAwait(false);
                try { await _inputWriter.WriteLineAsync(new JavaScriptSerializer().Serialize(message)).ConfigureAwait(false); }
                finally { _write.Release(); }
                if (await Task.WhenAny(waiter.Task, Task.Delay(5000, token)).ConfigureAwait(false) != waiter.Task)
                {
                    // Control state is now unknown. Never retry an action or keep authorizing tools.
                    TraceHostFailure("control_wait", token.IsCancellationRequested ? "cancelled" : "timeout", null);
                    Dispose();
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("BROWSER_HOST_CONTROL_TIMEOUT");
                }
                return await waiter.Task.ConfigureAwait(false);
            }
            finally { lock (_sync) _pending.Remove(id); }
        }

        private async Task ReadAsync()
        {
            try
            {
                string line;
                while ((line = await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    if (line.Length > 1024 * 1024) throw new InvalidOperationException("BROWSER_HOST_FRAME_LIMIT");
                    var value = new JavaScriptSerializer().DeserializeObject(line) as IDictionary<string, object>;
                    if (value == null) throw new InvalidOperationException("BROWSER_HOST_PROTOCOL");
                    if (value.ContainsKey("ready"))
                    {
                        if (!Equals(value["ready"], true) || !Equals(value["protocolVersion"], 2))
                            throw new InvalidOperationException("BROWSER_HOST_PROTOCOL");
                        _ready.TrySetResult(true);
                        continue;
                    }
                    var eventName = AppServerJsonValueReader.GetString(value, "event");
                    if (eventName == "browserPrepare")
                    {
                        Task.Run(() => HandleBrowserPrepareAsync(value)).Forget("Browser execution preparation");
                        continue;
                    }
                    if (eventName == "fatal")
                    {
                        throw new InvalidOperationException("BROWSER_HOST_FAILED");
                    }
                    var id = AppServerJsonValueReader.GetString(value, "id");
                    TaskCompletionSource<object> waiter;
                    lock (_sync) { if (id == null || !_pending.TryGetValue(id, out waiter)) continue; }
                    if (value.ContainsKey("error"))
                    {
                        TraceHostFailure("control_response", "rejected", null);
                        waiter.TrySetException(new InvalidOperationException("BROWSER_HOST_CONTROL_FAILED"));
                    }
                    else { object result; value.TryGetValue("result", out result); waiter.TrySetResult(result); }
                }
                if (Volatile.Read(ref _disposed) == 0) TraceHostFailure("host_read", "eof", null);
            }
            catch (Exception exception)
            {
                if (Volatile.Read(ref _disposed) == 0) TraceHostFailure("host_read", "exception", exception);
            }
            finally { Dispose(); }
        }

        private static void TraceHostFailure(string stage, string reason, Exception exception)
        {
            try
            {
                var code = exception?.Message;
                if (code != "BROWSER_HOST_PROTOCOL" && code != "BROWSER_HOST_FRAME_LIMIT" && code != "BROWSER_HOST_FAILED") code = "unknown";
                Trace.TraceWarning("[BrowserUse] HostFailure; Stage={0}; Reason={1}; ExceptionType={2}; HResult={3}; Code={4}",
                    stage, reason, exception?.GetType().Name ?? "none",
                    exception == null ? "unknown" : "0x" + exception.HResult.ToString("x8", CultureInfo.InvariantCulture), code);
            }
            catch { /* Never let a diagnostic failure delay shutdown. */ }
        }

        private async Task HandleBrowserPrepareAsync(IDictionary<string, object> message)
        {
            var requestId = AppServerJsonValueReader.GetString(message, "id");
            if (string.IsNullOrWhiteSpace(requestId)) { Dispose(); return; }
            var prepared = false;
            try
            {
                if (_prepareBrowser != null)
                    prepared = await _prepareBrowser(AppServerJsonValueReader.GetString(message, "thread"),
                        AppServerJsonValueReader.GetString(message, "turn"), AppServerJsonValueReader.GetString(message, "executorId"),
                        _lifetime.Token).ConfigureAwait(false);
            }
            catch { /* A policy read or cancellation must deny authorization. */ }
            if (Volatile.Read(ref _disposed) != 0) return;
            try
            {
                await RequestAsync("browserPrepareResult", new Dictionary<string, object>
                {
                    { "requestId", requestId }, { "prepared", prepared }
                }, _lifetime.Token).ConfigureAwait(false);
            }
            catch { Dispose(); }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _lifetime?.Cancel();
            try
            {
                try { _inputWriter?.Dispose(); } catch { }
                try { if (!_process.WaitForExit(2000)) ProcessTreeTerminator.TryKill(_process); } catch { }
                // Stop the entire owned host tree before allowing its working directory to be removed.
                ProcessTreeTerminator.TryKill(_process);
            }
            finally
            {
                var stopped = _job == null || _job.TerminateAndWait();
                _job?.Dispose();
                if (stopped)
                {
                    Volatile.Write(ref _cleanupConfirmed, 1);
                }
                else _report?.Invoke("CleanupFailed", null); // Report unconfirmed cleanup to the session owner.
                _ready.TrySetException(new InvalidOperationException("BROWSER_HOST_STOPPED"));
                lock (_sync)
                {
                    foreach (var waiter in _pending.Values) waiter.TrySetException(new InvalidOperationException("BROWSER_HOST_STOPPED"));
                    _pending.Clear();
                }
                _process.Dispose();
            }
        }
    }
}
