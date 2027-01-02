using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MyCodex.Application.Tests.SourceGuards;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class FormMnemonicResourceTests
    {
        private static readonly Regex MnemonicPattern = new Regex(@"\(&(?<key>[A-Za-z0-9])\)", RegexOptions.Compiled);

        [Category(SourceGuardCategory.Assets)]
        [TestCase("ShortcutManagerForm", new[]
        {
            "Shortcuts.Profile", "Shortcuts.Scope", "Shortcuts.Manage", "Shortcuts.Search",
            "Shortcuts.Record", "Shortcuts.ResetDefault", "Common.OK", "Common.Cancel"
        })]
        [TestCase("ShortcutProfileMenu", new[]
        {
            "Shortcuts.New", "Shortcuts.Duplicate", "Shortcuts.Rename", "Shortcuts.DeleteProfile",
            "Shortcuts.Import", "Shortcuts.Export"
        })]
        [TestCase("ShortcutActionMenu", new[]
        {
            "Shortcuts.Record", "Shortcuts.Clear", "Shortcuts.Reset", "Shortcuts.Details",
            "Shortcuts.ResetCategory", "Shortcuts.ResetAll"
        })]
        [TestCase("WorkspaceContextMenu", new[]
        {
            "MainForm.Workspace.New", "MainForm.Workspace.OpenWsl", "MainForm.Workspace.AppServerFiles",
            "MainForm.Workspace.Directories", "MainForm.Workspace.ProjectInstructions", "MainForm.Workspace.CreateAutomation",
            "MainForm.ImportSync.Menu", "MainForm.Workspace.RestoreArchivedThreads", "MainForm.Workspace.ShowHistoricalRepo",
            "MainForm.Workspace.Delete", "MainForm.Workspace.Archive"
        })]
        [TestCase("AppUpdateDownloadForm", new[]
        {
            "TargetExitAllForm.Button.Update", "Common.Cancel"
        })]
        [TestCase("WorkspaceDirectoriesForm", new[]
        {
            "WorkspaceDirectories.Button.Add", "WorkspaceDirectories.Button.Remove", "Common.OK", "Common.Cancel"
        })]
        [TestCase("GuardianDeniedActionApprovalForm", new[]
        {
            "GuardianDeniedActionApprovalForm.Button.Approve",
            "Common.Cancel"
        })]
        [TestCase("ReviewStartForm", new[]
        {
            "ReviewStartForm.Label.Target",
            "ReviewStartForm.Label.Mode",
            "ReviewStartForm.Label.Branch",
            "ReviewStartForm.Label.Commit",
            "ReviewStartForm.Label.Instructions",
            "ReviewStartForm.Button.Start",
            "ReviewStartForm.Button.Cancel"
        })]
        [TestCase("GitCloneForm", new[]
        {
            "GitCloneForm.Label.RepositoryUrl",
            "GitCloneForm.Label.TargetParent",
            "GitCloneForm.Label.TargetFolder",
            "GitCloneForm.Button.RefreshRepositories",
            "GitCloneForm.Button.Browse",
            "GitCloneForm.Button.Clone",
            "GitCloneForm.Button.CancelClone",
            "GitCloneForm.Button.CopyOutput",
            "GitCloneForm.Button.OpenWorkspace",
            "GitCloneForm.Button.OpenGitWorkbench",
            "GitCloneForm.Check.RecurseSubmodules",
            "GitCloneForm.Check.UseSshCloneUrl"
        })]
        [TestCase("ActivitySettingsForm", new[]
        {
            "Common.OK", "Common.Cancel",
            "ActivitySettingsForm.Check.Thinking",
            "ActivitySettingsForm.Check.Plan",
            "ActivitySettingsForm.Check.Tool",
            "ActivitySettingsForm.Check.Hook",
            "ActivitySettingsForm.Check.Command",
            "ActivitySettingsForm.Check.File",
            "ActivitySettingsForm.Check.Notice",
            "ActivitySettingsForm.Check.Error",
            "ActivitySettingsForm.Check.Approval",
            "ActivitySettingsForm.Check.Account",
            "ActivitySettingsForm.Check.ProtocolNotice",
            "ActivitySettingsForm.Check.ProtocolWarning",
            "ActivitySettingsForm.Check.ClearOnNewTurn"
        })]
        [TestCase("NotificationSettingsForm", new[]
        {
            "Common.OK", "Common.Cancel",
            "NotificationSettingsForm.Check.TurnCompletedSound",
            "NotificationSettingsForm.Check.SubAgentTurnCompletedSound",
            "NotificationSettingsForm.Check.ApprovalRequestSound",
            "NotificationSettingsForm.Check.SendMessageSound"
        })]
        [TestCase("GitWorkbenchForm", new[]
        {
            "GitWorkbenchForm.Label.CommitSubject",
            "GitWorkbenchForm.Label.CommitBody",
            "GitWorkbenchForm.Button.Initialize",
            "GitWorkbenchForm.Button.Refresh",
            "GitWorkbenchForm.Button.Fetch",
            "GitWorkbenchForm.Button.Pull",
            "GitWorkbenchForm.Button.ContinueSequencer",
            "GitWorkbenchForm.Button.AbortSequencer",
            "GitWorkbenchForm.Button.SkipSequencer",
            "GitWorkbenchForm.Button.Commit",
            "GitWorkbenchForm.Button.Push",
            "GitWorkbenchForm.Button.Publish",
            "GitWorkbenchForm.Button.Remotes",
            "GitWorkbenchForm.Button.BranchesAndCommits",
            "GitWorkbenchForm.Button.Stashes"
        })]
        [TestCase("GitRemoteManagementForm", new[]
        {
            "GitRemoteManagementForm.Button.Refresh",
            "GitRemoteManagementForm.Button.Add",
            "GitRemoteManagementForm.Button.Edit",
            "GitRemoteManagementForm.Button.Delete",
            "GitRemoteManagementForm.Button.CopyName",
            "GitRemoteManagementForm.Button.CopyFetchUrl",
            "GitRemoteManagementForm.Button.CopyPushUrl"
        })]
        [TestCase("GitRemoteEditForm", new[]
        {
            "GitRemoteEditForm.Label.Name",
            "GitRemoteEditForm.Label.FetchUrl",
            "GitRemoteEditForm.Label.PushUrl",
            "GitRemoteEditForm.Button.Save",
            "GitRemoteEditForm.Button.Cancel"
        })]
        [TestCase("GitCommitMessageEditForm", new[]
        {
            "GitCommitMessageEditForm.Button.OK",
            "GitCommitMessageEditForm.Button.Cancel"
        })]
        [TestCase("AppServerFileBrowserForm.NameDialog", new[]
        {
            "AppServerFileBrowserForm.NameDialog.Label.Name",
            "AppServerFileBrowserForm.NameDialog.Button.Create",
            "AppServerFileBrowserForm.NameDialog.Button.Cancel"
        })]
        [TestCase("GitUpstreamEditForm", new[]
        {
            "GitUpstreamEditForm.Label.Branch",
            "GitUpstreamEditForm.Label.Upstream",
            "GitUpstreamEditForm.Button.Save",
            "GitUpstreamEditForm.Button.Cancel"
        })]
        [TestCase("GitCommitHistoryForm", new[]
        {
            "GitCommitHistoryForm.Label.HistoryRef",
            "GitCommitHistoryForm.Button.Refresh",
            "GitCommitHistoryForm.Button.LoadDetails"
        })]
        [TestCase("GitBranchIntegrateForm", new[]
        {
            "GitBranchIntegrateForm.Label.CurrentBranch",
            "GitBranchIntegrateForm.Label.TargetBranch",
            "GitBranchIntegrateForm.Label.Comparison",
            "GitBranchIntegrateForm.Label.Mode",
            "GitBranchIntegrateForm.Check.FetchFirst",
            "GitBranchIntegrateForm.Button.Start",
            "GitBranchIntegrateForm.Button.Cancel"
        })]
        [TestCase("GitRemoteRepositoriesForm", new[]
        {
            "GitRemoteRepositoriesForm.Label.Visibility",
            "GitRemoteRepositoriesForm.CheckBox.OnlyForks",
            "GitRemoteRepositoriesForm.CheckBox.OnlyArchived",
            "GitRemoteRepositoriesForm.Label.Filter",
            "GitRemoteRepositoriesForm.Button.Refresh",
            "GitRemoteRepositoriesForm.Button.CreateRepository"
        })]
        [TestCase("GitEnvironmentForm", new[]
        {
            "GitEnvironmentForm.Button.Refresh",
            "GitEnvironmentForm.Button.SetName",
            "GitEnvironmentForm.Button.SetEmail",
            "GitEnvironmentForm.Button.CopySummary",
            "GitEnvironmentForm.Button.CopyDetails"
        })]
        [TestCase("AuthenticationBootstrapForm", new[]
        {
            "AuthenticationBootstrapForm.Button.ChatGpt",
            "AuthenticationBootstrapForm.Button.DeviceCode",
            "AuthenticationBootstrapForm.Button.ApiKey",
            "AuthenticationBootstrapForm.Button.Refresh",
            "AuthenticationBootstrapForm.Button.CancelLogin"
        })]
        [TestCase("BrowserControlOptionsPage.Install", new[]
        {
            "BrowserControl.Enabled", "BrowserControl.InstallEdge", "BrowserControl.InstallChrome"
        })]
        [TestCase("BrowserControlOptionsPage.Manage", new[]
        {
            "BrowserControl.Enabled", "BrowserControl.ManageEdge", "BrowserControl.ManageChrome"
        })]
        [TestCase("BrowserControlOptionsPage.Check", new[]
        {
            "BrowserControl.Enabled", "BrowserControl.CheckEdge", "BrowserControl.CheckChrome"
        })]
        [TestCase("PluginManagementForm", new[]
        {
            "PluginManagementForm.Button.Refresh",
            "PluginManagementForm.Button.SearchMarket",
            "PluginManagementForm.Button.RegisterMarketplace",
            "PluginManagementForm.Button.Install",
            "PluginManagementForm.Button.Uninstall",
            "PluginManagementForm.Button.OpenAuth",
            "PluginManagementForm.Button.OpenFolder"
        })]
        [TestCase("PluginDetailsForm", new[]
        {
            "PluginDetailsForm.Button.PreviewSkill"
        })]
        [TestCase("PluginSkillPreviewForm", new[]
        {
            "PluginSkillPreviewForm.Button.OK"
        })]
        [TestCase("SkillsManagementForm", new[]
        {
            "SkillsManagementForm.Button.Refresh",
            "SkillsManagementForm.Button.New",
            "SkillsManagementForm.Button.Edit",
            "SkillsManagementForm.Button.Enable",
            "SkillsManagementForm.Button.Disable",
            "SkillsManagementForm.Button.OpenFolder",
            "SkillsManagementForm.Button.Errors"
        })]
        [TestCase("ProjectTrustForm", new[] { "ProjectTrust.Button.Trust", "ProjectTrust.Button.Later" })]
        [TestCase("SessionTitleForm", new[] { "ProjectTrust.Button.CreateSession", "ProjectTrust.Button.CreateOnly", "SessionTitleForm.Button.Cancel" })]
        [TestCase("HookReviewForm", new[]
        {
            "HookReviewForm.Button.TrustAll",
            "HookReviewForm.Button.Manage",
            "HookReviewForm.Button.Later"
        })]
        [TestCase("HooksManagementForm", new[]
        {
            "HooksManagementForm.Button.Refresh",
            "HooksManagementForm.Button.Trust",
            "HooksManagementForm.Button.Revoke",
            "HooksManagementForm.Button.Enable",
            "HooksManagementForm.Button.Disable",
            "HooksManagementForm.Button.OpenSource",
            "HooksManagementForm.Button.New",
            "HooksManagementForm.Button.Delete"
        })]
        [TestCase("HookEditForm", new[]
        {
            "HookEditForm.Label.Location",
            "HookEditForm.Label.Event",
            "HookEditForm.Label.Matcher",
            "HookEditForm.Label.Type",
            "HookEditForm.Label.Command",
            "HookEditForm.Label.Server",
            "HookEditForm.Label.Tool",
            "HookEditForm.Label.Timeout",
            "HookEditForm.Label.StatusMessage",
            "Common.OK",
            "Common.Cancel"
        })]
        [TestCase("McpManagementForm", new[]
        {
            "McpManagementForm.Button.Refresh",
            "McpManagementForm.Button.Add",
            "McpManagementForm.Button.Settings",
            "McpManagementForm.Button.AdvancedDiagnostics",
            "McpManagementForm.Button.Login",
            "McpManagementForm.Button.Enable",
            "McpManagementForm.Button.Disable",
            "McpManagementForm.Button.Delete",
            "McpManagementForm.Native.Applications",
            "McpManagementForm.Native.Reload"
        })]
        [TestCase("ThreadImportForm", new[]
        {
            "ThreadImportForm.Button.Refresh",
            "ThreadImportForm.Button.SelectAll",
            "ThreadImportForm.Button.ClearSelection",
            "ThreadImportForm.Button.CurrentWorkspace",
            "ThreadImportForm.Button.Import"
        })]
        [TestCase("ThreadAssociationForm", new[]
        {
            "ThreadAssociationForm.Label.Filter",
            "ThreadAssociationForm.Button.Refresh",
            "ThreadAssociationForm.Button.SelectAll",
            "ThreadAssociationForm.Button.ClearSelection",
            "ThreadAssociationForm.Button.Associate"
        })]
        [TestCase("ExternalAgentConfigImportForm", new[]
        {
            "ExternalAgentConfigImportForm.Option.IncludeHome",
            "ExternalAgentConfigImportForm.Option.CurrentWorkspace",
            "ExternalAgentConfigImportForm.Button.Detect",
            "ExternalAgentConfigImportForm.Button.SelectAll",
            "ExternalAgentConfigImportForm.Button.ClearSelection",
            "ExternalAgentConfigImportForm.Button.Import"
        })]
        [TestCase("MainForm.Account", new[]
        {
            "MainMenu.AccountServices",
            "MainMenu.DeviceConnections",
            "MainMenu.UserCenter",
            "MainMenu.AuthenticationCenter"
        })]
        [TestCase("TargetManagerForm", new[]
        {
            "TargetManagerForm.Button.Refresh",
            "TargetManagerForm.Button.AddWsl",
            "TargetManagerForm.Button.AddSsh",
            "TargetManagerForm.Button.Edit",
            "TargetManagerForm.Removal.Button.Remove"
        })]
        [TestCase("TargetSettingsForm.Wsl", new[]
        {
            "TargetSettingsForm.Label.Name",
            "TargetSettingsForm.Button.RefreshDistributions",
            "WslAppServerSettingsForm.Button.Detect",
            "TargetSettingsForm.Button.Save",
        })]
        [TestCase("TargetSettingsForm.Windows", new[]
        {
            "TargetSettingsForm.Label.Name",
            "WslAppServerSettingsForm.Button.BrowseCustom",
            "WslAppServerSettingsForm.WindowsSandbox.Button.Detect",
            "WslAppServerSettingsForm.WindowsSandbox.Button.Setup",
            "TargetSettingsForm.Button.Save",
        })]
        [TestCase("TargetSettingsForm.Ssh", new[]
        {
            "TargetSettingsForm.Label.Name",
            "WslAppServerSettingsForm.Button.BrowseRemotePrivateKey",
            "WslAppServerSettingsForm.Button.Detect",
            "TargetSettingsForm.Button.Save",
        })]
        [TestCase("WslAppServerSettingsForm.WindowsSandbox", new[]
        {
            "WslAppServerSettingsForm.WindowsSandbox.Button.Detect",
            "WslAppServerSettingsForm.WindowsSandbox.Button.Setup"
        })]
        [TestCase("RuntimeFileBrowserForm", new[]
        {
            "RuntimeFileBrowserForm.Label.Address",
            "RuntimeFileBrowserForm.Label.TargetFolder",
            "RuntimeFileBrowserForm.Button.Go",
            "RuntimeFileBrowserForm.Button.Home",
            "RuntimeFileBrowserForm.Button.Up",
            "RuntimeFileBrowserForm.Button.Refresh",
            "RuntimeFileBrowserForm.Button.SelectFolder"
        })]
        [TestCase("AppServerFileBrowserForm", new[]
        {
            "AppServerFileBrowserForm.Label.Address",
            "AppServerFileBrowserForm.Label.Search",
            "AppServerFileBrowserForm.Button.Home",
            "AppServerFileBrowserForm.Button.Up",
            "AppServerFileBrowserForm.Button.Refresh",
            "AppServerFileBrowserForm.Button.Search",
            "AppServerFileBrowserForm.Menu.NewFolder",
            "AppServerFileBrowserForm.Menu.NewFile",
            "AppServerFileBrowserForm.Menu.Delete",
            "AppServerFileBrowserForm.Menu.Paste",
            "AppServerFileBrowserForm.Button.Preview",
            "AppServerFileBrowserForm.Button.Copy",
            "AppServerFileBrowserForm.Button.CopyPath",
            "AppServerFileBrowserForm.Button.Attach"
        })]
        [TestCase("AppServerFilePreviewForm", new[]
        {
            "AppServerFilePreviewForm.Button.Reload",
            "AppServerFilePreviewForm.Button.Save",
            "AppServerFilePreviewForm.Button.FindPrevious",
            "AppServerFilePreviewForm.Button.FindNext",
            "AppServerFilePreviewForm.Button.Replace",
            "AppServerFilePreviewForm.Button.ReplaceAll",
            "AppServerFilePreviewForm.Button.GoToLine"
        })]
        [TestCase("LocalSessionDeleteConfirmationForm", new[]
        {
            "Common.Cancel",
            "LocalSessionDeleteConfirmationForm.Check.DeleteLocalHistory",
            "LocalSessionDeleteConfirmationForm.Button.Delete"
        })]
        [TestCase("ApprovalRequestForm.GenericButtons", new[]
        {
            "ApprovalRequestForm.Button.AllowOnce.Generic",
            "ApprovalRequestForm.Button.AllowForSession.Generic",
            "ApprovalRequestForm.Button.Decline.Generic"
        })]
        [TestCase("AsyncInputRequestForm", new[]
        {
            "AsyncInputForm.Button.Send",
            "AsyncInputForm.Button.Ignore",
            "AsyncInputForm.Button.Later"
        })]
        [TestCase("MainForm.PendingAsyncInput", new[]
        {
            "MainMenu.File", "Menu.Settings", "MainMenu.Git", "MainMenu.Account", "MainMenu.Help",
            "MainForm.Button.DiffWorkbench", "MainForm.Button.Command", "MainForm.Button.NewWorkspace",
            "MainForm.Button.NewSession",
            "MainForm.Button.Attach",
            "MainForm.Button.Send",
            "MainForm.Button.Stop",
            "MainForm.Button.PendingAsyncInput.Template",
            "VoiceChat.Button.Start"
        })]
        [TestCase("OptionsForm.VoiceChat", new[]
        {
            "VoiceSettings.Label.TalkKey",
            "VoiceSettings.Label.TalkMode",
            "VoiceSettings.Label.Voice",
            "VoiceSettings.Label.Pace",
            "VoiceSettings.Label.Volume",
            "VoiceSettings.Button.Preview",
            "Common.OK",
            "Common.Cancel"
        })]
        [TestCase("Settings.Menu", new[]
        {
            "MainForm.SessionSettings.Menu.DefaultModel.Template",
            "MainForm.SessionSettings.Menu.DefaultPermission.Template",
            "Settings.Menu.Options", "Shortcuts.Manager",
            "Settings.Menu.Targets",
            "Settings.Menu.Extensions"
        })]
        [TestCase("ApprovalRequestForm.DeleteButtons", new[]
        {
            "ApprovalRequestForm.Button.AllowOnce.Delete",
            "ApprovalRequestForm.Button.AllowForSession.Delete",
            "ApprovalRequestForm.Button.Decline.Delete"
        })]
        [TestCase("ApprovalRequestForm.WriteButtons", new[]
        {
            "ApprovalRequestForm.Button.AllowOnce.Write",
            "ApprovalRequestForm.Button.AllowForSession.Write",
            "ApprovalRequestForm.Button.Decline.Write"
        })]
        [TestCase("ApprovalRequestForm.ModifyButtons", new[]
        {
            "ApprovalRequestForm.Button.AllowOnce.Modify",
            "ApprovalRequestForm.Button.AllowForSession.Modify",
            "ApprovalRequestForm.Button.Decline.Modify"
        })]
        [TestCase("ApprovalRequestForm.MoveButtons", new[]
        {
            "ApprovalRequestForm.Button.AllowOnce.Move",
            "ApprovalRequestForm.Button.AllowForSession.Move",
            "ApprovalRequestForm.Button.Decline.Move"
        })]
        [TestCase("PlanExecutionPromptForm", new[]
        {
            "PlanExecutionPromptForm.Option.Execute",
            "PlanExecutionPromptForm.Option.ContinuePlanning"
        })]
        [TestCase("AutomationsForm", new[]
        {
            "AutomationsForm.Button.New",
            "AutomationsForm.Button.RunNow",
            "AutomationsForm.Button.Details",
            "AutomationsForm.Button.OpenThread",
            "AutomationsForm.Button.StopRun"
        })]
        [TestCase("AutomationEditForm", new[]
        {
            "AutomationEditForm.Label.Model", "AutomationEditForm.Label.ReasoningEffort",
            "AutomationEditForm.Label.ApprovalMode", "Common.OK", "Common.Cancel",
            "AutomationEditForm.Label.Name",
            "AutomationEditForm.Label.Kind",
            "AutomationEditForm.Label.ScheduleKind",
            "AutomationEditForm.Label.Interval",
            "AutomationEditForm.Label.Time",
            "AutomationEditForm.Label.DayOfWeek",
            "AutomationEditForm.Label.Prompt",
            "AutomationEditForm.Button.InsertPlugin",
            "AutomationEditForm.Button.InsertSkill",
            "AutomationEditForm.Button.RemoveInput",
            "AutomationEditForm.Check.AutoArchive"
        })]
        [TestCase("AutomationRunDetailsForm", new[]
        {
            "AutomationRunDetailsForm.Button.Refresh",
            "AutomationRunDetailsForm.Button.OpenThread",
            "AutomationRunDetailsForm.Button.OpenWorkspace",
        })]
        [TestCase("GitHubStoreForm", new[]
        {
            "GitHubStoreForm.Check.ShowAdvanced", "GitHubStoreForm.Label.License",
            "GitHubStoreForm.Label.MinStars", "GitHubStoreForm.Label.MaxStars",
            "GitHubStoreForm.Label.MinForks", "GitHubStoreForm.Label.MaxForks",
            "GitHubStoreForm.Label.MinOpenIssues", "GitHubStoreForm.Label.MaxOpenIssues",
            "GitHubStoreForm.Label.Keyword",
            "GitHubStoreForm.Label.Language",
            "GitHubStoreForm.Label.Topic",
            "GitHubStoreForm.Label.Sort",
            "GitHubStoreForm.Label.Limit",
            "GitHubStoreForm.Button.Search",
            "GitHubStoreForm.Check.PublicOnly"
        })]
        [TestCase("GitHubCommentForm", new[]
        {
            "GitHubCommentForm.Label.Body",
            "GitHubCommentForm.Button.OK",
            "GitHubCommentForm.Button.Cancel"
        })]
        [TestCase("GitHubDiscussionForm", new[]
        {
            "GitHubDiscussionForm.Button.Refresh",
            "GitHubDiscussionForm.Button.Comment"
        })]
        [TestCase("GitHubReleaseDetailsForm", new[]
        {
            "GitHubReleaseDetailsForm.Button.Refresh"
        })]
        [TestCase("GitHubRepositoryDetailsForm", new[]
        {
            "GitHubRepositoryDetailsForm.Button.Refresh"
        })]
        [TestCase("GitHubIssueCreateForm", new[]
        {
            "GitHubIssueCreateForm.Label.Title", "GitHubIssueCreateForm.Label.Body",
            "GitHubIssueCreateForm.Button.OK",
            "GitHubIssueCreateForm.Button.Cancel"
        })]
        [TestCase("GitHubPullRequestCreateForm", new[]
        {
            "GitHubPullRequestCreateForm.Label.Title", "GitHubPullRequestCreateForm.Label.BaseBranch",
            "GitHubPullRequestCreateForm.Label.Body",
            "GitHubPullRequestCreateForm.Button.OK",
            "GitHubPullRequestCreateForm.CheckBox.Draft",
            "GitHubPullRequestCreateForm.Button.Cancel"
        })]
        [TestCase("ScreenReaderSettingsForm.Options", new[]
        {
            "Common.OK", "Common.Cancel",
            "ScreenReaderSettingsForm.Option.ManualBrowseUseMainChannel"
        })]
        [TestCase("StartupModeOnboardingForm", new[]
        {
            "StartupModeOnboardingForm.Option.OfficeMode",
            "StartupModeOnboardingForm.Option.CodingMode"
        })]
        [TestCase("OptionsForm.FontScale", new[] { "OptionsForm.Label.UiFontScale", "Common.OK", "Common.Cancel" })]
        [TestCase("OptionsForm.Office", new[]
        {
            "Common.Browse",
            "OptionsForm.Button.RestoreDefaultOfficeRootPath",
            "OptionsForm.Button.OfficeCliRefresh",
            "OptionsForm.Button.OfficeCliInstall",
            "OptionsForm.Button.OfficeCliUninstall"
        })]
        [TestCase("AuthenticationUsageForm", new[]
        {
            "AuthenticationUsage.Enabled", "AuthenticationUsage.Template", "AuthenticationUsage.BaseUrl", "AuthenticationUsage.ApiKey",
            "AuthenticationUsage.ClearApiKey", "AuthenticationUsage.AccessToken", "AuthenticationUsage.ClearAccessToken", "AuthenticationUsage.UserId",
            "AuthenticationUsage.Timeout", "AuthenticationUsage.Interval", "AuthenticationUsage.Code", "AuthenticationUsage.Save",
            "AuthenticationUsage.ZhipuTeam", "AuthenticationUsage.TeamOrganizationId", "AuthenticationUsage.TeamProjectId",
            "AuthenticationUsage.AccessKeyId", "AuthenticationUsage.SecretAccessKey", "AuthenticationUsage.ClearAccessKey"
        })]
        [TestCase("ProviderUsageForm", new[] { "UserCenterForm.Button.Refresh", "ProviderUsage.Button.Settings" })]
        [TestCase("AuthenticationCenterForm", new[]
        {
            "AuthenticationCenter.Button.Add", "AuthenticationCenter.Button.Edit",
            "AuthenticationCenter.Button.Copy", "AuthenticationCenter.Button.Delete",
            "AuthenticationCenter.Button.Refresh",
            "AuthenticationCenter.Button.Enable", "AuthenticationCenter.Button.RetryConnection", "AuthenticationCenter.Button.Reauthenticate", "AuthenticationCenter.Button.Accounts",
            "AuthenticationCenter.Button.MoveUp", "AuthenticationCenter.Button.MoveDown", "AuthenticationCenter.Button.Usage",
            "SessionHistory.Unified", "SessionHistory.Button.Retry"
        })]
        [TestCase("AuthenticationLoginControl", new[]
        {
            "AuthenticationProviderEdit.Label.Name", "AuthenticationLogin.Start", "AuthenticationLogin.DeviceFallback", "AuthenticationAccounts.Copy", "AuthenticationAccounts.Open",
            "AuthenticationProviderEdit.Button.Config", "AuthenticationContext.Window", "AuthenticationContext.Limit",
            "AuthenticationLogin.Cancel", "AuthenticationLogin.UseSaved", "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationAccountsForm", new[]
        {
            "AuthenticationSavedAccounts.Select", "AuthenticationCenter.Button.Delete", "AuthenticationCenter.Button.Refresh"
        })]
        [TestCase("AuthenticationProviderSinglePage", new[]
        {
            "AuthenticationContext.Remote", "AuthenticationProviderEdit.Button.Config", "AuthenticationContext.Window", "AuthenticationContext.Limit",
            "AuthenticationProviderEdit.Label.Name", "AuthenticationProviderEdit.Label.UpstreamFormat",
            "AuthenticationProviderEdit.Label.Url", "AuthenticationProviderEdit.Label.Key", "AuthenticationProviderEdit.ClearKey",
            "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel",
            "AuthenticationModels.Fetch", "AuthenticationModels.Add",
            "AuthenticationAdvanced.FullUrl", "AuthenticationAdvanced.Auth", "AuthenticationAdvanced.Max", "AuthenticationAdvanced.Environment",
            "AuthenticationAdvanced.Agent", "AuthenticationAdvanced.Cache", "AuthenticationAdvanced.Thinking", "AuthenticationAdvanced.Effort",
            "AuthenticationAdvanced.EffortParameter", "AuthenticationAdvanced.Headers", "AuthenticationAdvanced.Body", "AuthenticationAdvanced.Query",
            "AuthenticationAdvanced.ThinkingParameter", "AuthenticationAdvanced.EffortMode", "AuthenticationAdvanced.Impersonate", "AuthenticationQuery.Add"
        })]
        [TestCase("AuthenticationProviderEditForm", new[]
        {
            "AuthenticationProviderEdit.Label.Name", "AuthenticationProviderEdit.Label.UpstreamFormat",
            "AuthenticationProviderEdit.Label.Url",
            "AuthenticationProviderEdit.Label.Key", "AuthenticationProviderEdit.ClearKey",
            "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationSessionHistoryConfirmForm", new[] { "Common.OK", "Common.Cancel" })]
        [TestCase("AuthenticationEditorConflictForm", new[]
        {
            "AuthenticationConflict.KeepMine", "AuthenticationConflict.KeepTheirs", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationProviderSelectionForm", new[]
        {
            "AuthenticationProviderSelection.Next", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationModelEditForm", new[]
        {
            "AuthenticationModel.Name", "AuthenticationModel.Id", "AuthenticationModel.Context", "AuthenticationModel.Levels",
            "AuthenticationModel.Default", "AuthenticationModel.Parallel", "AuthenticationModel.Save", "AuthenticationModel.Cancel"
        })]
        [TestCase("AuthenticationKeyValueEditForm.Query", new[]
        {
            "AuthenticationQuery.Name", "AuthenticationQuery.Value", "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationKeyValueEditForm.Typed", new[]
        {
            "AuthenticationKeyValue.Name", "AuthenticationKeyValue.Value", "AuthenticationKeyValue.Type",
            "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("AuthenticationAdvancedControl", new[]
        {
            "AuthenticationAdvanced.FullUrl", "AuthenticationAdvanced.Auth", "AuthenticationAdvanced.Max", "AuthenticationAdvanced.Environment",
            "AuthenticationAdvanced.Agent", "AuthenticationAdvanced.Cache", "AuthenticationAdvanced.Thinking", "AuthenticationAdvanced.Effort",
            "AuthenticationAdvanced.EffortParameter", "AuthenticationAdvanced.Headers", "AuthenticationAdvanced.Body", "AuthenticationAdvanced.Query",
            "AuthenticationAdvanced.ThinkingParameter", "AuthenticationAdvanced.EffortMode", "AuthenticationQuery.Add",
            "AuthenticationAdvanced.AddHeader", "AuthenticationAdvanced.AddBody",
            "AuthenticationProviderEdit.Button.Save", "AuthenticationProviderEdit.Button.Cancel"
        })]
        [TestCase("MainForm.Help", new[]
        {
            "MainMenu.UserManual", "MainMenu.OfficialWebsite", "MainMenu.JoinOfficialQqGroup", "MainMenu.CheckUpdates",
            "MainMenu.OpenLogDirectory", "MainMenu.DonateSupport", "MainMenu.About"
        })]
        [TestCase("Settings.Extensions", new[]
        {
            "Settings.Menu.PluginManagement", "Settings.Menu.SkillsManagement",
            "Settings.Menu.McpManagement", "Settings.Menu.HooksManagement"
        })]
        [TestCase("SessionContextMenu", new[]
        {
            "MainForm.Session.New", "MainForm.Session.OpenInWindow", "MainForm.Session.Rename",
            "MainForm.Session.Statistics", "MainForm.Session.SubAgents",
            "MainForm.SessionMenu.CreateAutomation", "MainForm.Session.Delete",
            "MainForm.Session.Archive", "MainForm.SessionSettings.Menu.SessionModel.Template",
            "MainForm.SessionSettings.Menu.SessionPermission.Template", "Settings.Menu.SessionReset"
        })]
        [TestCase("SessionTitleForm.CreatePainting", new[]
        {
            "MainForm.SessionTitle.CreatePainting.ConfirmButton", "SessionTitleForm.Button.Cancel"
        })]
        [TestCase("SessionGoalForm", new[]
        {
            "SessionGoalForm.Label.Objective", "SessionGoalForm.Label.TokenBudget",
            "SessionGoalForm.Button.Set", "SessionGoalForm.Button.Cancel"
        })]
        [TestCase("ArchivedThreadRestoreForm", new[]
        {
            "ArchivedThreadRestoreForm.Button.SelectAll",
            "ArchivedThreadRestoreForm.Button.ClearSelection",
            "ArchivedThreadRestoreForm.Button.CurrentWorkspace",
            "ArchivedThreadRestoreForm.Button.Restore", "ArchivedThreadRestoreForm.Button.Cancel"
        })]
        [TestCase("GitStashBranchCreateForm", new[]
        {
            "GitStashBranchCreateForm.Label.BranchName", "GitStashBranchCreateForm.Button.Create",
            "GitStashBranchCreateForm.Button.Cancel"
        })]
        [TestCase("GitWorktreeCreateForm", new[]
        {
            "GitWorktreeCreateForm.Label.TargetPath", "GitWorktreeCreateForm.Label.BranchName",
            "GitWorktreeCreateForm.Label.StartPoint", "GitWorktreeCreateForm.Button.Browse",
            "GitWorktreeCreateForm.Button.Create", "GitWorktreeCreateForm.Button.Cancel"
        })]
        [TestCase("ProjectInstructionsForm.Create", new[]
        {
            "ProjectInstructionsForm.Label.Content", "ProjectInstructionsForm.Label.Path",
            "ProjectInstructionsForm.Button.UseTemplate", "ProjectInstructionsForm.Button.Generate",
            "ProjectInstructionsForm.Button.Create", "ProjectInstructionsForm.Button.Cancel"
        })]
        [TestCase("ProjectInstructionsForm.Update", new[]
        {
            "ProjectInstructionsForm.Label.Content", "ProjectInstructionsForm.Label.Path",
            "ProjectInstructionsForm.Button.UseTemplate", "ProjectInstructionsForm.Button.Update",
            "ProjectInstructionsForm.Button.Save", "ProjectInstructionsForm.Button.CancelGeneration"
        })]
        [TestCase("GitHubStoreForm.Rankings", new[]
        {
            "GitHubStoreForm.Label.Ranking", "GitHubStoreForm.Label.RankingLanguage",
            "GitHubStoreForm.Label.RankingLimit", "GitHubStoreForm.Button.RefreshRanking"
        })]
        [TestCase("GitHubStoreForm.Menu", new[]
        {
            "GitHubStoreForm.Menu.ViewDetails", "GitHubStoreForm.Menu.OpenRepository",
            "GitHubStoreForm.Menu.CopyHttpsUrl", "GitHubStoreForm.Menu.CopyFullName",
            "GitHubStoreForm.Menu.Clone", "GitHubStoreForm.Menu.ForkAndClone",
            "GitHubStoreForm.Menu.Fetch", "GitHubStoreForm.Menu.Pull"
        })]
        [TestCase("GitRemoteRepositoriesForm.Menu", new[]
        {
            "GitRemoteRepositoriesForm.Menu.ViewDetails",
            "GitRemoteRepositoriesForm.Menu.OpenRepository",
            "GitRemoteRepositoriesForm.Menu.OpenReleases",
            "GitRemoteRepositoriesForm.Menu.OpenContributors",
            "GitRemoteRepositoriesForm.Menu.RenameRepository",
            "GitRemoteRepositoriesForm.Menu.EditRepositoryMetadata",
            "GitRemoteRepositoriesForm.Menu.SetDefaultBranch",
            "GitRemoteRepositoriesForm.Menu.ChangeVisibility",
            "GitRemoteRepositoriesForm.Menu.ArchiveRepository",
            "GitRemoteRepositoriesForm.Menu.UnarchiveRepository",
            "GitRemoteRepositoriesForm.Menu.DeleteRepository",
            "GitRemoteRepositoriesForm.Menu.CopyHttpsUrl", "GitRemoteRepositoriesForm.Menu.CopySshUrl",
            "GitRemoteRepositoriesForm.Menu.CopyFullName"
        })]
        [TestCase("GitWorkbenchForm.WorktreeMenu", new[]
        {
            "GitWorkbenchForm.Menu.SwitchWorktree", "GitWorkbenchForm.Menu.IntegrateWorktreeBranch",
            "GitWorkbenchForm.Menu.CreateWorktree", "GitWorkbenchForm.Menu.RemoveWorktree",
            "GitWorkbenchForm.Menu.PruneWorktrees", "GitWorkbenchForm.Menu.CopyWorktreePath",
            "GitWorkbenchForm.Menu.RefreshWorktrees"
        })]
        [TestCase("GitWorkbenchForm.FileMenu", new[]
        {
            "GitWorkbenchForm.Menu.Stage", "GitWorkbenchForm.Menu.StageAll",
            "GitWorkbenchForm.Menu.Unstage", "GitWorkbenchForm.Menu.UnstageAll",
            "GitWorkbenchForm.Menu.Discard", "GitWorkbenchForm.Menu.DeleteUntracked",
            "GitWorkbenchForm.Menu.StashSelected", "GitWorkbenchForm.Menu.ViewConflict",
            "GitWorkbenchForm.Menu.MarkConflictResolved", "GitWorkbenchForm.Menu.LoadDiff",
            "GitWorkbenchForm.Menu.OpenFile", "GitWorkbenchForm.Menu.CopyDiff",
            "GitWorkbenchForm.Menu.CopyPath", "GitWorkbenchForm.Menu.CopySummary",
            "GitWorkbenchForm.Menu.CopyOperationLog"
        })]
        [TestCase("GitCommitHistoryForm.BranchMenu", new[]
        {
            "GitCommitHistoryForm.Menu.LoadBranchHistory", "GitCommitHistoryForm.Menu.CheckoutBranch",
            "GitCommitHistoryForm.Menu.Fetch", "GitCommitHistoryForm.Menu.PullCurrent",
            "GitCommitHistoryForm.Menu.PushCurrent", "GitCommitHistoryForm.Menu.ForcePushCurrent",
            "GitCommitHistoryForm.Menu.PublishCurrent", "GitCommitHistoryForm.Menu.SetUpstream",
            "GitCommitHistoryForm.Menu.UnsetUpstream", "GitCommitHistoryForm.Menu.NewBranch",
            "GitCommitHistoryForm.Menu.DeleteBranch", "GitCommitHistoryForm.Menu.ForceDeleteBranch",
            "GitCommitHistoryForm.Menu.DeleteRemoteBranch", "GitCommitHistoryForm.Menu.RefreshBranches",
            "GitCommitHistoryForm.Menu.CopyBranchName", "GitCommitHistoryForm.Menu.CopyBranchUpstream",
            "GitCommitHistoryForm.Menu.CompareWithCurrent",
            "GitCommitHistoryForm.Menu.IntegrateWithCurrent",
            "GitCommitHistoryForm.Menu.RenameCurrentBranch"
        })]
        public void ActiveMnemonics_AreUniqueWithinForm(string formName, string[] keys)
        {
            foreach (var fileName in new[] { "Strings.zh-CN.resx", "Strings.resx" })
            {
                var used = new Dictionary<string, string>();
                foreach (var pair in LoadResourceValues(fileName, keys))
                {
                    var mnemonic = fileName == "Strings.zh-CN.resx"
                        ? ExtractMnemonic(pair.Value)
                        : ExtractMenuMnemonic(pair.Value);
                    var context = fileName + " " + formName + " " + pair.Key;
                    Assert.That(mnemonic, Is.Not.Null, context);
                    Assert.That(used.TryGetValue(mnemonic, out var previous), Is.False, context + " " + previous);
                    used.Add(mnemonic, pair.Key);
                }
            }
        }

        [Category(SourceGuardCategory.Assets)]
        [TestCase("Strings.resx")]
        [TestCase("Strings.zh-CN.resx")]
        public void ParenthesizedMnemonics_FollowTheCompleteCaption(string fileName)
        {
            foreach (var pair in LoadResourceValues(fileName, null))
            {
                var match = MnemonicPattern.Match(pair.Value);
                if (match.Success)
                {
                    var suffix = pair.Value.Substring(match.Index + match.Length);
                    Assert.That(suffix.Trim(' ', '.', '…', ':', '：'), Is.Empty, pair.Key);
                }
            }
        }

        [Category(SourceGuardCategory.Assets)]
        [TestCase("MessageSearchForm.FindNext", "N")]
        [TestCase("MessageSearchForm.FindPrevious", "P")]
        [TestCase("MessageText.Run", "R")]
        [TestCase("MessageText.Stop", "S")]
        [TestCase("MessageText.Close", "C")]
        [TestCase("MessageText.CopyImage", "C")]
        [TestCase("MessageText.OpenImage", "O")]
        [TestCase("MessageText.ImageLink", "A")]
        public void MessageViewerActionsUseTheSameKeyInBothLanguages(string key, string expected)
        {
            foreach (string file in new[] { "Strings.resx", "Strings.zh-CN.resx" })
                Assert.That(ExtractMenuMnemonic(LoadResourceValues(file, new[] { key })[key]), Is.EqualTo(expected));
        }

        [Category(SourceGuardCategory.Assets)]
        [TestCase("确定", "O")]
        [TestCase("取消", "C")]
        public void DialogButtons_KeepStandardMnemonicsInBothLanguages(string caption, string expected)
        {
            var chinese = LoadResourceValues("Strings.zh-CN.resx", null);
            var keys = chinese.Where(pair => !pair.Key.Contains("Accessible") &&
                    MnemonicPattern.Replace(pair.Value, string.Empty) == caption)
                .Select(pair => pair.Key).ToArray();
            Assert.That(keys, Is.Not.Empty);
            foreach (var pair in LoadResourceValues("Strings.resx", keys))
            {
                Assert.That(ExtractMnemonic(chinese[pair.Key]), Is.EqualTo(expected), pair.Key);
                Assert.That(ExtractMenuMnemonic(pair.Value), Is.EqualTo(expected), pair.Key);
            }
        }

        [Category(SourceGuardCategory.Assets)]
        [Test]
        public void MainForm_ChineseAccountMenuAndAttachmentKeepTheirMnemonics()
        {
            var values = LoadResourceValues("Strings.zh-CN.resx", new[]
            {
                "MainMenu.Account",
                "MainForm.Button.Attach",
                "MainMenu.AccountServices",
                "MainMenu.UserCenter",
                "MainMenu.AuthenticationCenter"
            });

            Assert.That(ExtractMnemonic(values["MainMenu.Account"]), Is.EqualTo("C"));
            Assert.That(ExtractMnemonic(values["MainForm.Button.Attach"]), Is.EqualTo("A"));
            Assert.That(values["MainMenu.AccountServices"], Is.EqualTo("账号与云服务(&M)"));
            Assert.That(values["MainMenu.UserCenter"], Is.EqualTo("额度与用量(&U)"));
            Assert.That(values["MainMenu.AuthenticationCenter"], Is.EqualTo("认证中心(&A)"));
        }

        [Category(SourceGuardCategory.SourceBehavior)]
        [TestCase("Strings.resx")]
        [TestCase("Strings.zh-CN.resx")]
        public void MainForm_FileMenuMnemonicsAreUnique(string resourceFileName)
        {
            var values = LoadResourceValues(resourceFileName, new[]
            {
                "MainMenu.OpenWorkspace",
                "MainMenu.OpenWslWorkspace",
                "MainMenu.OpenGlobalFileBrowser",
                "MainMenu.NewSession",
                "MainMenu.Automations",
                "MainForm.ImportSync.Menu",
                "MainMenu.TargetReload",
                "MainMenu.Exit"
            });
            var mnemonics = values
                .Select(pair => new { pair.Key, Mnemonic = ExtractMenuMnemonic(pair.Value) })
                .ToArray();

            Assert.That(mnemonics.All(item => !string.IsNullOrWhiteSpace(item.Mnemonic)), Is.True, resourceFileName);
            Assert.That(
                mnemonics.GroupBy(item => item.Mnemonic, StringComparer.OrdinalIgnoreCase).All(group => group.Count() == 1),
                Is.True,
                resourceFileName);
            Assert.That(
                mnemonics.Single(item => item.Key == "MainMenu.TargetReload").Mnemonic,
                Is.EqualTo("R"),
                resourceFileName);
        }

        [Category(SourceGuardCategory.Assets)]
        [Test]
        public void AuditedFocusableChoices_AllProvideChineseMnemonics()
        {
            var keys = new[]
            {
                "ActivitySettingsForm.Check.Thinking",
                "ActivitySettingsForm.Check.Plan",
                "ActivitySettingsForm.Check.Tool",
                "ActivitySettingsForm.Check.Hook",
                "ActivitySettingsForm.Check.Command",
                "ActivitySettingsForm.Check.File",
                "ActivitySettingsForm.Check.Notice",
                "ActivitySettingsForm.Check.Error",
                "ActivitySettingsForm.Check.Approval",
                "ActivitySettingsForm.Check.Account",
                "ActivitySettingsForm.Check.ProtocolNotice",
                "ActivitySettingsForm.Check.ProtocolWarning",
                "ActivitySettingsForm.Check.ClearOnNewTurn",
                "NotificationSettingsForm.Check.TurnCompletedSound",
                "NotificationSettingsForm.Check.SubAgentTurnCompletedSound",
                "NotificationSettingsForm.Check.ApprovalRequestSound",
                "NotificationSettingsForm.Check.SendMessageSound",
                "PlanExecutionPromptForm.Option.Execute",
                "PlanExecutionPromptForm.Option.ContinuePlanning",
                "ScreenReaderSettingsForm.Option.ManualBrowseUseMainChannel",
                "StartupModeOnboardingForm.Option.OfficeMode",
                "StartupModeOnboardingForm.Option.CodingMode"
            };

            var values = LoadResourceValues("Strings.zh-CN.resx", keys);
            var missing = values
                .Where(pair => ExtractMnemonic(pair.Value) == null)
                .Select(pair => pair.Key)
                .ToArray();

            Assert.That(missing, Is.Empty, "以下选择项缺少助记符。");
        }

        [Category(SourceGuardCategory.Assets)]
        [Test]
        public void AuditedActionButtons_AllProvideChineseMnemonics()
        {
            var keys = new[]
            {
                "ApprovalRequestForm.Button.AllowOnce.Generic",
                "ApprovalRequestForm.Button.AllowOnce.Delete",
                "ApprovalRequestForm.Button.AllowOnce.Write",
                "ApprovalRequestForm.Button.AllowOnce.Modify",
                "ApprovalRequestForm.Button.AllowOnce.Move",
                "ApprovalRequestForm.Button.AllowForSession.Generic",
                "ApprovalRequestForm.Button.AllowForSession.Delete",
                "ApprovalRequestForm.Button.AllowForSession.Write",
                "ApprovalRequestForm.Button.AllowForSession.Modify",
                "ApprovalRequestForm.Button.AllowForSession.Move",
                "ApprovalRequestForm.Button.Decline.Generic",
                "ApprovalRequestForm.Button.Decline.Delete",
                "ApprovalRequestForm.Button.Decline.Write",
                "ApprovalRequestForm.Button.Decline.Modify",
                "ApprovalRequestForm.Button.Decline.Move",
                "AutomationRunDetailsForm.Button.OpenThread",
                "AutomationRunDetailsForm.Button.OpenWorkspace",
                "AutomationsForm.Button.Details",
                "AutomationsForm.Button.OpenThread",
                "TargetMigrationForm.Button.Exit",
                "GitHubCommentForm.Button.OK",
                "GitHubCommentForm.Button.Cancel",
                "GitHubIssueCreateForm.Button.Cancel",
                "GitHubPullRequestCreateForm.Button.Cancel",
                "PluginDetailsForm.Button.PreviewSkill",
                "PluginSkillPreviewForm.Button.OK",
                "OptionsForm.Button.RestoreDefaultOfficeRootPath"
            };

            var values = LoadResourceValues("Strings.zh-CN.resx", keys);
            var missing = values
                .Where(pair => ExtractMnemonic(pair.Value) == null)
                .Select(pair => pair.Key)
                .ToArray();

            Assert.That(missing, Is.Empty, "以下按钮缺少助记符。");
        }

        [Category(SourceGuardCategory.Assets)]
        [Test]
        public void ActiveChineseMnemonicLabels_AllProvideMnemonics()
        {
            var keys = new[]
            {
                "GitCloneForm.Label.RepositoryUrl",
                "GitCloneForm.Label.TargetParent",
                "GitCloneForm.Label.TargetFolder",
                "GitRemoteRepositoriesForm.Label.Filter",
                "GitCommitHistoryForm.Label.HistoryRef",
                "GitBranchIntegrateForm.Label.CurrentBranch",
                "GitBranchIntegrateForm.Label.TargetBranch",
                "GitBranchIntegrateForm.Label.Comparison",
                "GitBranchIntegrateForm.Label.Mode",
                "GitWorkbenchForm.Label.CommitSubject",
                "GitWorkbenchForm.Label.CommitBody",
                "GitRemoteEditForm.Label.Name",
                "GitRemoteEditForm.Label.FetchUrl",
                "GitRemoteEditForm.Label.PushUrl",
                "GitUpstreamEditForm.Label.Branch",
                "GitUpstreamEditForm.Label.Upstream",
                "GitBranchIntegrateForm.Check.FetchFirst",
                "RuntimeFileBrowserForm.Label.Address",
                "RuntimeFileBrowserForm.Label.TargetFolder",
                "AppServerFileBrowserForm.Label.Address",
                "AppServerFileBrowserForm.Label.Search",
                "GitHubStoreForm.Label.Keyword",
                "GitHubStoreForm.Label.Language",
                "GitHubStoreForm.Label.Topic",
                "GitHubStoreForm.Label.Sort",
                "GitHubStoreForm.Label.Limit",
                "GitHubStoreForm.Check.PublicOnly"
            };

            var values = LoadResourceValues("Strings.zh-CN.resx", keys);
            var missing = values
                .Where(pair => ExtractMnemonic(pair.Value) == null)
                .Select(pair => pair.Key)
                .ToArray();

            Assert.That(missing, Is.Empty, "以下标签缺少助记符。");
        }

        private static Dictionary<string, string> LoadResourceValues(string fileName, IEnumerable<string> keys)
        {
            var path = RepositorySource.GetPath("src", "MyCodex.WinForms", "Resources", fileName);
            var document = XDocument.Load(path);
            var requested = new HashSet<string>(keys ?? Array.Empty<string>(), StringComparer.Ordinal);
            var values = document.Root
                .Elements("data")
                .Select(element => new
                {
                    Name = (string)element.Attribute("name"),
                    Value = (string)element.Element("value") ?? string.Empty
                })
                .Where(item => item.Name != null && (keys == null || requested.Contains(item.Name)))
                .ToDictionary(item => item.Name, item => item.Value, StringComparer.Ordinal);

            var missingKeys = requested.Where(key => !values.ContainsKey(key)).ToArray();
            Assert.That(missingKeys, Is.Empty, "测试资源键缺失。");
            return values;
        }

        private static string ExtractMnemonic(string value)
        {
            var match = MnemonicPattern.Match(value ?? string.Empty);
            return match.Success ? match.Groups["key"].Value.ToUpperInvariant() : null;
        }

        private static string ExtractMenuMnemonic(string value)
        {
            var text = value ?? string.Empty;
            for (var index = 0; index < text.Length - 1; index++)
            {
                if (text[index] != '&')
                {
                    continue;
                }

                if (text[index + 1] == '&')
                {
                    index++;
                    continue;
                }

                return text[index + 1].ToString().ToUpperInvariant();
            }

            return null;
        }
    }
}
