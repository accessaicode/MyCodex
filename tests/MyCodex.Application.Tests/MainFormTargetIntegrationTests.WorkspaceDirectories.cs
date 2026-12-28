using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void WorkspaceMenuUsesSelectionAndHidesDirectoriesInOffice()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var menu = FormTestDriver.Field<ContextMenu>(form, "_workspaceContextMenu");
                var files = FormTestDriver.Field<MenuItem>(form, "_workspaceAppServerFilesMenuItem");
                var automation = FormTestDriver.Field<MenuItem>(form, "_workspaceCreateAutomationMenuItem");
                Assert.That(automation.Parent, Is.SameAs(menu));
                Assert.That(automation.Text, Is.EqualTo(UiLocalization.Text("MainForm.Workspace.CreateAutomation", "Create Project Automation(&T)")));
                Assert.That(files.Parent, Is.SameAs(menu));
                Assert.That(files.Text, Is.EqualTo(UiLocalization.Text("MainForm.Workspace.AppServerFiles", "File Browser(&F)")));
                Assert.That(files.Shortcut, Is.EqualTo(Shortcut.CtrlE));
                FormTestDriver.Invoke(menu, "OnPopup", EventArgs.Empty);
                var directories = menu.MenuItems.Cast<MenuItem>().Single(item => item.Text ==
                    UiLocalization.Text("MainForm.Workspace.Directories", "&Manage additional directories..."));
                Assert.That(directories.Enabled || automation.Enabled, Is.False);
                var workspace = new WorkspaceService().CreateFromPath(fixture.Root);
                FormTestDriver.Field<List<WorkspaceInfo>>(form, "_recentWorkspaces").Add(workspace);
                FormTestDriver.SetField(form, "_currentWorkspace", workspace);
                var list = FormTestDriver.Field<ListView>(form, "_workspaceList");
                var handle = list.Handle;
                FormTestDriver.Invoke(form, "RefreshWorkspaceView");
                list.Items[0].Selected = true;
                FormTestDriver.Invoke(menu, "OnPopup", EventArgs.Empty);
                Assert.That(directories.Visible && directories.Enabled && files.Enabled && automation.Enabled, Is.True);
                automation.PerformClick();
                Assert.That(FormTestDriver.Field<ToolStripStatusLabel>(form, "_statusLabel").Text,
                    Is.EqualTo(UiLocalization.Text("MainForm.Automation.Status.Unavailable", "Automation service is unavailable.")));
                FormTestDriver.SetField(form, "_currentInteractionMode", AppInteractionMode.Office);
                FormTestDriver.Invoke(menu, "OnPopup", EventArgs.Empty);
                Assert.That(directories.Visible || automation.Visible, Is.False);
            }
        }

        [Test]
        public void PersistedState_LoadsCodingAndOfficeContextsForActiveRuntime()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                var project = new WorkspaceService().CreateFromPath(fixture.Root);
                project.AdditionalDirectories = new List<string> { fixture.Root + "-shared" };
                var office = new OfficeWorkspaceService().CreateOfficeWorkspace(fixture.Root);
                var snapshot = new AppStateSnapshot();
                snapshot.RuntimeProfiles.Add(new RuntimeProfileStateSnapshot
                {
                    RuntimeProfileId = RuntimeProfileService.WindowsRuntimeProfileId,
                    CurrentWorkspaceId = project.Id, RecentWorkspaces = { project }
                });
                snapshot.OfficeRuntimeStates.Add(new OfficeRuntimeStateSnapshot
                {
                    RuntimeScopeId = "windows", CurrentWorkspaceId = office.Id, RecentWorkspaces = { office }
                });
                snapshot.Sessions.Add(new ChatSession { Id = "coding", WorkspaceId = project.Id, RuntimeProfileId = "windows" });
                snapshot.Sessions.Add(new ChatSession { Id = "office", WorkspaceId = office.Id,
                    Mode = AppInteractionMode.Office, OfficeRuntimeScopeId = "windows" });
                snapshot.Sessions.Add(new ChatSession { Id = "other", WorkspaceId = project.Id, RuntimeProfileId = "wsl|other" });
                fixture.State.Save(snapshot);
                FormTestDriver.Invoke(form, "LoadPersistedState", false);
                Assert.That(FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Select(item => item.Id),
                    Is.EquivalentTo(new[] { "coding", "office" }));
                Assert.That(FormTestDriver.Field<WorkspaceInfo>(form, "_currentWorkspace").AdditionalDirectories,
                    Is.EqualTo(project.AdditionalDirectories));
                FormTestDriver.Invoke(form, "RefreshWorkspaceView");
                var list = FormTestDriver.Field<ListView>(form, "_workspaceList");
                Assert.That(list.Items[0].Text, Does.Contain(project.Name + "-shared"));
                Assert.That(FormTestDriver.Invoke<bool>(form, "TryPersistState"), Is.True);
                var saved = fixture.State.Load();
                Assert.That(saved.RuntimeProfiles.Single().RecentWorkspaces.Single().AdditionalDirectories, Is.EqualTo(project.AdditionalDirectories));
                Assert.That(saved.OfficeRuntimeStates.Single().RecentWorkspaces.Single().AdditionalDirectories, Is.Null);
            }
        }

        [TestCase(@"archive\..")]
        [TestCase(@"archive\2026 ")]
        public void UnixBrowserKeepsLiteralNamesWhenEnteringAndSelectingADirectory(string name)
        {
            var path = "/srv/" + name;
            string listed = null, selected = null;
            using (var form = new RuntimeFileBrowserForm("Test", "/srv", RuntimeFileBrowserSelectionMode.Directory, value =>
            {
                listed = value;
                return Task.FromResult<IReadOnlyList<RuntimeFileSystemEntrySnapshot>>(Array.Empty<RuntimeFileSystemEntrySnapshot>());
            }))
            {
                var handle = form.Handle;
                form.PathSelected += (sender, args) => selected = args.Path;
                FormTestDriver.Invoke<Task>(form, "LoadEntriesAsync", path, null, false).GetAwaiter().GetResult();
                FormTestDriver.Invoke(form, "SelectCurrentTarget");
                Assert.That(listed, Is.EqualTo(path));
                Assert.That(selected, Is.EqualTo(path));
                Assert.That(WorkspacePathUtilities.GetWorkspaceName(selected), Is.EqualTo(name));
            }
        }

        [Test]
        public void ReloadKeepsDirectoryEditorAndPendingTurnsOnTheLiveWorkspace()
        {
            using (var fixture = new TargetFormFixture())
            {
                var project = new WorkspaceService().CreateFromPath(fixture.Root);
                project.AdditionalDirectories = new List<string> { fixture.Root + "-shared" };
                var snapshot = new AppStateSnapshot();
                snapshot.RuntimeProfiles.Add(new RuntimeProfileStateSnapshot
                {
                    RuntimeProfileId = RuntimeProfileService.WindowsRuntimeProfileId,
                    CurrentWorkspaceId = project.Id, RecentWorkspaces = { project }
                });
                fixture.State.Save(snapshot);
                var form = fixture.Form;
                FormTestDriver.Invoke(form, "LoadPersistedState", false);
                var captured = FormTestDriver.Field<WorkspaceInfo>(form, "_currentWorkspace");
                FormTestDriver.Invoke(form, "ReloadLocalStateForCurrentRuntimeProfile", false, null);
                var current = FormTestDriver.Field<WorkspaceInfo>(form, "_currentWorkspace");

                Assert.That(WorkspaceService.SaveDirectories(captured, new List<string>(),
                    () => FormTestDriver.Invoke<bool>(form, "TryPersistState")), Is.True);
                Assert.That(current.AdditionalDirectories, Is.Empty);
                Assert.That(fixture.State.Load().RuntimeProfiles.Single().RecentWorkspaces.Single().AdditionalDirectories, Is.Empty);

                Assert.That(WorkspaceService.SaveDirectories(current, new List<string> { fixture.Root + "-new" },
                    () => FormTestDriver.Invoke<bool>(form, "TryPersistState")), Is.True);
                Assert.That(WorkspaceService.GetAdditionalDirectories(captured), Is.EqualTo(current.AdditionalDirectories));
            }
        }

        [Test]
        public void DirectoryDialogEditsOnlyItsDraftAndHasAccessibleKeyboardActions()
        {
            var original = new[] { @"D:\Shared" };
            using (var form = new WorkspaceDirectoriesForm(@"E:\Project", original, owner => @"E:\Docs"))
            {
                form.Size = form.MinimumSize;
                form.PerformLayout();
                var list = FormTestDriver.Descendants<ListBox>(form).Single();
                var actions = FormTestDriver.Descendants<Button>(form).OrderBy(button => button.TabIndex).ToArray();
                Assert.That(list.AccessibleName, Is.Not.Empty);
                Assert.That(list.TabIndex, Is.Zero);
                Assert.That(actions.Select(b => b.TabIndex), Is.EqualTo(new[] { 0, 1, 2, 3 }));
                Assert.That(actions.All(b => !string.IsNullOrWhiteSpace(b.AccessibleName)), Is.True);
                Assert.That(actions.All(b => b.Left >= 0 && b.Right <= b.Parent.ClientSize.Width), Is.True);
                Assert.That(form.AcceptButton, Is.SameAs(actions[2]));
                Assert.That(form.CancelButton, Is.SameAs(actions[3]));
                FormTestDriver.Invoke(actions[0], "OnClick", EventArgs.Empty);
                Assert.That(list.SelectedItem, Is.EqualTo(@"E:\Docs"));
                FormTestDriver.Invoke(actions[1], "OnClick", EventArgs.Empty);
                Assert.That(list.SelectedItem, Is.EqualTo(original[0]));
                FormTestDriver.Invoke(actions[1], "OnClick", EventArgs.Empty);
                Assert.That(form.Directories, Is.Empty);
                Assert.That(actions[1].Enabled, Is.False);
                Assert.That(original, Is.EqualTo(new[] { @"D:\Shared" }));
            }
        }
    }
}
