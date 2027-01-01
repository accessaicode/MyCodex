using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture, Apartment(ApartmentState.STA), NonParallelizable]
    public sealed class ShortcutRuntimeTests
    {
        [Test]
        public void ContextCommandsChangeBothMenuAcceleratorsAndNavigation()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["Session.Rename"] = (int)Keys.F8,
                ["Refresh.GitWorkbenchForm"] = (int)(Keys.Control | Keys.R),
                ["Navigate.H"] = (int)Keys.Z
            });
            Assert.That(ShortcutRuntime.MenuKey("Session.Rename", Shortcut.F2), Is.EqualTo(Shortcut.F8));
            Assert.That(ShortcutRuntime.Map("SessionList", Keys.F2), Is.EqualTo(Keys.None));
            Assert.That(ShortcutRuntime.Map("SessionList", Keys.F8), Is.EqualTo(Keys.F2));
            Assert.That(ShortcutRuntime.Map("StructuredMessageViewerForm", Keys.Shift | Keys.Z), Is.EqualTo(Keys.Shift | Keys.H));
            Assert.That(ShortcutRuntime.Map("StructuredMessageViewerForm", Keys.H), Is.EqualTo(Keys.None));
            Assert.That(ShortcutRuntime.IsRefresh("GitWorkbenchForm", new KeyEventArgs(Keys.Control | Keys.R)), Is.True);
            Assert.That(ShortcutRuntime.IsRefresh("GitWorkbenchForm", new KeyEventArgs(Keys.F5)), Is.False);
            Assert.That(ShortcutRuntime.IsRefresh("GitCommitHistoryForm", new KeyEventArgs(Keys.F5)), Is.True);
        }

        [Test]
        public void HelpAndStatusHintsDisplayActiveBindings()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["Navigate.H"] = (int)Keys.Z,
                ["Navigate.1"] = (int)Keys.D7,
                ["Viewer.Find"] = (int)(Keys.Control | Keys.K),
                ["Refresh.SubAgentWorkbenchForm"] = (int)Keys.F7
            });
            Assert.That(UiLocalization.Text("MessageText.Hint"), Does.Contain("Z ").And.Contain("Ctrl+K"));
            Assert.That(UiLocalization.Text("MessageText.Help"), Does.Contain("Z  ").And.Contain("7  ").And.Not.Contain("Ctrl+F"));
            Assert.That(UiLocalization.Text("SubAgentWorkbenchForm.Observation"), Does.Contain("F7").And.Not.Contain("F5"));
        }

        [Test]
        public void SwappingNavigationAndLevelDoesNotTranslateTwice()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["Navigate.H"] = (int)Keys.D1, ["Navigate.1"] = (int)Keys.H,
                ["Files.New"] = (int)(Keys.Control | Keys.F5)
            });
            Assert.That(UiLocalization.Text("MessageText.Help"), Does.Contain("H  "));
            Assert.That(ShortcutRuntime.IsRefresh("AppServerFileBrowserForm",
                new KeyEventArgs(Keys.Control | Keys.F5)), Is.False);
        }

        [Test]
        public void AlreadyOpenWorkbenchUsesTheNewAccessKeyAndRestoresTheOldOne()
        {
            using (var form = new Form())
            using (var chat = new MyCodex.WinForms.Controls.ChatWorkbenchControl(null))
            {
                form.Controls.Add(chat);
                form.Show();
                var button = MyCodex.Application.Tests.TestSupport.FormTestDriver.Field<Button>(chat, "_sendButton");
                ShortcutRuntime.Apply(new Dictionary<string, int> { ["MainForm.Button.Send"] = (int)(Keys.Alt | Keys.Z) });
                Assert.That(button.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+Z").IgnoreCase);
                ShortcutRuntime.Apply(new Dictionary<string, int>());
                Assert.That(button.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+S").IgnoreCase);
            }
        }

        [Test]
        public void CustomChordsAppearInMenuAndHintsDoNotRecommendDisabledKeys()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["Command.WorkspaceFiles"] = (int)(Keys.Control | Keys.Alt | Keys.Y),
                ["Refresh.McpManagementForm"] = (int)(Keys.Control | Keys.R),
                ["Refresh.SubAgentWorkbenchForm"] = 0
            });
            using (var menu = new MenuItem("Files"))
            {
                ShortcutRuntime.BindMenu("Command.WorkspaceFiles", Shortcut.CtrlE, menu);
                Assert.That(menu.Text, Does.Contain("Ctrl+Alt+Y"));
                Assert.That(menu.Shortcut, Is.EqualTo(Shortcut.None));
                ShortcutRuntime.Apply(new Dictionary<string, int> { ["Refresh.SubAgentWorkbenchForm"] = 0 });
                ShortcutRuntime.BindMenu("Command.WorkspaceFiles", Shortcut.CtrlE, menu);
                Assert.That(menu.Text, Is.EqualTo("Files"));
                Assert.That(menu.Shortcut, Is.EqualTo(Shortcut.CtrlE));
                Assert.That(UiLocalization.Text("SubAgentWorkbenchForm.Observation"),
                    Does.Not.Contain(ShortcutRuntime.Format(Keys.None)).And.Not.Contain("F5"));
            }
        }

        [Test]
        public void UsedMenuKeepsEventsAndChildrenWhenKeysAreChangedClearedAndRestored()
        {
            using (var menu = new ContextMenu())
            {
                var parent = menu.MenuItems.Add("Help(&H)");
                var child = parent.MenuItems.Add("Contact(&C)");
                parent.Name = "Help";
                int clicks = 0;
                child.Click += (sender, args) => clicks++;
                Assert.That(char.ToUpperInvariant(parent.Mnemonic), Is.EqualTo('H'));
                Assert.That(char.ToUpperInvariant(child.Mnemonic), Is.EqualTo('C'));
                parent.Text = "Help(&B)";
                child.Text = "Contact";
                ShortcutRuntime.RefreshMnemonics(menu);
                Assert.That(char.ToUpperInvariant(parent.Mnemonic), Is.EqualTo('B'));
                Assert.That(child.Mnemonic, Is.EqualTo((char)0));
                child.Text = "Contact(&Z)";
                ShortcutRuntime.RefreshMnemonics(menu);
                Assert.That(char.ToUpperInvariant(child.Mnemonic), Is.EqualTo('Z'));
                Assert.That(menu.MenuItems["Help"].MenuItems[0], Is.SameAs(child));
                child.PerformClick();
                Assert.That(clicks, Is.EqualTo(1));
            }
        }

        [TearDown]
        public void RestoreDefaults()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>());
        }

        [Test]
        public void NativeMnemonicsAndReaderShortcutFollowBinding()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["MainForm.Button.DiffWorkbench"] = (int)(Keys.Alt | Keys.H),
                ["MainMenu.Help"] = (int)(Keys.Alt | Keys.B),
                ["GitWorkbenchForm.Button.BranchesAndCommits"] = (int)(Keys.Alt | Keys.Z),
                ["MainForm.Button.Stop"] = 0
            });
            using (var button = new Button { Text = UiLocalization.Text("MainForm.Button.DiffWorkbench") })
            using (var help = new MenuItem(UiLocalization.Text("MainMenu.Help")))
            {
                Assert.That(Control.IsMnemonic('H', button.Text), Is.True);
                Assert.That(Control.IsMnemonic('B', button.Text), Is.False);
                Assert.That(button.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+H").IgnoreCase);
                Assert.That(char.ToUpperInvariant(help.Mnemonic), Is.EqualTo('B'));
                Assert.That(Control.IsMnemonic('Z', UiLocalization.Text("GitWorkbenchForm.Button.BranchesAndCommits")), Is.True);
                Assert.That(Control.IsMnemonic('Q', UiLocalization.Text("MainForm.Button.Stop")), Is.False);
                Assert.That(MainWindowShortcuts.Resolve(Keys.Alt | Keys.Q, true), Is.EqualTo(MainWindowCommand.None));
            }
        }

        [Test]
        public void CommandSwapIsOnePassAndOriginalShortcutStopsWorking()
        {
            ShortcutRuntime.Apply(new Dictionary<string, int>
            {
                ["Command.Workspaces"] = (int)(Keys.Alt | Keys.D2),
                ["Command.Sessions"] = (int)(Keys.Alt | Keys.D1),
                ["Command.Activity"] = (int)(Keys.Control | Keys.Shift | Keys.L),
                ["Reading.Up"] = (int)Keys.F7
            });
            Assert.That(MainWindowShortcuts.Resolve(Keys.Alt | Keys.NumPad2, true), Is.EqualTo(MainWindowCommand.Workspaces));
            Assert.That(MainWindowShortcuts.Resolve(Keys.Alt | Keys.D1, true), Is.EqualTo(MainWindowCommand.Sessions));
            Assert.That(MainWindowShortcuts.Resolve(Keys.Alt | Keys.L, true), Is.EqualTo(MainWindowCommand.None));
            Assert.That(MainWindowShortcuts.Resolve(Keys.Control | Keys.Shift | Keys.L, true), Is.EqualTo(MainWindowCommand.Activity));
            Assert.That(ShortcutRuntime.Map("Reading", Keys.F7), Is.EqualTo(Keys.Alt | Keys.Up));
            Assert.That(ShortcutRuntime.Map("Reading", Keys.Alt | Keys.Up), Is.EqualTo(Keys.None));
        }
    }
}
