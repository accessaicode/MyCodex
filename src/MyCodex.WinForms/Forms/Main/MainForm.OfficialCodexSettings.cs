using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private async Task<bool> TryWriteOfficialCodexSettingsAsync(
            Func<AppServerConfigSnapshot, IReadOnlyCollection<AppServerConfigWriteEdit>> buildEdits,
            AppServerConfigSnapshot snapshot = null)
        {
            if (!await EnsureAppServerAvailableForActionAsync(
                UiLocalization.Text(
                    "MainForm.SessionSettings.Action.WriteOfficialConfig",
                    "Write official config")))
            {
                return false;
            }

            try
            {
                // Options edits must use the version the user reviewed, including when another client has since saved.
                snapshot = snapshot ?? await _appServerClient.ReadConfigAsync(null, true);
                var edits = buildEdits(snapshot);
                if (edits.Count == 0)
                {
                    _globalServerConfigSnapshot = snapshot;
                    return false;
                }

                var guard = AppServerConfigWriteGuard.EvaluateUserConfig(snapshot, edits);
                if (!guard.CanWrite)
                {
                    ShowOfficialConfigWriteWarning(UiLocalization.Text(
                        "MainForm.OfficialSettings.ConfigWriteRequiresReload",
                        "Official Codex settings changed or could not be verified. Reload the target, review the settings, and try again."));
                    return false;
                }

                await _appServerClient.WriteConfigBatchAsync(
                    edits,
                    expectedVersion: guard.ExpectedVersion,
                    reloadUserConfig: true);
                _globalServerConfigSnapshot = null;
                _globalConfigRequirementsSnapshot = null;
                await RefreshGlobalServerConfigAsync(false);
                AddChatHistoryItem(
                    GetStatusSenderText(),
                    UiLocalization.Text(
                        "MainForm.SessionSettings.Chat.OfficialCodexSettingsUpdated",
                        "Codex official settings updated."),
                    ChatHistoryCategory.System);
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning(
                    "Failed to update official Codex settings: {0}",
                    RelaySecretRedactor.Redact(ex.Message));
                ShowOfficialConfigWriteWarning(UiLocalization.Text(
                    "MainForm.OfficialSettings.ConfigWriteConflict",
                    "Official Codex settings were not changed. Another client may have changed them. Reload the target, review the settings, and try again."));
                return false;
            }
        }

        private void ShowOfficialConfigWriteWarning(string message)
        {
            SetHighPriorityStatus(message);
            MessageBox.Show(
                this,
                message,
                AppConstants.AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }
}
