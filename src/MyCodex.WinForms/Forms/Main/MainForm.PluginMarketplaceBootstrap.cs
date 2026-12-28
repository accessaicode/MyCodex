using System;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private CancellationTokenSource _marketplaceBootstrap;

        private async Task EnsureMyCodexOfficialMarketplaceRegisteredAsync()
        {
            if (!IsConnectedStatus() || IsTargetStopping || IsTargetExitPreparing) return;
            _marketplaceBootstrap?.Cancel();
            using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_targetShutdownCancellation.Token))
            {
                _marketplaceBootstrap = cancellation;
                try
                {
                    cancellation.CancelAfter(TimeSpan.FromSeconds(30));
                    await MyCodexOfficialMarketplaceBootstrap.EnsureRegisteredAsync(
                        _appServerClient,
                        _appServerClient.ProtocolCapabilities,
                        cancellation.Token);
                }
                catch (Exception)
                {
                    if (IsTargetStopping || IsTargetExitPreparing || !ReferenceEquals(_marketplaceBootstrap, cancellation)) return;
                    AppendLog(UiLocalization.Text(
                        "MainForm.Log.MyCodexOfficialMarketplaceBootstrapFailed",
                        "MyCodex Official marketplace registration was skipped because the target App Server could not complete it."));
                }
                finally
                {
                    if (ReferenceEquals(_marketplaceBootstrap, cancellation)) _marketplaceBootstrap = null;
                }
            }
        }
    }
}
