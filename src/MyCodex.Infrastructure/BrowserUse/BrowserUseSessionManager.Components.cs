using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MyCodex.Infrastructure.BrowserUse
{
    internal sealed partial class BrowserUseSessionManager
    {
        public async Task WarmupAsync(CancellationToken token)
        {
            try
            {
                await _prepare.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (_disposed || _browserComponents != null || !_browserEnabled()) return;
                    var config = await ReadConfigAsync(null, token).ConfigureAwait(false);
                    var browserRequested = _browserEnabled() && BrowserUseConfigurationPlanner.IsRequested(config, null);
                    if (browserRequested)
                        await LoadBrowserComponentsAsync(token).ConfigureAwait(false);
                }
                finally { _prepare.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Trace.TraceInformation("[BrowserUse] Warmup deferred. ExceptionType={0}", error.GetType().Name); }
        }

        private BrowserUseHostProcess CreateHost()
        {
            Directory.CreateDirectory(_homeRoot);
            BrowserUseHostProcess host = null;
            host = new BrowserUseHostProcess(_browserComponents, _homeRoot, _report,
                (thread, turn, executor, token) => PrepareBrowserExecutionAsync(host, thread, turn, executor, token));
            return host;
        }

        private static void CancelPreparation(BrowserUseSessionBinding binding)
        {
            binding.TurnLifetime?.Cancel();
            binding.TurnLifetime?.Dispose();
            binding.TurnLifetime = null;
        }
    }
}
