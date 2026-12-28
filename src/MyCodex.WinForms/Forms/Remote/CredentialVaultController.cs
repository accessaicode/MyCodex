using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.RemoteRelay;

namespace MyCodex.WinForms.Forms
{
    internal sealed class CredentialVaultController
    {
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private DateTime _nextSyncUtc;

        public void Open(IWin32Window owner, (OfficialVault Vault, AuthenticationCenterClient Client) current, string name, IScreenReaderService reader)
        {
            using (current.Vault)
            using (var form = new CredentialVaultForm(current.Vault, current.Client, name, _gate, reader))
                form.ShowDialog(owner);
        }

        public async Task SyncIfDueAsync(OfficialCloudClient cloud, string directory,
            Func<(OfficialVault Vault, AuthenticationCenterClient Client)> create, CancellationToken token)
        {
            if (token.IsCancellationRequested || DateTime.UtcNow < _nextSyncUtc || !_gate.Wait(0)) return;
            _nextSyncUtc = DateTime.UtcNow.AddMinutes(1);
            try
            {
                if (!cloud.AutomaticVaultSync(directory)) return;
                var current = create();
                using (current.Vault) await current.Vault.SyncAutomaticAsync(current.Client, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { System.Diagnostics.Trace.TraceWarning("Credential synchronization deferred ({0}).", e.GetType().Name); }
            finally { _gate.Release(); }
        }
    }
}
