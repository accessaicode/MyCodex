using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    // Shared by the MCP, plugin and skill management forms before they call App Server.
    internal static class AppServerFeatureAvailabilityGuard
    {
        internal static async Task<bool> EnsureAsync(
            Form owner,
            IAppServerConnectionClient client,
            AppServerProtocolFeature feature,
            string featureName,
            string disconnectedStatus,
            Action<string> setStatus,
            CancellationToken lifetime)
        {
            try
            {
                await client.ConnectAsync();
                if (AppServerProtocolFeatureSupport.IsSupported(client.ProtocolCapabilities, feature))
                {
                    return true;
                }

                if (IsClosing(owner, lifetime))
                {
                    return false;
                }

                var message = string.Format(
                    UiLocalization.Text(
                        "ProtocolCapabilities.Message.FeatureNotSupported.Template",
                        "Current Codex runtime does not support {0}. Switch to a standard or newer runtime to use this feature."),
                    featureName);
                setStatus(message);
                MessageBox.Show(owner, message, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            catch (Exception ex)
            {
                if (IsClosing(owner, lifetime))
                {
                    return false;
                }

                setStatus(disconnectedStatus);
                MessageBox.Show(owner, ex.Message, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private static bool IsClosing(Form owner, CancellationToken lifetime)
        {
            return owner.IsDisposed || owner.Disposing || lifetime.IsCancellationRequested;
        }
    }
}
