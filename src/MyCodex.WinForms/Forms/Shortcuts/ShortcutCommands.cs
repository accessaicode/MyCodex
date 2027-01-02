using System.Linq;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutCatalog
    {
        private ShortcutCategory Group(string name, ShortcutCategory parent = null)
        {
            var group = new ShortcutCategory(name, parent);
            (parent?.Children ?? Categories).Add(group);
            return group;
        }

        private void Add(ShortcutCategory category, ShortcutEntry entry)
        {
            Entries.Add(entry.Id, entry);
            entry.Category = category;
            category.Actions.Add(entry);
            category.Parent?.Actions.Add(entry);
        }

        private void Command(ShortcutCategory group, string scope, string id, Keys key, string name)
        {
            Add(group, new ShortcutEntry(id, name, scope, key, ShortcutKind.Command));
        }

        private void Main(ShortcutCategory group, MainWindowCommand action, string name)
        {
            var key = MainWindowShortcuts.Defaults.Single(pair => pair.Value == action).Key;
            Command(group, "Main", "Command." + action, key, name);
        }

        private void AddCommands()
        {
            var group = Group(UiLocalization.Text("Shortcuts.Category.Main", "Main window"));
            Main(group, MainWindowCommand.Coding, UiLocalization.Text("Shortcuts.Coding", "Coding mode"));
            Main(group, MainWindowCommand.Office, UiLocalization.Text("Shortcuts.Office", "Office mode"));
            Main(group, MainWindowCommand.Workspaces, UiLocalization.Text("Shortcuts.Workspaces", "Focus workspaces"));
            Main(group, MainWindowCommand.Sessions, UiLocalization.Text("Shortcuts.Sessions", "Focus sessions"));
            Main(group, MainWindowCommand.Messages, UiLocalization.Text("Shortcuts.Messages", "Focus messages"));
            Add(group, Native("Main", "MainForm.Label.Input", UiLocalization.Text("Shortcuts.FocusInput", "Focus message input")));
            Main(group, MainWindowCommand.Activity, UiLocalization.Text("Shortcuts.Activity", "Focus activity"));
            Add(group, Native("Main", "MainForm.Button.Command", UiLocalization.Text("Shortcuts.Terminal", "Open terminal")));
            Add(group, Native("Main", "MainMenu.File", UiLocalization.Text("Shortcuts.Menu.File", "Open File menu")));
            Add(group, Native("Main", "Menu.Settings", UiLocalization.Text("Shortcuts.Menu.Settings", "Open Settings menu")));
            Add(group, Native("Main", "MainMenu.Git", UiLocalization.Text("Shortcuts.Menu.Git", "Open Git menu")));
            Add(group, Native("Main", "MainMenu.Account", UiLocalization.Text("Shortcuts.Menu.Account", "Open Account menu")));
            Add(group, Native("Main", "MainMenu.Help", UiLocalization.Text("Shortcuts.Menu.Help", "Open Help menu")));

            group = Group(UiLocalization.Text("Shortcuts.Category.Sessions", "Workspaces and sessions"));
            Command(group, "Main", "Command.Open", Keys.Control | Keys.O, UiLocalization.Text("Shortcuts.Command.Open", "Open workspace"));
            Command(group, "Main", "Command.New", Keys.Control | Keys.N, UiLocalization.Text("Shortcuts.Command.New", "New session"));
            Command(group, "WorkspaceList", "Workspace.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Workspace.Delete", "Delete workspace"));
            Command(group, "SessionList", "Session.Rename", Keys.F2, UiLocalization.Text("Shortcuts.Session.Rename", "Rename session"));
            Command(group, "SessionList", "Session.Open", Keys.Control | Keys.Enter, UiLocalization.Text("Shortcuts.Session.Open", "Open session in separate window"));
            Command(group, "SessionWindow", "Session.Close", Keys.Control | Keys.W, UiLocalization.Text("Shortcuts.Session.Close", "Close session window"));
            Command(group, "SessionList", "Session.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Session.Delete", "Delete session"));

            group = Group(UiLocalization.Text("Shortcuts.Category.Composer", "Input and attachments"));
            Add(group, Native("Main", "MainForm.Button.Send", UiLocalization.Text("Shortcuts.Send", "Send message")));
            Add(group, Native("Main", "MainForm.Button.Stop", UiLocalization.Text("Shortcuts.Stop", "Stop response")));
            Main(group, MainWindowCommand.Insert, UiLocalization.Text("Shortcuts.Insert", "Open attachment menu"));
            Command(group, "Attachment", "Attachment.Remove", Keys.Delete, UiLocalization.Text("Shortcuts.Attachment.Remove", "Remove attachment"));

            group = Group(UiLocalization.Text("Shortcuts.Category.Reading", "Reading messages"));
            Main(group, MainWindowCommand.Find, UiLocalization.Text("Shortcuts.Find", "Find messages"));
            Main(group, MainWindowCommand.Next, UiLocalization.Text("Shortcuts.Next", "Next match"));
            Main(group, MainWindowCommand.Previous, UiLocalization.Text("Shortcuts.Previous", "Previous match"));
            Command(group, "MessageSearchForm", "Find.Backwards", Keys.Shift | Keys.Enter, UiLocalization.Text("Shortcuts.FindPrevious", "Find previous"));
            Command(group, "Reading", "Reading.Enter", Keys.Alt | Keys.Enter, UiLocalization.Text("Shortcuts.Reading.Enter", "View message"));
            Command(group, "Reading", "Reading.Delete", Keys.Alt | Keys.Delete, UiLocalization.Text("Shortcuts.Reading.Delete", "Switch area"));
            Command(group, "Reading", "Reading.Left", Keys.Alt | Keys.Left, UiLocalization.Text("Shortcuts.Reading.Left", "Previous line"));
            Command(group, "Reading", "Reading.Right", Keys.Alt | Keys.Right, UiLocalization.Text("Shortcuts.Reading.Right", "Next line"));
            Command(group, "Reading", "Reading.Up", Keys.Alt | Keys.Up, UiLocalization.Text("Shortcuts.Reading.Up", "Previous item"));
            Command(group, "Reading", "Reading.Down", Keys.Alt | Keys.Down, UiLocalization.Text("Shortcuts.Reading.Down", "Next item"));
            Command(group, "Reading", "Reading.Home", Keys.Alt | Keys.Home, UiLocalization.Text("Shortcuts.Reading.Home", "First item"));
            Command(group, "Reading", "Reading.End", Keys.Alt | Keys.End, UiLocalization.Text("Shortcuts.Reading.End", "Last item"));
            Command(group, "Reading", "Reading.PageUp", Keys.Alt | Keys.PageUp, UiLocalization.Text("Shortcuts.Reading.PageUp", "Page up"));
            Command(group, "Reading", "Reading.PageDown", Keys.Alt | Keys.PageDown, UiLocalization.Text("Shortcuts.Reading.PageDown", "Page down"));

            AddViewer();
            AddGit();
            AddFiles();
            AddTools();
        }

        private void AddViewer()
        {
            var group = Group(UiLocalization.Text("Shortcuts.Category.Viewer", "Message viewer"));
            Command(group, "StructuredMessageViewerForm", "Viewer.Find", Keys.Control | Keys.F, UiLocalization.Text("Shortcuts.Viewer.Find", "Find text"));
            Command(group, "StructuredMessageViewerForm", "Viewer.Next", Keys.Control | Keys.G, UiLocalization.Text("Shortcuts.Viewer.Next", "Find next"));
            Command(group, "StructuredMessageViewerForm", "Viewer.Previous", Keys.Control | Keys.Shift | Keys.G, UiLocalization.Text("Shortcuts.Viewer.Previous", "Find previous"));
            Command(group, "StructuredMessageViewerForm", "Viewer.Copy", Keys.Control | Keys.C, UiLocalization.Text("Shortcuts.Viewer.Copy", "Copy code or image"));
            Command(group, "StructuredMessageViewerForm", "Viewer.Help", Keys.F1, UiLocalization.Text("Shortcuts.Viewer.Help", "Shortcut help"));
            void Navigate(string suffix, Keys key, string name)
            {
                Add(group, new ShortcutEntry("Navigate." + suffix, name, "StructuredMessageViewerForm", key, ShortcutKind.Navigation));
            }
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

        private void AddGit()
        {
            var group = Group(UiLocalization.Text("Shortcuts.Category.Git", "Git"));
            var git = group;

            group = Group(UiLocalization.Text("Shortcuts.Category.Workbench", "Git workbench"), git);
            Add(group, Native("Main", "MainForm.Button.DiffWorkbench", UiLocalization.Text("Shortcuts.OpenGit", "Open Git workbench")));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.BranchesAndCommits", UiLocalization.Text("Shortcuts.OpenHistory", "View branches and commits")));
            Command(group, "GitWorkbenchForm", "Git.Stage", Keys.Space, UiLocalization.Text("Shortcuts.ToggleStaging", "Toggle staging for selected files"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Commit"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Amend"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Fetch"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Pull"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Push"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Publish"));
            Command(group, "GitWorkbenchForm", "Refresh.GitWorkbenchForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Workbench", "Refresh Git workbench"));

            group = Group(UiLocalization.Text("Shortcuts.Category.History", "Branches and history"), git);
            Add(group, Native("GitCommitHistoryForm", "GitCommitHistoryForm.Button.LoadDetails", UiLocalization.Text("Shortcuts.LoadCommit", "Load commit details")));
            Command(group, "GitCommitHistoryForm", "Refresh.GitCommitHistoryForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.History", "Refresh branches and history"));

            group = Group(UiLocalization.Text("Shortcuts.Category.OtherGit", "Other Git actions"), git);
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Remotes"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Stashes"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.Diagnostics"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.ContinueSequencer"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.AbortSequencer"));
            Add(group, Native("GitWorkbenchForm", "GitWorkbenchForm.Button.SkipSequencer"));
        }

        private void AddFiles()
        {
            var group = Group(UiLocalization.Text("Shortcuts.Category.Files", "Files"));
            Main(group, MainWindowCommand.GlobalFiles, UiLocalization.Text("Shortcuts.GlobalFiles", "Global file browser"));
            Main(group, MainWindowCommand.WorkspaceFiles, UiLocalization.Text("Shortcuts.WorkspaceFiles", "Workspace file browser"));
            Command(group, "AppServerFileBrowserForm", "Files.New", Keys.Control | Keys.N, UiLocalization.Text("Shortcuts.Files.New", "New file"));
            Command(group, "AppServerFileBrowserForm", "Files.Folder", Keys.Control | Keys.Shift | Keys.N, UiLocalization.Text("Shortcuts.Files.Folder", "New folder"));
            Command(group, "AppServerFileBrowserForm", "Files.Copy", Keys.Control | Keys.C, UiLocalization.Text("Shortcuts.Files.Copy", "Copy file"));
            Command(group, "AppServerFileBrowserForm", "Files.Paste", Keys.Control | Keys.V, UiLocalization.Text("Shortcuts.Files.Paste", "Paste file"));
            Command(group, "AppServerFileBrowserForm", "Files.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Files.Delete", "Delete file"));
            Command(group, "AppServerFileBrowserForm", "Files.Up", Keys.Back, UiLocalization.Text("Shortcuts.Files.Up", "Parent directory"));
            Command(group, "AppServerFileBrowserForm", "Refresh.AppServerFileBrowserForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Browser", "Refresh files"));
            Command(group, "RuntimeFileBrowserForm", "Runtime.Up", Keys.Back, UiLocalization.Text("Shortcuts.Runtime.Up", "Parent folder in runtime browser"));
            Command(group, "RuntimeFileBrowserForm", "Refresh.RuntimeFileBrowserForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Runtime", "Refresh runtime files"));
            Command(group, "AppServerFilePreviewForm", "Preview.Find", Keys.Control | Keys.F, UiLocalization.Text("Shortcuts.Preview.Find", "Find"));
            Command(group, "AppServerFilePreviewForm", "Preview.Next", Keys.F3, UiLocalization.Text("Shortcuts.Preview.Next", "Find next"));
            Command(group, "AppServerFilePreviewForm", "Preview.Previous", Keys.Shift | Keys.F3, UiLocalization.Text("Shortcuts.Preview.Previous", "Find previous"));
            Command(group, "AppServerFilePreviewForm", "Preview.Replace", Keys.Control | Keys.H, UiLocalization.Text("Shortcuts.Preview.Replace", "Replace"));
            Command(group, "AppServerFilePreviewForm", "Preview.Line", Keys.Control | Keys.G, UiLocalization.Text("Shortcuts.Preview.Line", "Go to line"));
            Command(group, "AppServerFilePreviewForm", "Preview.Save", Keys.Control | Keys.S, UiLocalization.Text("Shortcuts.Preview.Save", "Save file"));
        }

        private void AddTools()
        {
            var group = Group(UiLocalization.Text("Shortcuts.Category.Agents", "Subagents"));
            Command(group, "SubAgentWorkbenchForm", "Agents.Delete", Keys.Delete, UiLocalization.Text("Shortcuts.Agents.Delete", "Delete agent"));
            Command(group, "SubAgentWorkbenchForm", "Agents.All", Keys.Control | Keys.Delete, UiLocalization.Text("Shortcuts.Agents.All", "Delete all agents"));
            Command(group, "SubAgentWorkbenchForm", "Refresh.SubAgentWorkbenchForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Agents", "Refresh subagents"));

            group = Group(UiLocalization.Text("Shortcuts.Category.Automations", "Automations"));
            Add(group, Native("AutomationsForm", "AutomationsForm.Button.New"));
            Add(group, Native("AutomationsForm", "AutomationsForm.Button.RunNow"));
            Add(group, Native("AutomationsForm", "AutomationsForm.Button.StopRun"));
            Add(group, Native("AutomationsForm", "AutomationsForm.Button.Details"));
            Add(group, Native("AutomationsForm", "AutomationsForm.Button.OpenThread"));
            Command(group, "AutomationsForm", "Refresh.AutomationsForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Automation", "Refresh automations"));

            group = Group(UiLocalization.Text("Shortcuts.Category.Auth", "Authentication Center"));
            Main(group, MainWindowCommand.Usage, UiLocalization.Text("Shortcuts.Usage", "Quota and usage"));
            Add(group, Native("AuthenticationCenterForm", "AuthenticationCenter.Button.Accounts"));
            Command(group, "AuthenticationCenterForm", "Providers.Up", Keys.Alt | Keys.Up, UiLocalization.Text("Shortcuts.MoveUp", "Move provider up"));
            Command(group, "AuthenticationCenterForm", "Providers.Down", Keys.Alt | Keys.Down, UiLocalization.Text("Shortcuts.MoveDown", "Move provider down"));
            Command(group, "AuthenticationCenterForm", "Refresh.AuthenticationCenterForm", Keys.F5, UiLocalization.Text("Shortcuts.Refresh.Auth", "Refresh providers"));

            group = Group(UiLocalization.Text("Shortcuts.Category.Voice", "Voice chat"));
            Add(group, Native("Main", "VoiceChat.Button.Start", UiLocalization.Text("Shortcuts.VoiceToggle", "Toggle voice chat")));
        }
    }
}
