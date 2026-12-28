using System;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;

namespace MyCodex.WinForms.Forms
{
    // Confined to the form thread. Track preparation too, before turn/start enters the runtime gate.
    internal sealed class AuthenticationBackendUpdate
    {
        private int _sends;
        internal Task Completion { get; private set; } = Task.CompletedTask;
        internal bool IsSending => _sends != 0;

        internal IDisposable BeginSend()
        {
            _sends++;
            return new DisposableAction(() => _sends--);
        }

        internal async Task<bool> RunWhenIdleAsync(Func<bool> current, Func<bool> ready, Func<bool> idle,
            Func<IDisposable> acquire, Func<Task> install, CancellationToken token)
        {
            while (current())
            {
                token.ThrowIfCancellationRequested();
                if (ready())
                {
                    IDisposable lease = null;
                    if (_sends == 0 && idle())
                    {
                        try { lease = acquire(); }
                        catch (AuthenticationCenterException busy) when (busy.Code == "runtime_busy") { }
                    }
                    if (lease != null)
                    {
                        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        Completion = finished.Task;
                        try
                        {
                            using (lease) await install();
                            return true;
                        }
                        finally { finished.TrySetResult(true); }
                    }
                }
                await Task.Delay(2000, token);
            }
            return false;
        }
    }

    internal static class AuthenticationCaptureOnConnect
    {
        internal static async Task RunAsync(IAuthenticationCenterClient client,
            Func<bool> isCurrentTarget, Action<string> showStatus, CancellationToken cancellationToken,
            Func<Task<bool>> tryUpdate = null, bool updateRequired = false)
        {
            bool Current() => !cancellationToken.IsCancellationRequested && isCurrentTarget();
            Task<AuthenticationCenterSnapshot> ReadAsync() =>
                Task.Run(() => client.ReadAsync(cancellationToken), cancellationToken);
            try
            {
                AuthenticationCenterSnapshot snapshot = null;
                if (!updateRequired)
                {
                    try { snapshot = await ReadAsync(); }
                    catch (AuthenticationCenterException error) when (error.Code == "backend_update_available")
                    {
                        updateRequired = true;
                    }
                }

                if (!Current()) return;
                if (updateRequired || snapshot.BackendUpdateAvailable)
                {
                    if (tryUpdate != null && await tryUpdate())
                    {
                        if (!Current()) return;
                        snapshot = await ReadAsync();
                    }
                    else if (updateRequired) throw new AuthenticationCenterException("backend_update_available");
                }
                if (Current())
                {
                    if (snapshot.LiveState == "unavailable" || !string.IsNullOrEmpty(snapshot.SyncError))
                        showStatus(AuthenticationCenterUiText.LiveStatus(snapshot, string.Empty).Trim());
                    else if (snapshot.BackendUpdateAvailable)
                        showStatus(AuthenticationCenterUiText.BackendUpdateNote());
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (Current())
                    showStatus(AuthenticationCenterUiText.Error(error));
            }
        }
    }
}
