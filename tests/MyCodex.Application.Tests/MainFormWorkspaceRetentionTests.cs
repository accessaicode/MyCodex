using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class MainFormWorkspaceRetentionTests
    {
        [TestCase(CodexRuntimeSources.RemoteUnixSsh, null, "/")]
        [TestCase(CodexRuntimeSources.RemoteMacSsh, null, "/")]
        [TestCase(CodexRuntimeSources.RemoteUnixSsh, "/srv/projects", "/srv/projects")]
        [TestCase(CodexRuntimeSources.RemoteMacSsh, "/Users/demo/project", "/Users/demo/project")]
        [TestCase(CodexRuntimeSources.Wsl, null, "/home")]
        public void DefaultUnixWorkspacePath_UsesCurrentWorkspaceOrPortableBrowseRoot(
            string runtimeSource, string workspacePath, string expectedPath)
        {
            var form = (MainForm)FormatterServices.GetUninitializedObject(typeof(MainForm));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainForm).GetField("_appConfigSnapshot", flags).SetValue(form, new AppConfigSnapshot
            {
                CodexRuntimeSource = runtimeSource,
                RemoteMacSsh = new RemoteMacSshConfigSnapshot { UserName = "root" }
            });
            typeof(MainForm).GetField("_currentWorkspace", flags).SetValue(form,
                workspacePath == null ? null : new WorkspaceInfo { RootPath = workspacePath });

            var path = typeof(MainForm).GetMethod("GetDefaultUnixWorkspacePath", flags).Invoke(form, null);

            Assert.That(path, Is.EqualTo(expectedPath));
        }

        [Test]
        public void ConfirmingAnEmptyListClearsInheritedRootsOnlyAfterASuccessfulSave()
        {
            var workspace = new WorkspaceInfo { RootPath = @"E:\Repo" };
            var empty = new List<string>();
            Assert.That(WorkspaceService.SaveDirectories(workspace, empty, () => false), Is.False);
            Assert.That(WorkspaceService.GetAdditionalDirectories(workspace), Is.Null);
            Assert.That(WorkspaceService.SaveDirectories(workspace, empty, () => true), Is.True);
            Assert.That(WorkspaceService.GetAdditionalDirectories(workspace), Is.Empty);
            Assert.That(WorkspaceService.SaveDirectories(workspace, empty, () => throw new AssertionException("Unchanged")), Is.False);
        }

        [Test]
        public void ReopeningAndEditingKeepsOpenSessionsInSyncAndRollsBackFailedSaves()
        {
            var first = new WorkspaceInfo { Id = "project", RootPath = @"E:\Project" };
            var recent = new List<WorkspaceInfo> { first };
            var reopened = WorkspaceService.UpsertRecent(recent, new WorkspaceInfo { Id = "project", RootPath = @"e:\project\", GitBranch = "main" });
            Assert.That(reopened, Is.SameAs(recent.Single()));
            Assert.That(reopened.GitBranch, Is.EqualTo("main"));
            Assert.That(WorkspaceService.GetAdditionalDirectories(reopened), Is.Null);
            Assert.That(WorkspaceService.SaveDirectories(reopened, new List<string> { @"D:\lib" }, () => true), Is.True);
            Assert.That(WorkspaceService.GetAdditionalDirectories(first), Is.EqualTo(new[] { @"D:\lib" }));
            var snapshot = WorkspaceService.CloneWorkspaces(recent);
            Assert.That(WorkspaceService.SaveDirectories(reopened, new List<string>(), () => false), Is.False);
            Assert.That(reopened.AdditionalDirectories, Is.EqualTo(new[] { @"D:\lib" }));
            Assert.That(WorkspaceService.SaveDirectories(reopened, new List<string>(), () => true), Is.True);
            Assert.That(WorkspaceService.GetAdditionalDirectories(first), Is.Empty);
            Assert.That(snapshot.Single().AdditionalDirectories, Is.EqualTo(new[] { @"D:\lib" }));
        }

        [Test]
        public void UpsertRecentWorkspace_RetainsAllWorkspacesAndMovesExistingWorkspaceToFront()
        {
            var workspaces = new List<WorkspaceInfo>();
            for (var i = 0; i < 100; i++)
            {
                WorkspaceService.UpsertRecent(workspaces, new WorkspaceInfo { Id = "workspace-" + i });
            }

            Assert.That(workspaces.Select(workspace => workspace.Id),
                Is.EqualTo(Enumerable.Range(0, 100).Reverse().Select(i => "workspace-" + i)));

            var reopened = new WorkspaceInfo { Id = "WORKSPACE-0", Name = "Reopened" };
            WorkspaceService.UpsertRecent(workspaces, reopened);

            Assert.That(workspaces, Has.Count.EqualTo(100));
            Assert.That(workspaces[0], Is.SameAs(reopened));
            Assert.That(workspaces.Skip(1).Select(workspace => workspace.Id),
                Is.EqualTo(Enumerable.Range(1, 99).Reverse().Select(i => "workspace-" + i)));
        }
    }
}
