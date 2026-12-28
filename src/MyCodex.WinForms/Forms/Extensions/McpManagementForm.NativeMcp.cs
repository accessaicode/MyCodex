using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    public sealed partial class McpManagementForm
    {
        // MCP servers are kept by the authentication center; without it this window only reads.
        private readonly AuthenticationMcpCoordinator _nativeMcp;
        private Button _applicationsButton;
        private Button _reloadNativeMcpButton;

        private void InitializeNativeMcpActions()
        {
            _applicationsButton = UiControlFactory.CreateListActionButton(
                UiLocalization.Text("McpManagementForm.Native.Applications", "Applications(&P)..."),
                UiLocalization.Text("McpManagementForm.Native.ApplicationsName", "Applications"), 8);
            _reloadNativeMcpButton = UiControlFactory.CreateListActionButton(
                UiLocalization.Text("McpManagementForm.Native.Reload", "Retry loading MCP (&L)"),
                UiLocalization.Text("McpManagementForm.Native.ReloadName", "Retry loading MCP"), 9);
            _applicationsButton.Visible = false;
            _reloadNativeMcpButton.Visible = false;
            UiTheme.ApplyButton(_applicationsButton, UiGlyph.Model);
            UiTheme.ApplyButton(_reloadNativeMcpButton, UiGlyph.Refresh);
            _applicationsButton.Click += async (sender, args) => await ChooseServerApplicationsAsync();
            _reloadNativeMcpButton.Click += async (sender, args) => await RetryNativeMcpAsync();
            FormClosing += (sender, args) => { if (_nativeMcp != null && _isBusy) args.Cancel = true; };
        }

        private string NativeMcpHint()
        {
            if (_nativeMcp == null)
                return UiLocalization.Text("McpManagementForm.Native.ReadOnly", "The authentication center is not available for this target, so MCP servers are shown read-only.");
            if (_nativeMcp.ReloadPending)
                return UiLocalization.Text("McpManagementForm.Native.ReloadPending", "MCP changes may already be saved. Refresh to review them, then retry loading MCP. Do not repeat the change.");
            if (_nativeMcp.ExternalChangesPending)
                return UiLocalization.Text("McpManagementForm.Native.ExternalPending", "A configuration file was changed outside MyCodex and is not fully synchronized yet: the authentication center is busy, or another application's configuration file cannot be written. Refresh again shortly.");
            return UiLocalization.Text("McpManagementForm.Native.Hint", "The authentication center keeps these servers. Edits made directly in configuration files are picked up when the list refreshes. Plugin, project and policy servers are changed where they are defined.");
        }

        private async Task RetryNativeMcpAsync()
        {
            if (_nativeMcp == null || !_nativeMcp.ReloadPending || _isBusy) return;
            await RunNativeMcpMutationAsync(() => _nativeMcp.RetryReloadAsync(_lifetimeCancellation.Token),
                UiLocalization.Text("McpManagementForm.Native.Reloaded", "MCP configuration loaded."), GetSelectedServerName());
            if (!IsDisposed && !Disposing) _serverListView.Focus();
        }

        private async Task RunNativeMcpMutationAsync(Func<Task<bool>> mutation, string success, string selection)
        {
            if (_isBusy) return;
            var restoreFocus = _serverListView.ContainsFocus;
            SetBusy(true);
            string outcome;
            string failure = null;
            var writesBefore = _nativeMcp?.CompletedWrites ?? 0;
            try
            {
                SetStatus(UiLocalization.Text("McpManagementForm.Native.Working", "Updating managed MCP settings..."));
                outcome = await mutation() ? success : NativeMcpHint();
            }
            catch (Exception error)
            {
                var code = (error as AuthenticationCenterException)?.Code;
                // An unknown outcome is said out loud too: part of the change may already be written.
                if (code == "operation_unknown" && _nativeMcp?.ReloadPending == true)
                {
                    failure = NativeMcpHint();
                }
                else
                {
                    failure = NativeMcpErrorText(error, code);
                    if (code != "operation_unknown" && _nativeMcp != null && _nativeMcp.CompletedWrites > writesBefore)
                        failure = string.Format(UiLocalization.Text("McpManagementForm.Native.Partial", "Part of the change was saved before this step failed: {0} The list has been refreshed; review it."), failure);
                    if (_nativeMcp?.ReloadPending == true)
                        failure += Environment.NewLine + NativeMcpHint();
                }
                outcome = failure;
            }
            finally { SetBusy(false); }
            if (IsDisposed || Disposing) return;
            _preferredServerName = selection;
            await LoadServerStatusesAsync(true);
            SetStatus(outcome);
            if (failure != null && !IsDisposed)
                MessageBox.Show(this, failure, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (restoreFocus && !IsDisposed) _serverListView.Focus();
        }

        internal static string NativeMcpErrorText(Exception error, string code)
        {
            switch (code)
            {
                case "runtime_busy":
                case "route_requests_active":
                    return UiLocalization.Text("McpManagementForm.Native.Busy", "MyCodex is switching provider or runtime, so MCP was not changed. Try again when it finishes.");
                case "operation_unknown":
                    return UiLocalization.Text("McpManagementForm.Native.Unknown", "It is not known whether the MCP change was written. The list has been refreshed; review it before trying again.");
                case "mcp_app_not_detected":
                    return UiLocalization.Text("McpManagementForm.Native.NotDetected", "That application's configuration was not found, so nothing changed. Install it and run it once first.");
                case "mcp_apps_owned_elsewhere":
                    return UiLocalization.Text("McpManagementForm.Native.OwnedElsewhere", "Another MyCodex target or channel already manages other applications' MCP on this computer. Stop managing them there first.");
                case "version_conflict":
                case "invalid_mcp_config":
                case "mcp_not_found":
                case "mcp_not_imported":
                case "mcp_app_not_authorized":
                    return UiLocalization.Text("McpManagementForm.Native.Review", "The MCP configuration changed or is invalid. Refresh and review it before trying again.");
                default:
                    return AuthenticationCenterUiText.Error(error);
            }
        }

        private void RefreshNativeMcpActions()
        {
            if (_reloadNativeMcpButton == null) return;
            var offersApplications = _nativeMcp != null && _nativeMcp.Applications.Count > 0;
            _applicationsButton.Visible = offersApplications;
            // Without a selected server the button still manages the other applications.
            _applicationsButton.Enabled = CanMutate();
            _reloadNativeMcpButton.Visible = _nativeMcp?.ReloadPending == true;
            _reloadNativeMcpButton.Enabled = !_isBusy && _nativeMcp?.ReloadPending == true;
        }
    }
}
