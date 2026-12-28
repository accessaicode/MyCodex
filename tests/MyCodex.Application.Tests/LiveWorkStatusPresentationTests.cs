using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class LiveWorkStatusPresentationTests
    {
        [Test]
        public void SessionListItem_UpdatesTextInPlaceWithoutReplacingTheFocusedItem()
        {
            var entry = new SessionListEntry(new ChatSession { Title = "Feature" }, null);
            var presenter = new SessionListItem(entry, true, false);
            var item = presenter.CreateListViewItem();
            using (var form = new Form())
            using (var list = new ListView { Dock = DockStyle.Fill })
            {
                form.Controls.Add(list);
                list.Items.Add(item);
                form.Show();
                list.Focus();
                item.Selected = true;
                item.Focused = true;
                System.Windows.Forms.Application.DoEvents();

                Assert.That(item.Focused, Is.True, "Test setup must give the item keyboard focus.");

                presenter.UpdateWorkingState(item, true);

                Assert.That(list.Items[0], Is.SameAs(item));
                Assert.That(item.Selected, Is.True);
                Assert.That(item.Focused, Is.True);
                Assert.That(
                    item.Text,
                    Does.StartWith(UiLocalization.Text("MainForm.WindowStatus.Working", "Working")));
                Assert.That(
                    item.Text,
                    Does.EndWith(UiLocalization.Text("MainForm.ListMarker.Current", " (Current)")));
                Assert.That(item.ToolTipText, Is.EqualTo(item.Text));
            }
        }

        [TestCase(0, "")]
        [TestCase(1, "，附加目录 Android")]
        [TestCase(2, "，附加目录 Android、Docs")]
        [TestCase(3, "，附加目录 Android、Docs 等")]
        [SetUICulture("zh-CN")]
        public void WorkspaceListItem_ShowsAtMostTwoDirectoryNames(int count, string suffix)
        {
            var paths = new List<string> { @"E:\Projects\Android\", @"D:\Shared\Docs", @"D:\Other" };
            var workspace = new WorkspaceInfo
            {
                Name = "Repo", RootPath = @"E:\Repo", GitBranch = "main",
                AdditionalDirectories = paths.GetRange(0, count)
            };
            var presenter = new WorkspaceListItem(workspace, true, AppServerHostPlatform.Windows, null, true, 0);
            var row = presenter.CreateListViewItem(false);

            Assert.That(row.Text, Is.EqualTo("Repo（当前）" + suffix));
            Assert.That(row.ToolTipText, Is.EqualTo(workspace.RootPath + suffix));
            Assert.That(row.SubItems[1].Text, Is.EqualTo("main"));
            Assert.That(workspace.AdditionalDirectories, Has.Count.EqualTo(count));
        }

        [TestCase(AppServerHostPlatform.Wsl)]
        [TestCase(AppServerHostPlatform.RemoteMac)]
        [SetUICulture("en-US")]
        public void DirectoryEditsKeepTheSelectedRowAndWorkingStatus(AppServerHostPlatform host)
        {
            var workspace = new WorkspaceInfo
            {
                Name = "Repo", RootPath = "/srv/Repo", GitBranch = "main",
                AdditionalDirectories = new List<string> { "/srv/lib/", "/home/me/Docs", "/srv/Other" }
            };
            var presenter = new WorkspaceListItem(workspace, true, host, "server", false, 0);
            using (var list = new ListView { View = View.Details })
            {
                var handle = list.Handle;
                var row = list.Items.Add(presenter.CreateListViewItem(true));
                row.Selected = row.Focused = true;
                var source = row.SubItems[1].Text;
                presenter.UpdateWorkingSessionCount(row, 2);
                Assert.That(row.Text, Is.EqualTo("2 sessions working: Repo, plus lib, Docs and more"));

                WorkspaceService.SaveDirectories(workspace, workspace.AdditionalDirectories.GetRange(0, 2), () => true);
                WorkspaceListItem.RefreshDirectories(list, workspace);
                Assert.That(row.Text, Is.EqualTo("2 sessions working: Repo, plus lib and Docs"));
                Assert.That(row.ToolTipText, Is.EqualTo("/srv/Repo, plus lib and Docs"));

                WorkspaceService.SaveDirectories(workspace, new List<string>(), () => true);
                WorkspaceListItem.RefreshDirectories(list, workspace);
                Assert.That(row.Text, Is.EqualTo("2 sessions working: Repo"));
                Assert.That(row.ToolTipText, Is.EqualTo("/srv/Repo"));
                Assert.That(row.SubItems[1].Text, Is.EqualTo(source));
                Assert.That(row.SubItems[2].Text, Is.EqualTo("main"));
                Assert.That(list.SelectedItems[0], Is.SameAs(row));
                Assert.That(list.FocusedItem, Is.SameAs(row));
            }
        }

        [Test]
        public void WorkspaceListItem_UpdatesOnlyTheNameCellInPlace()
        {
            var presenter = new WorkspaceListItem(
                new WorkspaceInfo { Name = "Repo", RootPath = @"E:\Repo", GitBranch = "main" },
                true,
                AppServerHostPlatform.Windows,
                null,
                false,
                0);
            var item = presenter.CreateListViewItem(false);
            using (var list = new ListView())
            {
                list.Items.Add(item);
                var branch = item.SubItems[1].Text;

                presenter.UpdateWorkingSessionCount(item, 3);

                Assert.That(list.Items[0], Is.SameAs(item));
                Assert.That(
                    item.Text,
                    Is.EqualTo(string.Format(
                        UiLocalization.Text("MainForm.ListStatus.Prefix.Template", "{0}: {1}"),
                        string.Format(
                            UiLocalization.Text("MainForm.WorkspaceList.WorkingSessionCount.Template", "{0} sessions working"),
                            3),
                        "Repo")));
                Assert.That(item.SubItems[1].Text, Is.EqualTo(branch));
            }
        }
    }
}
