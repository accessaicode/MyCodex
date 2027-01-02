using System;
using System.Collections.Generic;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ShortcutCategory
    {
        internal readonly string Name;
        internal readonly List<ShortcutEntry> Actions = new List<ShortcutEntry>();
        internal readonly List<ShortcutCategory> Children = new List<ShortcutCategory>();

        internal readonly ShortcutCategory Parent;

        internal ShortcutCategory(string name, ShortcutCategory parent)
        {
            Name = name;
            Parent = parent;
        }
    }

    internal sealed partial class ShortcutCatalog
    {
        private static readonly Regex Mnemonic = new Regex(@"(?<!&)&([A-Za-z0-9])");
        private readonly ResourceSet _resources = UiLocalization.RawResources;
        private readonly ResourceSet _alternate = UiLocalization.AlternateResources;
        internal readonly List<ShortcutCategory> Categories = new List<ShortcutCategory>();
        private readonly List<ShortcutEntry> _reserved = new List<ShortcutEntry>();

        internal ShortcutCatalog()
        {
            AddCommands();
            ReserveAccessKeys();
        }

        internal static string Canonical(string id)
        {
            switch (id)
            {
                case "GitWorkbenchForm.Button.PushSetUpstream": return "GitWorkbenchForm.Button.Push";
                case "VoiceChat.Button.Stop": return "VoiceChat.Button.Start";
                default: return id;
            }
        }

        private ShortcutEntry Native(string scope, string id, string name = null)
        {
            Keys Key(ResourceSet strings)
            {
                var match = Mnemonic.Match(strings.GetString(id) ?? "");
                if (!match.Success) throw new InvalidOperationException(id);
                return Keys.Alt | (Keys)char.ToUpperInvariant(match.Groups[1].Value[0]);
            }
            var title = name ?? UiLocalization.WithoutMnemonic(_resources.GetString(id)).Replace("{0}", "").TrimEnd(' ', ':', '：', '.', '…');
            return new ShortcutEntry(id, title, scope, Key(_resources), ShortcutKind.Access, Key(_alternate));
        }

        // Only controls sharing a window with an editable action can block that action.
        private void ReserveAccessKeys()
        {
            void Reserve(string scope, string prefix, params string[] names)
            {
                foreach (var name in names) _reserved.Add(Native(scope, prefix + name));
            }

            Reserve("Main", "MainForm.Button.", "NewWorkspace", "NewSession", "Attach", "PendingAsyncInput.Template");
            Reserve("SessionWindow", "MainForm.", "Workspace.AppServerFiles", "Session.SubAgents");
            Reserve("MessageSearchForm", "MessageSearchForm.", "FindNext", "FindPrevious");
            Reserve("CommandTerminalForm", "CommandTerminalForm.Button.", "Send", "Presets", "Stop");
            Reserve("GitWorkbenchForm", "GitWorkbenchForm.Label.", "CommitSubject", "CommitBody");
            Reserve("GitWorkbenchForm", "GitWorkbenchForm.Button.", "Refresh", "Initialize");
            Reserve("GitCommitHistoryForm", "GitCommitHistoryForm.", "Button.Refresh", "Label.HistoryRef");
            Reserve("AppServerFileBrowserForm", "AppServerFileBrowserForm.", "Label.Address", "Label.Search", "Button.Home",
                "Button.Up", "Button.Refresh", "Button.Search", "Button.Preview", "Button.Copy", "Button.CopyPath",
                "Button.Attach", "Menu.NewFile", "Menu.NewFolder", "Menu.Delete");
            Reserve("RuntimeFileBrowserForm", "RuntimeFileBrowserForm.", "Label.Address", "Label.TargetFile", "Button.Home",
                "Button.Up", "Button.Refresh", "Button.Go", "Button.SelectFile");
            Reserve("AppServerFilePreviewForm", "AppServerFilePreviewForm.Button.", "Save", "Reload", "FindPrevious",
                "FindNext", "Replace", "ReplaceAll", "GoToLine");
            Reserve("AutomationsForm", "AutomationsForm.Button.", "AssignPending");
            // Global show/hide also runs while the settings and authentication dialogs have focus.
            Reserve("OptionsForm", "", "OptionsForm.Label.UiFontScale");
            Reserve("AuthenticationProviderEditForm", "", "AuthenticationContext.Limit",
                "AuthenticationProviderEdit.Button.Config", "AuthenticationLogin.DeviceFallback");
            Reserve("AuthenticationCenterForm", "AuthenticationCenter.Button.", "Add", "Refresh", "UpdateBackend", "RetryConnection");
            Reserve("AuthenticationCenterForm", "", "SessionHistory.Unified", "SessionHistory.Button.Retry",
                "Aggregation.Button.AdoptCatalog", "Aggregation.Button.Join", "Aggregation.Button.Start", "Aggregation.ClassicSubagents");
        }

        internal ShortcutEntry ReservedConflict(ShortcutEntry action, Keys keys)
        {
            if ((keys & Keys.Modifiers) != Keys.Alt) return null;
            return _reserved.FirstOrDefault(other => Overlaps(action, other) && (other.Default == keys || other.Alternate == keys));
        }

        internal IEnumerable<ShortcutEntry> AllDefaults => Entries.Values.Concat(_reserved);

        // Earlier development builds exposed dialog and context-menu letters as shortcuts.
        // Ignore retired actions locally, while imported files still require known, valid IDs.
        internal void KeepSupported(Dictionary<string, int> layer, Dictionary<string, int> inherited = null)
        {
            if (layer.Count == 0) return;
            foreach (var id in layer.Keys.ToArray())
                if (!Entries.TryGetValue(id, out var entry) || !entry.Accepts((Keys)layer[id]) ||
                    ReservedConflict(entry, (Keys)layer[id]) != null)
                    layer.Remove(id);

            // Retiring one side of a swap can restore a default used by the next action in a chain.
            var effective = inherited == null ? layer : new Dictionary<string, int>(inherited);
            if (inherited != null)
                foreach (var pair in layer) effective[pair.Key] = pair.Value;
            while (true)
            {
                var conflicting = layer.Keys.FirstOrDefault(id =>
                    Conflicts(id, (Keys)layer[id], effective).Any(other => !layer.ContainsKey(other)));
                if (conflicting == null) break;
                layer.Remove(conflicting);
                if (inherited != null && inherited.TryGetValue(conflicting, out int key))
                    effective[conflicting] = key;
                else effective.Remove(conflicting);
            }
        }

        internal string DescribeScope(string scope)
        {
            switch (scope)
            {
                case "Main": return UiLocalization.Text("Shortcuts.Main", "Main window");
                case "Reading": return UiLocalization.Text("Shortcuts.Reading", "Manual reading");
                case "SessionList": return UiLocalization.Text("Shortcuts.SessionList", "Session list");
                case "WorkspaceList": return UiLocalization.Text("Shortcuts.WorkspaceList", "Workspace list");
                case "Attachment": return UiLocalization.Text("Shortcuts.Attachment", "Attachments");
                case "SessionWindow": return UiLocalization.Text("Shortcuts.SessionWindow", "Session window");
                case "AppServerFilePreviewForm": return UiLocalization.Text("Shortcuts.Location.AppServerFilePreviewForm", "File preview and editor");
                case "AuthenticationCenterForm": return UiLocalization.Text("Shortcuts.Location.AuthenticationCenterForm", "Authentication Center");
                case "SubAgentWorkbenchForm": return UiLocalization.Text("Shortcuts.Location.SubAgentWorkbenchForm", "Subagents");
                case "StructuredMessageViewerForm": return UiLocalization.Text("Shortcuts.Location.StructuredMessageViewerForm", "Message details");
                case "GitWorkbenchForm": return UiLocalization.Text("GitWorkbenchForm.Title", "Git Workbench");
                case "GitCommitHistoryForm": return UiLocalization.Text("GitCommitHistoryForm.Title", "Branches and Commits");
                case "AppServerFileBrowserForm": return UiLocalization.Text("AppServerFileBrowserForm.Title", "File Browser");
                case "RuntimeFileBrowserForm": return UiLocalization.Text("RuntimeFileBrowserForm.Title", "Browse Runtime Files");
                case "CommandTerminalForm": return UiLocalization.Text("CommandTerminalForm.Title", "Command Terminal");
                case "MessageSearchForm": return UiLocalization.Text("MessageSearchForm.Title", "Find Messages");
                case "AutomationsForm": return UiLocalization.Text("AutomationsForm.Title", "Automations");
                case "OptionsForm": return UiLocalization.Text("OptionsForm.Title", "Options");
                default: return scope;
            }
        }
    }
}
