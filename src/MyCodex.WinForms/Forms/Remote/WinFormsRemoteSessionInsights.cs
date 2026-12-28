using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.CodingRemote;

namespace MyCodex.WinForms.Forms
{
    internal sealed class WinFormsRemoteSessionInsights : IRemoteSessionInsights
    {
        private readonly Control _owner;
        private readonly IRemoteSessionInsights _service;

        internal WinFormsRemoteSessionInsights(Control owner, IRemoteSessionInsights service)
        {
            _owner = owner;
            _service = service;
        }

        public Task<Dictionary<string, object>> ExecuteAsync(RemoteSessionInsightsRequest request, CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_owner.IsDisposed || !_owner.IsHandleCreated) throw new CodingRemoteOperationException("operation_not_available", "Host is closing.");
            _owner.BeginInvoke(new Action(async () =>
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    completion.TrySetResult(await _service.ExecuteAsync(request, cancellationToken));
                }
                catch (OperationCanceledException) { completion.TrySetCanceled(); }
                catch (Exception ex) { completion.TrySetException(ex); }
            }));
            return completion.Task;
        }
    }
}
