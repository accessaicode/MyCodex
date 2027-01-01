using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutCatalog
    {
        private void Command(string scope, string id, Keys key, string name)
        {
            Entries.Add(id, new ShortcutEntry(id, name, scope, key, ShortcutKind.Command));
        }

        partial void AddCommands()
        {
            foreach (var pair in MainWindowShortcuts.Defaults)
            {
                switch (pair.Value)
                {
                    case MainWindowCommand.Coding:
                        Command("Main", "Command.Coding", pair.Key, UiLocalization.Text("Shortcuts.Coding", "Coding mode"));
                        break;
                    case MainWindowCommand.Office:
                        Command("Main", "Command.Office", pair.Key, UiLocalization.Text("Shortcuts.Office", "Office mode"));
                        break;
                    case MainWindowCommand.Workspaces:
                        Command("Main", "Command.Workspaces", pair.Key, UiLocalization.Text("Shortcuts.Workspaces", "Focus workspaces"));
                        break;
                    case MainWindowCommand.Sessions:
                        Command("Main", "Command.Sessions", pair.Key, UiLocalization.Text("Shortcuts.Sessions", "Focus sessions"));
                        break;
                    case MainWindowCommand.Messages:
                        Command("Main", "Command.Messages", pair.Key, UiLocalization.Text("Shortcuts.Messages", "Focus messages"));
                        break;
                    case MainWindowCommand.Insert:
                        Command("Main", "Command.Insert", pair.Key, UiLocalization.Text("Shortcuts.Insert", "Open attachment menu"));
                        break;
                    case MainWindowCommand.Activity:
                        Command("Main", "Command.Activity", pair.Key, UiLocalization.Text("Shortcuts.Activity", "Focus activity"));
                        break;
                    case MainWindowCommand.GlobalFiles:
                        Command("Main", "Command.GlobalFiles", pair.Key, UiLocalization.Text("Shortcuts.GlobalFiles", "Global file browser"));
                        break;
                    case MainWindowCommand.Usage:
                        Command("Main", "Command.Usage", pair.Key, UiLocalization.Text("Shortcuts.Usage", "Quota and usage"));
                        break;
                    case MainWindowCommand.WorkspaceFiles:
                        Command("Main", "Command.WorkspaceFiles", pair.Key, UiLocalization.Text("Shortcuts.WorkspaceFiles", "Workspace file browser"));
                        break;
                    case MainWindowCommand.Find:
                        Command("Main", "Command.Find", pair.Key, UiLocalization.Text("Shortcuts.Find", "Find messages"));
                        break;
                    case MainWindowCommand.Next:
                        Command("Main", "Command.Next", pair.Key, UiLocalization.Text("Shortcuts.Next", "Next match"));
                        break;
                    case MainWindowCommand.Previous:
                        Command("Main", "Command.Previous", pair.Key, UiLocalization.Text("Shortcuts.Previous", "Previous match"));
                        break;
                }
            }

            Command("Main", "Command.Open", Keys.Control | Keys.O, UiLocalization.Text("Shortcuts.Command.Open", "Open workspace"));
            Command("Main", "Command.New", Keys.Control | Keys.N, UiLocalization.Text("Shortcuts.Command.New", "New session"));
            Command("SessionWindow", "Session.Close", Keys.Control | Keys.W, UiLocalization.Text("Shortcuts.Session.Close", "Close session window"));
            Command("WorkspaceList", "Workspace.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Workspace.Delete", "Delete workspace"));
            Command("SessionList", "Session.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Session.Delete", "Delete session"));
            Command("SessionList", "Session.Rename", Keys.F2, UiLocalization.Text("Shortcuts.Session.Rename", "Rename session"));
            Command("SessionList", "Session.Open", Keys.Control | Keys.Enter, UiLocalization.Text("Shortcuts.Session.Open", "Open session in separate window"));
            Command("Attachment", "Attachment.Remove", Keys.Delete, UiLocalization.Text("Shortcuts.Attachment.Remove", "Remove attachment"));
            Command("Reading", "Reading.Delete", Keys.Alt | Keys.Delete, UiLocalization.Text("Shortcuts.Reading.Delete", "Switch area"));
            Command("Reading", "Reading.Enter", Keys.Alt | Keys.Enter, UiLocalization.Text("Shortcuts.Reading.Enter", "View message"));
            Command("Reading", "Reading.Left", Keys.Alt | Keys.Left, UiLocalization.Text("Shortcuts.Reading.Left", "Previous line"));
            Command("Reading", "Reading.Right", Keys.Alt | Keys.Right, UiLocalization.Text("Shortcuts.Reading.Right", "Next line"));
            Command("Reading", "Reading.Up", Keys.Alt | Keys.Up, UiLocalization.Text("Shortcuts.Reading.Up", "Previous item"));
            Command("Reading", "Reading.Down", Keys.Alt | Keys.Down, UiLocalization.Text("Shortcuts.Reading.Down", "Next item"));
            Command("Reading", "Reading.Home", Keys.Alt | Keys.Home, UiLocalization.Text("Shortcuts.Reading.Home", "First item"));
            Command("Reading", "Reading.End", Keys.Alt | Keys.End, UiLocalization.Text("Shortcuts.Reading.End", "Last item"));
            Command("Reading", "Reading.PageUp", Keys.Alt | Keys.PageUp, UiLocalization.Text("Shortcuts.Reading.PageUp", "Page up"));
            Command("Reading", "Reading.PageDown", Keys.Alt | Keys.PageDown, UiLocalization.Text("Shortcuts.Reading.PageDown", "Page down"));
            Command("AppServerFileBrowserForm", "Files.Folder", Keys.Control | Keys.Shift | Keys.N, UiLocalization.Text("Shortcuts.Files.Folder", "New folder"));
            Command("AppServerFileBrowserForm", "Files.New", Keys.Control | Keys.N, UiLocalization.Text("Shortcuts.Files.New", "New file"));
            Command("AppServerFileBrowserForm", "Files.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Files.Delete", "Delete file"));
            Command("AppServerFileBrowserForm", "Files.Copy", Keys.Control | Keys.C, UiLocalization.Text("Shortcuts.Files.Copy", "Copy file"));
            Command("AppServerFileBrowserForm", "Files.Paste", Keys.Control | Keys.V, UiLocalization.Text("Shortcuts.Files.Paste", "Paste file"));
            Command("AppServerFileBrowserForm", "Files.Up", Keys.Back, UiLocalization.Text("Shortcuts.Files.Up", "Parent directory"));
            Command("RuntimeFileBrowserForm", "Runtime.Up", Keys.Back, UiLocalization.Text("Shortcuts.Runtime.Up", "Parent directory"));
            Command("SubAgentWorkbenchForm", "Agents.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Agents.Delete", "Delete agent"));
            Command("SubAgentWorkbenchForm", "Agents.All", Keys.Control | Keys.Delete, UiLocalization.Text("Shortcuts.Agents.All", "Delete all agents"));
            Command("AppServerFilePreviewForm", "Preview.Find", Keys.Control | Keys.F, UiLocalization.Text("Shortcuts.Preview.Find", "Find"));
            Command("AppServerFilePreviewForm", "Preview.Replace", Keys.Control | Keys.H, UiLocalization.Text("Shortcuts.Preview.Replace", "Replace"));
            Command("AppServerFilePreviewForm", "Preview.Line", Keys.Control | Keys.G, UiLocalization.Text("Shortcuts.Preview.Line", "Go to line"));
            Command("AppServerFilePreviewForm", "Preview.Save", Keys.Control | Keys.S, UiLocalization.Text("Shortcuts.Preview.Save", "Save file"));
            Command("AppServerFilePreviewForm", "Preview.Next", Keys.F3, UiLocalization.Text("Shortcuts.Preview.Next", "Find next"));
            Command("AppServerFilePreviewForm", "Preview.Previous", Keys.Shift | Keys.F3, UiLocalization.Text("Shortcuts.Preview.Previous", "Find previous"));
            Command("StructuredMessageViewerForm", "Viewer.Find", Keys.Control | Keys.F, UiLocalization.Text("Shortcuts.Viewer.Find", "Find text"));
            Command("StructuredMessageViewerForm", "Viewer.Next", Keys.Control | Keys.G, UiLocalization.Text("Shortcuts.Viewer.Next", "Find next"));
            Command("StructuredMessageViewerForm", "Viewer.Previous", Keys.Control | Keys.Shift | Keys.G, UiLocalization.Text("Shortcuts.Viewer.Previous", "Find previous"));
            Command("StructuredMessageViewerForm", "Viewer.Copy", Keys.Control | Keys.C, UiLocalization.Text("Shortcuts.Viewer.Copy", "Copy code or image"));
            Command("StructuredMessageViewerForm", "Viewer.Help", Keys.F1, UiLocalization.Text("Shortcuts.Viewer.Help", "Shortcut help"));

            Command("AuthenticationCenterForm", "Providers.Up", Keys.Alt | Keys.Up, UiLocalization.Text("Shortcuts.MoveUp", "Move provider up"));
            Command("AuthenticationCenterForm", "Providers.Down", Keys.Alt | Keys.Down, UiLocalization.Text("Shortcuts.MoveDown", "Move provider down"));

            Command("GitWorkbenchForm", "Git.Stage", Keys.Space, UiLocalization.Text("Shortcuts.ToggleStaging", "Toggle staging for selected files"));
            Command("OptionsForm", "Prefixes.Edit", Keys.F2, UiLocalization.Text("Shortcuts.EditPrefix", "Edit custom command prefix"));
            Command("OptionsForm", "Prefixes.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.DeletePrefix", "Delete custom command prefix"));
            Command("AuthenticationModels", "Models.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.DeleteModel", "Delete selected model"));
            Command("AuthenticationKeyValue", "Pairs.New", Keys.Insert, UiLocalization.Text("Shortcuts.AddPair", "Add key and value"));
            Command("AuthenticationKeyValue", "Pairs.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.DeletePair", "Delete key and value"));
            Command("MessageSearchForm", "Find.Backwards", Keys.Shift | Keys.Enter, UiLocalization.Text("Shortcuts.FindPrevious", "Find previous"));

            foreach (string scope in new[]
            {
                "RuntimeFileBrowserForm",
                "AutomationsForm",
                "AppServerFileBrowserForm",
                "SkillsManagementForm",
                "UserCenterForm",
                "ProviderUsageForm",
                "PluginManagementForm",
                "HooksManagementForm",
                "McpManagementForm",
                "ExternalAgentConfigImportForm",
                "AuthenticationCenterForm",
                "GitWorkbenchForm",
                "AuthenticationAccountsForm",
                "GitRemoteManagementForm",
                "GitStashManagementForm",
                "GitHubReleaseDetailsForm",
                "GitRemoteRepositoriesForm",
                "GitHubDiscussionForm",
                "GitRepositoryDiagnosticsForm",
                "GitRemoteCredentialsForm",
                "GitHubStoreForm",
                "ThreadImportForm",
                "GitEnvironmentForm",
                "GitConflictDetailsForm",
                "GitHubRepositoryDetailsForm",
                "GitCommitHistoryForm",
                "SessionStatisticsForm",
                "ThreadAssociationForm",
                "GitCloneForm",
                "SubAgentWorkbenchForm",
            })
                Command(scope, "Refresh." + scope, Keys.F5, UiLocalization.Text("Shortcuts.Refresh", "Refresh"));

            Navigate("H", Keys.H, UiLocalization.Text("Shortcuts.Navigate.H", "Heading"));
            Navigate("Q", Keys.Q, UiLocalization.Text("Shortcuts.Navigate.Q", "Quote"));
            Navigate("K", Keys.K, UiLocalization.Text("Shortcuts.Navigate.K", "Link"));
            Navigate("G", Keys.G, UiLocalization.Text("Shortcuts.Navigate.G", "Image"));
            Navigate("F", Keys.F, UiLocalization.Text("Shortcuts.Navigate.F", "File"));
            Navigate("P", Keys.P, UiLocalization.Text("Shortcuts.Navigate.P", "Paragraph"));
            Navigate("C", Keys.C, UiLocalization.Text("Shortcuts.Navigate.C", "Code block"));
            Navigate("J", Keys.J, UiLocalization.Text("Shortcuts.Navigate.J", "Command"));
            Navigate("L", Keys.L, UiLocalization.Text("Shortcuts.Navigate.L", "List"));
            Navigate("I", Keys.I, UiLocalization.Text("Shortcuts.Navigate.I", "List item"));
            Navigate("X", Keys.X, UiLocalization.Text("Shortcuts.Navigate.X", "Task"));
            Navigate("T", Keys.T, UiLocalization.Text("Shortcuts.Navigate.T", "Table"));
            Navigate("S", Keys.S, UiLocalization.Text("Shortcuts.Navigate.S", "Separator"));
            Navigate("1", Keys.D1, UiLocalization.Text("Shortcuts.Navigate.1", "Heading 1"));
            Navigate("2", Keys.D2, UiLocalization.Text("Shortcuts.Navigate.2", "Heading 2"));
            Navigate("3", Keys.D3, UiLocalization.Text("Shortcuts.Navigate.3", "Heading 3"));
            Navigate("4", Keys.D4, UiLocalization.Text("Shortcuts.Navigate.4", "Heading 4"));
            Navigate("5", Keys.D5, UiLocalization.Text("Shortcuts.Navigate.5", "Heading 5"));
            Navigate("6", Keys.D6, UiLocalization.Text("Shortcuts.Navigate.6", "Heading 6"));
            Navigate("Block", Keys.Oemcomma, UiLocalization.Text("Shortcuts.Navigate.Block", "Leave block"));
        }

        private void Navigate(string id, Keys key, string name)
        {
            id = "Navigate." + id;
            Entries.Add(id, new ShortcutEntry(id, name, "StructuredMessageViewerForm", key, ShortcutKind.Navigation));
        }
    }
}
