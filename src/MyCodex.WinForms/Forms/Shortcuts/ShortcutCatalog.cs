using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutCatalog
    {
        private static readonly Regex Mnemonic = new Regex(@"(?<!&)&([A-Za-z0-9])");
        private readonly ResourceSet _resources = UiLocalization.RawResources;

        internal ShortcutCatalog()
        {
            var alternate = UiLocalization.AlternateResources;
            foreach (DictionaryEntry pair in _resources)
            {
                var id = (string)pair.Key;
                if (Canonical(id) != id || !(pair.Value is string text)) continue;
                var match = Mnemonic.Match(text);
                if (!match.Success) continue;
                string scope = NativeScope(id);
                bool menu = scope.StartsWith("Menu.", StringComparison.Ordinal);
                var key = (Keys)char.ToUpperInvariant(match.Groups[1].Value[0]);
                var name = UiLocalization.WithoutMnemonic(text).Replace("{0}", "").TrimEnd(' ', ':', '：', '.', '…');
                var other = Mnemonic.Match(alternate.GetString(id) ?? "");
                var otherKey = other.Success ? (Keys)char.ToUpperInvariant(other.Groups[1].Value[0]) : key;
                Entries.Add(id, new ShortcutEntry(id, name, scope, menu ? key : Keys.Alt | key,
                    menu ? ShortcutKind.Menu : ShortcutKind.Access, menu ? otherKey : Keys.Alt | otherKey));
            }
            AddCommands();
        }

        internal static string Canonical(string id)
        {
            if (id.StartsWith("ApprovalRequestForm.Button.", StringComparison.Ordinal) && id.Count(c => c == '.') == 3)
                return id.Substring(0, id.LastIndexOf('.') + 1) + "Generic";
            switch (id)
            {
                case "UserCenterForm.ResetQuota.Unavailable": return "UserCenterForm.ResetQuota.Available.Template";
                case "GitWorkbenchForm.Button.PushSetUpstream": return "GitWorkbenchForm.Button.Push";
                case "VoiceChat.Button.Stop": return "VoiceChat.Button.Start";
                case "MainForm.File.OpenOfficeDirectory": return "MainMenu.OpenWorkspace";
                case "MainForm.Tray.ExitTarget": return "MainForm.Tray.Exit";
                case "MainForm.SessionSettings.Menu.SessionModel.Template": return "Settings.Menu.SessionModel";
                case "MainForm.SessionSettings.Menu.SessionPermission.Template": return "Settings.Menu.SessionPermission";
                case "RuntimeFileBrowserForm.Button.SelectFolder": return "RuntimeFileBrowserForm.Button.SelectFile";
                case "RuntimeFileBrowserForm.Label.TargetFolder": return "RuntimeFileBrowserForm.Label.TargetFile";
                case "GitCommitHistoryForm.Menu.RenameCurrentBranch": return "GitCommitHistoryForm.Menu.RenameBranch";
                default: return id;
            }
        }

        // A menu mnemonic is local to the open popup. A control mnemonic belongs to the whole window.
        internal static string NativeScope(string id)
        {
            var parts = id.Split('.');
            string group = parts[0], section = parts[1], name = parts.Last();
            switch (id)
            {
                case "AuthenticationModels.Edit":
                case "AuthenticationModels.Delete":
                case "AuthenticationModels.SetDefault": return "Menu.AuthenticationModels";
                case "AuthenticationCenter.Button.Enable":
                case "AuthenticationCenter.Button.Edit":
                case "AuthenticationCenter.Button.Copy":
                case "AuthenticationCenter.Button.Delete":
                case "AuthenticationCenter.Button.Reauthenticate":
                case "AuthenticationCenter.Button.MoveUp":
                case "AuthenticationCenter.Button.MoveDown":
                case "AuthenticationCenter.Button.Usage": return "Menu.AuthenticationCenterForm";
                case "Shortcuts.AccountDelete": return "AuthenticationAccountsForm";
                case "SubAgentWorkbenchForm.Refresh":
                case "SubAgentWorkbenchForm.RecentWork": return "Menu.SubAgentWorkbenchForm";
                case "Menu.Settings":
                case "MainMenu.File":
                case "MainMenu.Account":
                case "MainMenu.Git":
                case "MainMenu.Help":
                case "MainForm.Label.Input": return "Main";
                case "MainMenu.PlanMode": return "Menu.Context";
                case "MainForm.ImportSync.Menu": return "Menu.File";
                case "MainForm.SessionMenu.CreateAutomation": return "Menu.Session";
                case "MainForm.ExitAll.Menu": return "Menu.File";
                case "Settings.Menu.SessionReset":
                case "Settings.Menu.SessionModel":
                case "Settings.Menu.SessionPermission": return "Menu.Session";
                case "Settings.Menu.HooksManagement":
                case "Settings.Menu.McpManagement":
                case "Settings.Menu.PluginManagement":
                case "Settings.Menu.SkillsManagement": return "Menu.Extensions";
                case "Settings.Menu.TargetManager": return "Menu.Targets";
                case "Shortcuts.Manager": return "Menu.Settings";
                case "MessageText.CopyImage":
                case "MessageText.ImageLink":
                case "MessageText.OpenImage": return "Menu.StructuredMessageViewerForm";
                case "SessionHistory.Unified":
                case "SessionHistory.Button.Retry": return "AuthenticationCenterForm";
            }
            if (group == "AuthenticationCenter" || group == "AuthenticationAccounts" || group == "ProviderUsage") return group + "Form";
            if (group == "Settings" || section == "SessionSettings") return "Menu.Settings";
            if (group == "MainMenu")
            {
                if (name.StartsWith("Git", StringComparison.Ordinal)) return "Menu.Git";
                if (Regex.IsMatch(name, "^(AccountServices|DeviceConnections|UserCenter|AuthenticationCenter)$")) return "Menu.Account";
                if (Regex.IsMatch(name, "^(UserManual|OfficialWebsite|JoinOfficialQqGroup|CheckUpdates|OpenLogDirectory|DonateSupport|About)$")) return "Menu.Help";
                return "Menu.File";
            }
            if (group == "MainForm" || group == "VoiceChat")
                return section == "Button" ? "Main" : section == "SessionTitle" ? "SessionTitleForm" : "Menu." + section;
            if (group == "GitWorkbenchForm" && name.Contains("Worktree")) return "Menu.Worktrees";
            if (group == "GitCommitHistoryForm" && section == "Menu" &&
                (name.Contains("Branch") || name.Contains("Current") || name.Contains("Upstream") || name == "Fetch"))
                return "Menu.Branches";
            if (section == "Menu" || section == "Context" || section == "Attachment") return "Menu." + group;
            if (parts.Length > 3 && (section.EndsWith("Dialog", StringComparison.Ordinal) || section.EndsWith("Form", StringComparison.Ordinal))) return group + "." + section;
            return group;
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
                case "Menu.Worktrees": return UiLocalization.Text("Shortcuts.Worktrees", "Git worktree menu");
                case "Menu.Branches": return UiLocalization.Text("Shortcuts.Branches", "Git branch menu");
                case "Menu.Settings": return UiLocalization.Text("Shortcuts.Settings", "Settings menu");
                case "Menu.Context": return UiLocalization.Text("Shortcuts.Context", "Message menu");
                case "Menu.Workspace": return UiLocalization.Text("Shortcuts.WorkspaceMenu", "Workspace menu");
                case "Menu.Session": return UiLocalization.Text("Shortcuts.SessionMenu", "Session menu");
            }
            bool menu = scope.StartsWith("Menu.", StringComparison.Ordinal);
            string id = menu ? scope.Substring(5) : scope;
            string title;
            switch (id)
            {
                case "AuthenticationUsage": title = UiLocalization.Text("Shortcuts.Location.AuthenticationUsage", "Usage settings"); break;
                case "AuthenticationAdvanced": title = UiLocalization.Text("Shortcuts.Location.AuthenticationAdvanced", "Advanced provider settings"); break;
                case "Common": title = UiLocalization.Text("Shortcuts.Location.Common", "Common dialogs"); break;
                case "GitConfigValueForm": title = UiLocalization.Text("Shortcuts.Location.GitConfigValueForm", "Git identity"); break;
                case "McpServerSettingsForm": title = UiLocalization.Text("Shortcuts.Location.McpServerSettingsForm", "MCP server settings"); break;
                case "AuthenticationContext": title = UiLocalization.Text("Shortcuts.Location.AuthenticationContext", "Context settings"); break;
                case "GitRemoteEditForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteEditForm", "Edit remote"); break;
                case "AutomationEditForm": title = UiLocalization.Text("Shortcuts.Location.AutomationEditForm", "Edit automation"); break;
                case "AppServerFilePreviewForm": title = UiLocalization.Text("Shortcuts.Location.AppServerFilePreviewForm", "File preview and editor"); break;
                case "AuthenticationCenterForm": title = UiLocalization.Text("Shortcuts.Location.AuthenticationCenterForm", "Authentication Center"); break;
                case "AuthenticationModels": title = UiLocalization.Text("Shortcuts.Location.AuthenticationModels", "Model list"); break;
                case "GitSshKeyForm": title = UiLocalization.Text("Shortcuts.Location.GitSshKeyForm", "Git SSH key"); break;
                case "SkillEditForm": title = UiLocalization.Text("Shortcuts.Location.SkillEditForm", "Edit skill"); break;
                case "GitHubRepositoryDetailsForm": title = UiLocalization.Text("Shortcuts.Location.GitHubRepositoryDetailsForm", "GitHub repository details"); break;
                case "Automation": title = UiLocalization.Text("Shortcuts.Location.Automation", "Automation"); break;
                case "McpApplicationChoiceForm": title = UiLocalization.Text("Shortcuts.Location.McpApplicationChoiceForm", "MCP clients"); break;
                case "GitHubReleaseDetailsForm": title = UiLocalization.Text("Shortcuts.Location.GitHubReleaseDetailsForm", "GitHub releases"); break;
                case "Aggregation": title = UiLocalization.Text("Shortcuts.Location.Aggregation", "Aggregated provider"); break;
                case "AuthenticationLogin": title = UiLocalization.Text("Shortcuts.Location.AuthenticationLogin", "Sign in"); break;
                case "SessionTitleForm": title = UiLocalization.Text("Shortcuts.Location.SessionTitleForm", "Session title"); break;
                case "MessageText": title = UiLocalization.Text("Shortcuts.Location.MessageText", "Message actions"); break;
                case "AppServerFileBrowserForm.NameDialog": title = UiLocalization.Text("Shortcuts.Location.AppServerFileBrowserForm.NameDialog", "New file or folder"); break;
                case "VoiceSettings": title = UiLocalization.Text("Shortcuts.Location.VoiceSettings", "Voice settings"); break;
                case "AuthenticationKeyValue": title = UiLocalization.Text("Shortcuts.Location.AuthenticationKeyValue", "Key and value"); break;
                case "PermissionSettingsForm": title = UiLocalization.Text("Shortcuts.Location.PermissionSettingsForm", "Permission settings"); break;
                case "CommandDefinitionEditForm": title = UiLocalization.Text("Shortcuts.Location.CommandDefinitionEditForm", "Edit command"); break;
                case "PluginSkillPreviewForm": title = UiLocalization.Text("Shortcuts.Location.PluginSkillPreviewForm", "Plugin skill details"); break;
                case "GitRemoteAccountsForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteAccountsForm", "Git remote accounts"); break;
                case "AuthenticationAccountsForm": title = UiLocalization.Text("Shortcuts.Location.AuthenticationAccountsForm", "Saved accounts"); break;
                case "GitHubDiscussionForm": title = UiLocalization.Text("Shortcuts.Location.GitHubDiscussionForm", "GitHub discussion"); break;
                case "ProviderUsageForm": title = UiLocalization.Text("Shortcuts.Location.ProviderUsageForm", "Provider usage"); break;
                case "GitHubRepositoryCreateForm": title = UiLocalization.Text("Shortcuts.Location.GitHubRepositoryCreateForm", "Create GitHub repository"); break;
                case "SubAgentWorkbenchForm": title = UiLocalization.Text("Shortcuts.Location.SubAgentWorkbenchForm", "Subagents"); break;
                case "StructuredMessageViewerForm": title = UiLocalization.Text("Shortcuts.Location.StructuredMessageViewerForm", "Message details"); break;
                case "GitRemoteRepositoriesForm.MetadataForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteRepositoriesForm.MetadataForm", "Repository description"); break;
                case "GitRemoteRepositoriesForm.VisibilityForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteRepositoriesForm.VisibilityForm", "Repository visibility"); break;
                case "GitRemoteRepositoriesForm.DefaultBranchForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteRepositoriesForm.DefaultBranchForm", "Default branch"); break;
                case "GitRemoteRepositoriesForm.RenameForm": title = UiLocalization.Text("Shortcuts.Location.GitRemoteRepositoriesForm.RenameForm", "Rename repository"); break;
                case "Attachment": title = UiLocalization.Text("Shortcuts.Location.Attachment", "Attachments"); break;
                case "Tray": title = UiLocalization.Text("Shortcuts.Location.Tray", "Tray"); break;
                case "Log": title = UiLocalization.Text("Shortcuts.Location.Log", "Log"); break;
                case "Activity": title = UiLocalization.Text("Shortcuts.Location.Activity", "Activity"); break;
                case "Goal": title = UiLocalization.Text("Shortcuts.Location.Goal", "Session goal"); break;
                case "ImportSync": title = UiLocalization.Text("Shortcuts.Location.ImportSync", "Import and sync"); break;
                case "ChatHistoryListBox": title = UiLocalization.Text("Shortcuts.Location.ChatHistoryListBox", "Messages"); break;
                case "ChatWorkbenchControl": title = UiLocalization.Text("Shortcuts.Location.ChatWorkbenchControl", "Session attachments"); break;
                default:
                    title = _resources.GetString(id + ".Title") ?? _resources.GetString("MainMenu." + id)
                        ?? _resources.GetString("Settings.Menu." + id) ?? id;
                    break;
            }
            title = UiLocalization.WithoutMnemonic(title).Replace("{0}", "").TrimEnd(' ', ':', '：', '-');
            return menu ? string.Format(UiLocalization.Text("Shortcuts.MenuName", "{0} menu"), title) : title;
        }

        partial void AddCommands();
    }
}
