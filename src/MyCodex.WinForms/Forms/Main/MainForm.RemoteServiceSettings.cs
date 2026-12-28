using System;
using MyCodex.Infrastructure.AuthenticationCenter;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private readonly RemotePendingInteractionState _pendingRemoteInteractions = new RemotePendingInteractionState();
        private bool _remoteSettingsRefreshBusy;

        private ComputerDirectoryCoordinator _computerDirectory;

        private readonly CredentialVaultController _vault = new CredentialVaultController();

        private (OfficialVault Vault, AuthenticationCenterClient Client) CreateVault()
        {
            var client = (AuthenticationCenterClient)CreateCurrentAuthenticationCenterClient();
            var ssh = CodexRuntimeSources.IsRemoteUnixSsh(_appConfigSnapshot?.CodexRuntimeSource);
            var coordinator = CreateAuthenticationCoordinator(client);
            Task Apply(Func<Task<bool>> import)
            {
                if (InvokeRequired) return (Task)Invoke(new Func<Task>(() => Apply(import)));
                if (_isExitRequested || IsTargetExitPreparing || _isAuthenticationCenterOpen)
                    throw new AuthenticationCenterException("runtime_busy");
                return TrackAuthenticationMutationAsync(async () => { await coordinator.ImportVaultAsync(import); return true; });
            }
            return (new OfficialVault(_remoteHostServiceController.Cloud, _appConfigService.GetConfigDirectory(),
                ssh ? GetCurrentRemoteMacConfig() ?? throw new CloudRequestException(409) : null, Apply), client);
        }

        private void OpenVault(IWin32Window owner) => _vault.Open(owner, CreateVault(), GetCurrentRuntimeDisplayName(), _screenReaderService);

        private void PrepareOwnedRemoteDisplayName(IRemoteServiceConfigStore store, RemoteServiceConfigSnapshot snapshot)
        {
            if (_targetCatalog == null || _fixedTarget == null) return;
            var name = TargetRemoteDisplayNameComposer.Compose(Environment.MachineName, _targetCatalog.GetTarget(_fixedTarget.Id));
            if (string.Equals(snapshot.ThisPcName, name, StringComparison.Ordinal)) return;
            snapshot.ThisPcName = name;
            store.Save(snapshot);
        }

        private async Task RefreshSharedRemoteServiceAsync()
        {
            if (_remoteSettingsRefreshBusy || !_targetStartupComplete || _isExitRequested || IsTargetExitPreparing || IsDisposed) return;
            _remoteSettingsRefreshBusy = true;
            try
            {
                await Task.Run(() => _remoteHostServiceController.RefreshConfigurationAsync(CancellationToken.None));
            }
            catch (Exception ex)
            {
                if (!_isExitRequested && !IsDisposed)
                    SetHighPriorityStatus(UiLocalization.Text("SharedRemoteService.Status.RefreshFailed", "Could not refresh device connections. MyCodex will retry automatically.") + " (" + ex.GetType().Name + ")");
            }
            finally { _remoteSettingsRefreshBusy = false; }
        }
    }
}
