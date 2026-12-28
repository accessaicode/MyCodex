using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [Apartment(ApartmentState.STA)]
    public sealed class RuntimeWorkspaceTrustTests
    {
        [TestCase("/home/user/project", true)]
        [TestCase("/home/user/project/", true)]
        [TestCase("/work/a ", false)]
        [TestCase("/work/a /", false)]
        [TestCase("/work/a\\b", false)]
        [TestCase("/work/a\"", false)]
        [TestCase("/work/symlink/../x", false)]
        public void TrustRequiresLosslessUnixPath(string path, bool exact)
        {
            Assert.That(WorkspacePathUtilities.IsExactUnixWorkspacePath(path), Is.EqualTo(exact));
        }

        [Test]
        public void EnterOpensFocusedChildAndOnlyTheTrustButtonConfirms()
        {
            var path = "";
            var selected = "";
            using (var browser = new RuntimeFileBrowserForm("test", "/home", RuntimeFileBrowserSelectionMode.Directory, p =>
            {
                path = p;
                return Task.FromResult<IReadOnlyList<RuntimeFileSystemEntrySnapshot>>(p == "/home" ?
                    new[] { new RuntimeFileSystemEntrySnapshot { IsDirectory = true, Name = "child", FullPath = "/home/child" } } :
                    new RuntimeFileSystemEntrySnapshot[0]);
            }, openingTrustedWorkspace: true))
            {
                browser.PathSelected += (sender, args) => selected = args.Path;
                browser.Show();
                System.Windows.Forms.Application.DoEvents();
                var list = FormTestDriver.Field<ListView>(browser, "_entryListView");
                list.Items[0].Selected = false;
                list.Items[0].Focused = true;
                FormTestDriver.Invoke(browser, "EntryListView_KeyDown", list, new KeyEventArgs(Keys.Enter));
                Assert.That(path, Is.EqualTo("/home/child"));
                Assert.That(selected, Is.Empty);
                FormTestDriver.Invoke(browser, "EntryListView_KeyDown", list, new KeyEventArgs(Keys.Enter));
                Assert.That(selected, Is.Empty);
                FormTestDriver.Field<Button>(browser, "_selectButton").PerformClick();
                Assert.That(selected, Is.EqualTo(path));
            }
        }
    }
}
