using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public sealed partial class OptionsForm
    {
        private OfficialCodexSettingsForm _officialCodexSettingsForm;

        public bool HasOfficialCodexSettings
        {
            get { return _officialCodexSettingsForm != null; }
        }

        public OfficialCodexSettingsForm OfficialCodexSettings
        {
            get { return _officialCodexSettingsForm; }
        }

        internal AppServerConfigSnapshot OfficialSnapshot { get; private set; }

        internal bool TryConfirmOfficialChanges(out IReadOnlyCollection<AppServerConfigWriteEdit> changes)
        {
            changes = null;
            var form = _officialCodexSettingsForm;
            if (form == null) return true;
            var selection = new OfficialCodexSettingsSelection
            {
                ModelReasoningSummary = form.ModelReasoningSummary,
                ModelVerbosity = form.ModelVerbosity,
                ServiceTier = form.ServiceTier,
                WebSearchMode = form.WebSearchMode,
                WebSearchContextSize = form.WebSearchContextSize,
                ViewImageToolEnabled = form.ViewImageToolEnabled,
                ToolOutputTokenLimit = form.ToolOutputTokenLimit,
                ProjectDocMaxBytes = form.ProjectDocMaxBytes
            };
            var edits = OfficialCodexSettingsEditPlanner.BuildEdits(OfficialSnapshot, selection);
            if (edits.Count == 0) return true;
            if (MessageBox.Show(this,
                UiLocalization.Text("MainForm.SessionSettings.Confirm.OfficialOptions.Body",
                    "Official Codex settings affect Codex runtime behavior. Save these changes?"),
                UiLocalization.Text("MainForm.SessionSettings.Confirm.OfficialOptions.Title", "Confirm Official Settings"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return false;
            changes = edits;
            return true;
        }

        internal async Task LoadOfficialSettingsAsync(IAppServerConfigClient client, string workspacePath, CancellationToken token)
        {
            AppServerConfigSnapshot snapshot = null;
            AppServerPermissionProfileListResult profiles = null;
            if (client != null)
            {
                try
                {
                    snapshot = await client.ReadConfigAsync(null, true, token);
                    if (snapshot != null && !token.IsCancellationRequested)
                        profiles = await client.ListPermissionProfilesAsync(workspacePath, 100, null, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    Trace.TraceWarning("Could not read official settings or permission profiles: {0}", ex.GetType().Name);
                    if (snapshot != null) profiles = new AppServerPermissionProfileListResult();
                }
            }
            if (!token.IsCancellationRequested && !IsDisposed && !Disposing)
                AddOfficialCodexSettingsPage(snapshot, profiles?.Profiles);
        }

        private void AddOfficialCodexSettingsPage(
            AppServerConfigSnapshot snapshot,
            IEnumerable<AppServerPermissionProfileSummary> permissionProfiles)
        {
            if (snapshot == null)
            {
                AddPage(
                    "officialSettings",
                    UiLocalization.Text("OptionsForm.Category.OfficialSettings", "Official Settings"),
                    CreateUnavailablePage(
                        UiLocalization.Text("OptionsForm.CodexUnavailable.Title", "Codex official settings unavailable"),
                        UiLocalization.Text("OptionsForm.CodexUnavailable.Body", "Connect App Server before changing Codex official settings.")));
                return;
            }

            OfficialSnapshot = snapshot;
            _officialCodexSettingsForm = new OfficialCodexSettingsForm(
                snapshot,
                permissionProfiles,
                false);
            AddPage(
                "officialSettings",
                UiLocalization.Text("OptionsForm.Category.OfficialSettings", "Official Settings"),
                PrepareOfficialCodexSettingsForm(_officialCodexSettingsForm));
        }

        private void ApplyOfficialCodexSettingsSelection()
        {
            if (_officialCodexSettingsForm != null)
            {
                _officialCodexSettingsForm.ApplySelection();
            }
        }

        private static Control PrepareOfficialCodexSettingsForm(Form form)
        {
            if (form.Controls.Count == 0)
            {
                return new Panel { Dock = DockStyle.Fill, TabStop = false };
            }

            var content = form.Controls[0];
            form.Controls.Remove(content);
            content.Dock = DockStyle.Fill;
            return content;
        }
    }
}
