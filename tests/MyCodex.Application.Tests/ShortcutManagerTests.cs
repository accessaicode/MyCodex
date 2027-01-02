using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture, Apartment(ApartmentState.STA), NonParallelizable]
    public sealed class ShortcutManagerTests
    {
        private const string Git = "MainForm.Button.DiffWorkbench";

        [Test, SetUICulture("zh-CN")]
        public void OpenOnAssignedProfileAndEditSharedKeysUnlessTargetOnlyIsSelected()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var dev = profiles.Add("Dev");
            profiles.Select("ssh", dev.Id);
            profiles.Select("wsl", dev.Id);
            profiles.Overrides("ssh")[Git] = 0;
            using (var editor = new ShortcutManagerForm(profiles, "ssh", "SSH preview"))
            {
                editor.Show();
                System.Windows.Forms.Application.DoEvents();
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var commands = FormTestDriver.Field<ListView>(editor, "_commands");
                var scope = FormTestDriver.Field<ComboBox>(editor, "_scope");
                var profile = FormTestDriver.Field<ComboBox>(editor, "_profile");
                Assert.That(profile.Focused, Is.True);
                Assert.That(profile.AccessibilityObject.Value, Is.EqualTo("Dev"));
                Assert.That(scope.AccessibilityObject.Value, Is.EqualTo("共享方案"));
                Assert.That(search.AccessibleName, Is.Not.Empty);
                Assert.That(commands.AccessibleName, Is.Not.Empty);
                Assert.That(scope.AccessibleName, Is.Not.Empty);
                search.Text = "打开 Git 工作台";
                FormTestDriver.Invoke(editor, "Change", (Keys?)(Keys.Alt | Keys.Z));
                Assert.That(profiles.Effective("wsl")[Git], Is.EqualTo((int)(Keys.Alt | Keys.Z)));
                Assert.That(profiles.Effective("windows"), Is.Empty);
                Assert.That(profiles.Effective("ssh")[Git], Is.Zero);
                search.Text = "alt+z";
                Assert.That(commands.Items.Cast<ListViewItem>().Any(i => ((ShortcutEntry)i.Tag).Id == Git), Is.True);
                scope.SelectedItem = "仅当前目标";
                Assert.That(commands.Items.Cast<ListViewItem>().Any(i => ((ShortcutEntry)i.Tag).Id == Git), Is.False);
                search.Text = "打开 Git 工作台";
                FormTestDriver.Invoke(editor, "Change", (Keys?)(Keys.Alt | Keys.B));
                Assert.That(profiles.Effective("ssh")[Git], Is.EqualTo((int)(Keys.Alt | Keys.B)));
                Assert.That(profiles.Effective("wsl")[Git], Is.EqualTo((int)(Keys.Alt | Keys.Z)));
            }
        }

        [TestCase("zh-CN", "快捷键管理")]
        [TestCase("en-US", "Keyboard shortcuts")]
        public void MinimumLayoutKeepsMenusAndActionsKeyboardAccessible(string language, string title)
        {
            var old = System.Globalization.CultureInfo.CurrentUICulture;
            try
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
                using (var local = new ShortcutManagerForm(new ShortcutProfiles(new ShortcutSettings()), "windows", "Windows"))
                    Assert.That(local.Text, Is.EqualTo(title));
                using (var editor = new ShortcutManagerForm(new ShortcutProfiles(new ShortcutSettings()), "ssh", "SSH"))
                {
                    editor.Size = editor.MinimumSize;
                    editor.Show();
                    var tree = FormTestDriver.Field<TreeView>(editor, "_categories");
                    var list = FormTestDriver.Field<ListView>(editor, "_commands");
                    var profile = FormTestDriver.Field<ComboBox>(editor, "_profile");
                    var scope = FormTestDriver.Field<ComboBox>(editor, "_scope");
                    var manage = editor.Controls.Find("ManageProfiles", true).OfType<Button>().Single();
                    Assert.That(manage.ContextMenu.MenuItems.Count, Is.EqualTo(7));
                    Assert.That(profile.AccessibilityObject.Value, Is.Not.Empty);
                    Assert.That(scope.AccessibilityObject.Value, Is.EqualTo(language == "zh-CN" ? "共享方案" : "Shared profile"));
                    Assert.That(editor.Text, Does.Contain("SSH"));
                    Assert.That(tree.Right, Is.LessThan(list.Left));
                    Assert.That(list.Columns.Cast<ColumnHeader>().Sum(c => c.Width), Is.LessThanOrEqualTo(list.ClientSize.Width));
                    Assert.That(manage.Right, Is.LessThanOrEqualTo(manage.Parent.ClientSize.Width));
                    Assert.That(editor.Controls.Find("Save", true).OfType<Button>().Single().AccessibilityObject.KeyboardShortcut,
                        Is.EqualTo("Alt+O").IgnoreCase);
                }
            }
            finally { System.Globalization.CultureInfo.CurrentUICulture = old; }
        }

        [Test, SetUICulture("zh-CN")]
        public void SearchKeepsArrowKeysInTheTextBoxAndEnterFocusesResults()
        {
            using (var editor = new ShortcutManagerForm(new ShortcutProfiles(new ShortcutSettings()), "windows", "Windows"))
            {
                editor.Show();
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var list = FormTestDriver.Field<ListView>(editor, "_commands");
                var original = list.Items.Cast<ListViewItem>().Select(item => item.Text).ToArray();
                search.Focus();
                search.Text = "重命名会话";
                Assert.That(list.Items.Count, Is.EqualTo(1));
                search.Clear();
                Assert.That(list.Items.Cast<ListViewItem>().Select(item => item.Text), Is.EqualTo(original));
                search.AppendText("Alt+B");
                foreach (var key in new[] { Keys.Down, Keys.Up, Keys.Left, Keys.Right })
                {
                    Assert.That(FormTestDriver.PreprocessPlainKey(search, key), Is.Not.EqualTo(PreProcessControlState.MessageProcessed));
                    var args = new KeyEventArgs(key);
                    FormTestDriver.Invoke(search, "OnKeyDown", args);
                    Assert.That(search.Focused, Is.True, key.ToString());
                    Assert.That(args.Handled, Is.False, key.ToString());
                }
                FormTestDriver.Invoke(search, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                Assert.That(list.Focused, Is.True);
                Assert.That(search.Text, Is.EqualTo("Alt+B"));
            }
        }

        [Test, SetUICulture("zh-CN")]
        public void SearchingAgainPutsTheFirstMatchingActionUnderTheCursor()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            using (var editor = new ShortcutManagerForm(profiles, "ssh", "Test"))
            {
                editor.Show();
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var commands = FormTestDriver.Field<ListView>(editor, "_commands");
                void Find(string text, string id)
                {
                    search.Clear();
                    foreach (var character in text) search.AppendText(character.ToString());
                    Assert.That(commands.SelectedItems.Count, Is.EqualTo(1), text);
                    Assert.That(((ShortcutEntry)commands.SelectedItems[0].Tag).Id, Is.EqualTo(id), text);
                }
                Find("帮助", "MainMenu.Help");
                Find("Git 工作台", Git);
                Find("主窗口 帮助", "MainMenu.Help");
                Find("主窗口 Git 工作台", Git);
            }
        }

        [Test, SetUICulture("zh-CN")]
        public void CategoryTreeShowsOneGroupAndKeepsFocusDuringNavigation()
        {
            using (var editor = new ShortcutManagerForm(new ShortcutProfiles(new ShortcutSettings()), "windows", "Windows"))
            {
                editor.Show();
                System.Windows.Forms.Application.DoEvents();
                var tree = FormTestDriver.Field<TreeView>(editor, "_categories");
                var list = FormTestDriver.Field<ListView>(editor, "_commands");
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var profile = FormTestDriver.Field<ComboBox>(editor, "_profile");
                var scope = FormTestDriver.Field<ComboBox>(editor, "_scope");
                var manage = editor.Controls.Find("ManageProfiles", true).OfType<Button>().Single();
                foreach (Control field in new Control[] { profile, scope, manage, search })
                {
                    Assert.That(field.Focused, Is.True, field.AccessibleName);
                    FormTestDriver.PreprocessPlainKey(field, Keys.Tab);
                }
                Assert.That(tree.Focused, Is.True);
                Assert.That(tree.AccessibleName, Is.EqualTo("分类"));
                Assert.That(tree.SelectedNode.Text, Is.EqualTo("主窗口与区域切换"));
                Assert.That(tree.Nodes.Count, Is.EqualTo(11));
                Assert.That(list.Columns.Count, Is.EqualTo(2));
                Assert.That(list.Columns[1].Text, Is.Empty);
                Assert.That(list.HeaderStyle, Is.EqualTo(ColumnHeaderStyle.None));
                Assert.That(list.Items.Count, Is.InRange(2, 20));
                var shown = new HashSet<string>();
                foreach (TreeNode group in tree.Nodes)
                {
                    tree.SelectedNode = group;
                    Assert.That(list.Items.Count, Is.GreaterThan(0), group.Text);
                    foreach (ListViewItem row in list.Items)
                        Assert.That(shown.Add(((ShortcutEntry)row.Tag).Id), Is.True, row.Text);
                }
                Assert.That(shown, Is.EquivalentTo(new ShortcutCatalog().Entries.Keys));
                var git = tree.Nodes.Cast<TreeNode>().Single(n => n.Text == "Git");
                tree.SelectedNode = git;
                Assert.That(git.Nodes.Count, Is.EqualTo(3));
                Assert.That(((ShortcutEntry)list.Items[0].Tag).Id, Is.EqualTo(Git));
                Assert.That(list.Items[0].Text, Is.EqualTo("打开 Git 工作台"));
                Assert.That(list.Items[0].SubItems[1].Text, Is.EqualTo("Alt+B"));
                Assert.That(((ShortcutEntry)list.Items[1].Tag).Id, Is.EqualTo("GitWorkbenchForm.Button.BranchesAndCommits"));
                Assert.That(tree.Focused, Is.True);
                Assert.That(FormTestDriver.PreprocessPlainEnter(tree), Is.EqualTo(PreProcessControlState.MessageProcessed));
                Assert.That(list.Focused, Is.True);
                Assert.That(list.FocusedItem, Is.SameAs(list.Items[0]));
                Assert.That(list.FocusedItem.Selected, Is.True);
                Assert.That(FormTestDriver.Invoke<bool>(editor, "ProcessDialogKey", Keys.Shift | Keys.Tab), Is.True);
                Assert.That(tree.Focused, Is.True);
                FormTestDriver.PreprocessPlainKey(tree, Keys.Tab);
                Assert.That(list.Focused, Is.True);
                Assert.That(FormTestDriver.Invoke<bool>(editor, "ProcessCmdKey", new Message(), Keys.Control | Keys.F), Is.True);
                Assert.That(search.Focused, Is.True);
                search.Text = "重命名会话";
                Assert.That(list.Items.Count, Is.EqualTo(1));
                Assert.That(list.Items[0].Text, Does.Contain("工作区与会话"));
                Assert.That(list.Items[0].SubItems.Count, Is.EqualTo(2));
                Assert.That(FormTestDriver.ProcessCmdKey(editor, Keys.Tab), Is.True);
                Assert.That(list.Focused, Is.True);
                Assert.That(search.Text, Is.EqualTo("重命名会话"));
                Assert.That(FormTestDriver.ProcessCmdKey(editor, Keys.Shift | Keys.Tab), Is.True);
                Assert.That(search.Focused, Is.True);
                Assert.That(FormTestDriver.Invoke<bool>(editor, "ProcessCmdKey", new Message(), Keys.Escape), Is.True);
                Assert.That(search.Text, Is.Empty);
                Assert.That(tree.SelectedNode, Is.SameAs(git));
                Assert.That(tree.Focused, Is.True);
            }
        }

        [Test, SetUICulture("zh-CN")]
        public void ChangeKeepsFilteredListAndCategoryResetOnlyAffectsItsOwnTarget()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            profiles.Overrides("ssh")["Reading.Left"] = (int)Keys.F7;
            profiles.Overrides("windows")[Git] = (int)(Keys.Alt | Keys.Z);
            using (var editor = new ShortcutManagerForm(profiles, "ssh", "Test"))
            {
                editor.Show();
                FormTestDriver.Field<ComboBox>(editor, "_scope").SelectedItem = "仅当前目标";
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var list = FormTestDriver.Field<ListView>(editor, "_commands");
                search.Text = "打开 Git 工作台";
                FormTestDriver.Invoke(editor, "Change", (Keys?)(Keys.Alt | Keys.Z));
                Assert.That(search.Text, Is.EqualTo("打开 Git 工作台"));
                Assert.That(((ShortcutEntry)list.SelectedItems[0].Tag).Id, Is.EqualTo(Git));
                Assert.That(profiles.Overrides("ssh")[Git], Is.EqualTo((int)(Keys.Alt | Keys.Z)));
                Assert.That(list.ContextMenu, Is.Not.Null);
                FormTestDriver.Invoke(editor, "RestoreCategory");
                Assert.That(profiles.Overrides("ssh").ContainsKey(Git), Is.False);
                Assert.That(profiles.Overrides("ssh").ContainsKey("Reading.Left"), Is.True);
                Assert.That(profiles.Overrides("windows").ContainsKey(Git), Is.True);
            }
        }

        [Test, SetUICulture("zh-CN")]
        public void DeleteDoesNotPinAnAlreadyEmptySharedShortcut()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            profiles.Assigned("windows").Keys["Session.Rename"] = 0;
            using (var editor = new ShortcutManagerForm(profiles, "windows", "Test"))
            {
                editor.Show();
                FormTestDriver.Field<ComboBox>(editor, "_scope").SelectedItem = "仅当前目标";
                FormTestDriver.Field<TextBox>(editor, "_search").Text = "重命名会话";
                var list = FormTestDriver.Field<ListView>(editor, "_commands");
                FormTestDriver.Invoke(list, "OnKeyDown", new KeyEventArgs(Keys.Delete));
                profiles.Assigned("windows").Keys.Clear();
                Assert.That(profiles.Effective("windows"), Is.Empty);
            }
        }

        [TestCase("Alt+B", Git, Keys.Alt | Keys.Z)]
        [TestCase("Ctrl+F", "Command.Find", Keys.Control | Keys.Shift | Keys.F12)]
        public void RenamingSearchedShortcutKeepsFocusOnSameAction(string query, string id, Keys key)
        {
            using (var editor = new ShortcutManagerForm(new ShortcutProfiles(new ShortcutSettings()), "windows", "Test"))
            {
                editor.Show();
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var list = FormTestDriver.Field<ListView>(editor, "_commands");
                search.Text = query;
                Assert.That(((ShortcutEntry)list.SelectedItems[0].Tag).Id, Is.EqualTo(id));
                FormTestDriver.Invoke(editor, "Change", (Keys?)key);
                Assert.That(list.Focused, Is.True);
                Assert.That(((ShortcutEntry)list.SelectedItems[0].Tag).Id, Is.EqualTo(id));
                Assert.That(list.SelectedItems[0].SubItems.Count, Is.EqualTo(2));
                Assert.That(list.SelectedItems[0].SubItems[1].Text, Is.EqualTo(ShortcutRuntime.Format(key)));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OldSwapsDoNotBlockUnrelatedTargetWhenAControlBecomesFixed(bool shared)
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var layer = shared ? profiles.Assigned("ssh").Keys : profiles.Overrides("ssh");
            layer["MainForm.Button.Attach"] = (int)(Keys.Alt | Keys.H);
            layer["MainMenu.Help"] = (int)(Keys.Alt | Keys.B);
            layer[Git] = (int)(Keys.Alt | Keys.A);
            layer["Command.Find"] = 0;
            profiles.Overrides("windows")["Session.Rename"] = (int)Keys.F7;
            var migrated = FormTestDriver.InvokeStatic<ShortcutProfiles>(typeof(ShortcutManagerMenu), "ReadProfiles", profiles.Settings);
            var catalog = new ShortcutCatalog();
            Assert.That(catalog.Valid(migrated.Effective("ssh")), Is.True);
            Assert.That(migrated.Effective("ssh").Keys, Is.EquivalentTo(new[] { "Command.Find" }));
            Assert.That(migrated.Effective("windows")["Session.Rename"], Is.EqualTo((int)Keys.F7));
        }

        [Test]
        public void CannotRestoreOnlyOneHalfOfASwapBetweenCategories()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var catalog = new ShortcutCatalog();
            Assert.That(catalog.TryChange(profiles, "windows", false, Git, Keys.Alt | Keys.H, ShortcutConflict.Swap), Is.True);
            var before = profiles.Effective("windows");
            using (var editor = new ShortcutManagerForm(profiles, "windows", "Test"))
            {
                FormTestDriver.Field<ComboBox>(editor, "_scope").SelectedIndex = 1;
                Assert.That(FormTestDriver.Invoke<bool>(editor, "TryRestore", catalog.Entries[Git].Category.Actions), Is.False);
                Assert.That(profiles.Effective("windows"), Is.EquivalentTo(before));
            }
        }

        [Test]
        public void RecordingDoesNotTriggerTheHelpMenuAndEscapeCancels()
        {
            var entry = new ShortcutCatalog().Entries[Git];
            using (var dialog = new ShortcutCaptureForm(entry))
            {
                dialog.Show();
                Assert.That(dialog.MinimumSize.Width, Is.Positive);
                Assert.That(dialog.FormBorderStyle, Is.EqualTo(FormBorderStyle.Sizable));
                var cancel = (Button)dialog.CancelButton;
                Assert.That(cancel.AccessibleName, Is.EqualTo(cancel.Text).And.Not.Empty);
                var msg = Message.Create(dialog.Handle, 0x0104, (IntPtr)Keys.H, IntPtr.Zero);
                Assert.That(FormTestDriver.Invoke<bool>(dialog, "ProcessCmdKey", msg, Keys.Alt | Keys.H), Is.True);
                Assert.That(dialog.Recorded, Is.EqualTo(Keys.Alt | Keys.H));
                Assert.That(dialog.DialogResult, Is.EqualTo(DialogResult.OK));
            }
            using (var dialog = new ShortcutCaptureForm(entry))
            {
                dialog.Show();
                var msg = Message.Create(dialog.Handle, 0x0100, (IntPtr)Keys.Escape, IntPtr.Zero);
                FormTestDriver.Invoke<bool>(dialog, "ProcessCmdKey", msg, Keys.Escape);
                Assert.That(dialog.DialogResult, Is.EqualTo(DialogResult.Cancel));
            }
        }
    }
}
