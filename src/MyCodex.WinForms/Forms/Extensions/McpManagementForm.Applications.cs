using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    /// <summary>Which applications a server is written into; managing another application starts from here too.</summary>
    public sealed partial class McpManagementForm
    {
        internal static string ApplicationName(string id)
        {
            switch (id)
            {
                case AuthenticationMcpApplication.Codex: return "Codex";
                case "claude": return "Claude Code";
                case "gemini": return "Gemini CLI";
                case "agy": return "Antigravity";
                default: return id;
            }
        }

        /// <summary>
        /// The one place for other applications: checking one for the first time starts managing it after a
        /// warning, and the second group stops managing an application while leaving its file as it is.
        /// </summary>
        internal async Task ChooseServerApplicationsAsync()
        {
            var server = GetSelectedServer();
            if (server == null)
            {
                await ManageApplicationsAsync();
                return;
            }
            if (_isBusy || !EnsureServerEditableHere(server)) return;
            var current = _nativeMcp.GetApplications(server.ServerName);
            var offered = new[] { AuthenticationMcpApplication.Codex }
                .Concat(_nativeMcp.Applications.Where(app => app.Authorized || app.Detected).Select(app => app.Id))
                .ToList();
            var choices = offered.Select(id => new McpApplicationChoice(id, ApplicationName(id),
                current.TryGetValue(id, out var on) && on)).ToList();
            var managed = _nativeMcp.Applications.Where(app => app.Authorized).Select(app => new McpApplicationChoice(app.Id,
                string.Format(UiLocalization.Text("McpManagementForm.Applications.Stop", "Stop managing {0}"), ApplicationName(app.Id)), false)).ToList();
            Dictionary<string, bool> wanted;
            List<string> stopped;
            using (var form = new McpApplicationChoiceForm(
                UiLocalization.Text("McpManagementForm.Applications.Title", "Applications"),
                string.Format(UiLocalization.Text("McpManagementForm.Applications.Prompt", "Check each application that should use {0}. Unchecking removes it from that application's configuration file."), server.ServerName),
                choices,
                UiLocalization.Text("McpManagementForm.Applications.StopPrompt", "To stop MyCodex managing an application, check it below. Its configuration file stays as it is."),
                managed))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                stopped = form.SecondaryChoices.Where(choice => choice.Value).Select(choice => choice.Key).ToList();
                // Only boxes the user changed are written, measured against what the dialog showed: the steps
                // below refresh the list, and edits made elsewhere meanwhile stay as they are. An application
                // that stops being managed is no longer written, whatever the first group says.
                wanted = form.Choices.Where(choice => !stopped.Contains(choice.Key) &&
                        (current.TryGetValue(choice.Key, out var was) && was) != choice.Value)
                    .ToDictionary(choice => choice.Key, choice => choice.Value, StringComparer.Ordinal);
            }
            var newlyManaged = wanted.Where(choice => choice.Value && _nativeMcp.Applications.Any(app => app.Id == choice.Key && !app.Authorized))
                .Select(choice => choice.Key).ToList();
            if (newlyManaged.Count > 0 && !ConfirmManaging(newlyManaged)) return;
            await RunNativeMcpMutationAsync(async () =>
                {
                    if (stopped.Count > 0)
                        await _nativeMcp.SetManagedApplicationsAsync(stopped.ToDictionary(id => id, id => false, StringComparer.Ordinal), _lifetimeCancellation.Token);
                    return await _nativeMcp.SetApplicationsAsync(server.ServerName, wanted, true, _lifetimeCancellation.Token);
                },
                string.Format(UiLocalization.Text("McpManagementForm.Applications.Saved", "Applications for {0} have been saved."), server.ServerName),
                server.ServerName);
        }

        // An empty list still needs a way to start managing an application, to see its servers, and to stop.
        private async Task ManageApplicationsAsync()
        {
            if (_nativeMcp == null || !CanMutate()) return;
            var choices = _nativeMcp.Applications.Where(app => app.Authorized || app.Detected)
                .Select(app => new McpApplicationChoice(app.Id, ApplicationName(app.Id), app.Authorized)).ToList();
            Dictionary<string, bool> wanted;
            using (var form = new McpApplicationChoiceForm(
                UiLocalization.Text("McpManagementForm.Applications.Title", "Applications"),
                UiLocalization.Text("McpManagementForm.Applications.ManagePrompt", "No server is selected. Check each application whose MCP servers MyCodex should manage; unchecking stops managing it and leaves its configuration file as it is."),
                choices))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                wanted = form.Choices;
            }
            var newlyManaged = wanted.Where(choice => choice.Value && _nativeMcp.Applications.Any(app => app.Id == choice.Key && !app.Authorized))
                .Select(choice => choice.Key).ToList();
            if (newlyManaged.Count > 0 && !ConfirmManaging(newlyManaged)) return;
            await RunNativeMcpMutationAsync(
                () => _nativeMcp.SetManagedApplicationsAsync(wanted, _lifetimeCancellation.Token),
                UiLocalization.Text("McpManagementForm.Applications.ManageSaved", "Managed applications have been saved."),
                null);
        }

        private bool ConfirmManaging(IEnumerable<string> applications)
        {
            var message = string.Format(
                UiLocalization.Text("McpManagementForm.Applications.Confirm", "MyCodex will manage the MCP servers of {0}. Servers already in its configuration file join this list, and switches here write that file. If CC Switch or another tool also manages it, they may overwrite each other. Continue?"),
                string.Join(", ", applications.Select(ApplicationName)));
            return MessageBox.Show(this, message, AppConstants.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private string BuildManagedApplicationsText(AppServerMcpServerStatus server)
        {
            var others = _nativeMcp == null ? new List<string>() : _nativeMcp.GetApplications(server.ServerName)
                .Where(app => app.Value && app.Key != AuthenticationMcpApplication.Codex)
                .Select(app => ApplicationName(app.Key)).ToList();
            var owner = UiLocalization.Text("McpManagementForm.Ownership.AuthenticationCenter", "Authentication center");
            return others.Count == 0 ? owner : string.Format(
                UiLocalization.Text("McpManagementForm.Ownership.AuthenticationCenterApps", "{0}; also in {1}"), owner, string.Join(", ", others));
        }
    }
}
