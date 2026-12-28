using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public sealed partial class McpManagementForm
    {
        private McpServerOwnership GetOwnership(AppServerMcpServerStatus server)
        {
            return McpServerOwnershipResolver.Resolve(server, IsManagedByAuthenticationCenter(server));
        }

        private bool IsManagedByAuthenticationCenter(AppServerMcpServerStatus server)
        {
            return _nativeMcp != null && server != null && _nativeMcp.IsManaged(server.ServerName);
        }

        // Every server stays actionable so keyboard and screen reader users reach the action and hear why it
        // cannot run here, instead of meeting a silently disabled button.
        private bool EnsureServerEditableHere(AppServerMcpServerStatus server)
        {
            if (server == null || (_nativeMcp != null && !_nativeMcp.CanWrite))
            {
                return false;
            }

            if (_nativeMcp == null)
            {
                ShowNotEditable(NativeMcpHint());
                return false;
            }

            var ownership = GetOwnership(server);
            if (McpServerOwnershipResolver.CanEditHere(ownership))
            {
                return true;
            }

            // An older backend never takes in a server added to the file; refreshing cannot help there.
            ShowNotEditable(ownership == McpServerOwnership.UserConfig && !_nativeMcp.FollowsConfigurationFiles
                ? string.Format(UiLocalization.Text("McpManagementForm.Message.BackendTooOld", "{0} is in the global config, and this authentication center cannot take it in. Update MyCodex to manage it here."), server.ServerName)
                : BuildNotEditableHereMessage(server, ownership));
            return false;
        }

        private void ShowNotEditable(string message)
        {
            SetStatus(message);
            MessageBox.Show(this, message, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private string BuildOwnershipText(AppServerMcpServerStatus server)
        {
            switch (GetOwnership(server))
            {
                case McpServerOwnership.AuthenticationCenter:
                    return BuildManagedApplicationsText(server);
                case McpServerOwnership.UserConfig:
                    return UiLocalization.Text("McpManagementForm.Ownership.UserConfig", "Global config");
                case McpServerOwnership.ProjectConfig:
                    return UiLocalization.Text("McpManagementForm.Ownership.ProjectConfig", "Project config");
                case McpServerOwnership.Policy:
                    return UiLocalization.Text("McpManagementForm.Ownership.Policy", "System policy");
                case McpServerOwnership.Plugin:
                    return string.Format(UiLocalization.Text("McpManagementForm.Ownership.Plugin", "Plugin: {0}"), server.PluginId);
                default:
                    return UiLocalization.Text("McpManagementForm.Ownership.Runtime", "Runtime");
            }
        }

        internal static string BuildNotEditableHereMessage(AppServerMcpServerStatus server, McpServerOwnership ownership)
        {
            var name = server?.ServerName ?? string.Empty;
            switch (ownership)
            {
                case McpServerOwnership.Plugin:
                    return string.Format(
                        UiLocalization.Text("McpManagementForm.Message.PluginOwned", "{0} is provided by plugin {1}. Disable or uninstall that plugin in Plugin Management."),
                        name,
                        server?.PluginId);
                case McpServerOwnership.ProjectConfig:
                    return string.Format(
                        UiLocalization.Text("McpManagementForm.Message.ProjectOwned", "{0} is defined by {1}. Edit that project's config file to change it."),
                        name,
                        server?.ConfigSourceText);
                case McpServerOwnership.UserConfig:
                    return string.Format(
                        UiLocalization.Text("McpManagementForm.Message.UserConfigNotFollowed", "{0} is in the global config but the authentication center has not taken it in yet. Refresh and try again."),
                        name);
                case McpServerOwnership.Policy:
                    return string.Format(
                        UiLocalization.Text("McpManagementForm.Message.PolicyOwned", "{0} is set by a system or managed policy and cannot be changed here."),
                        name);
                default:
                    return string.Format(
                        UiLocalization.Text("McpManagementForm.Message.RuntimeOwned", "{0} is provided by the runtime and cannot be changed here."),
                        name);
            }
        }
    }
}
