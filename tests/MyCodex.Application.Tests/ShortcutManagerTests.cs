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

        [Test]
        public void SearchByShortcutAndSwitchLayerWithoutChangingAnotherTarget()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            profiles.Overrides("ssh")[Git] = (int)(Keys.Alt | Keys.Z);
            using (var editor = new ShortcutManagerForm(profiles, "ssh", "SSH preview"))
            {
                editor.Show();
                System.Windows.Forms.Application.DoEvents();
                var search = FormTestDriver.Field<TextBox>(editor, "_search");
                var commands = FormTestDriver.Field<ListView>(editor, "_commands");
                var scope = FormTestDriver.Field<ComboBox>(editor, "_scope");
                Assert.That(search.Focused, Is.True);
                Assert.That(search.AccessibleName, Is.Not.Empty);
                Assert.That(commands.AccessibleName, Is.Not.Empty);
                Assert.That(scope.AccessibleName, Is.Not.Empty);
                search.Text = "alt+z";
                Assert.That(commands.Items.Cast<ListViewItem>().Any(i => ((ShortcutEntry)i.Tag).Id == Git), Is.True);
                scope.SelectedIndex = 1;
                Assert.That(commands.Items.Cast<ListViewItem>().Any(i => ((ShortcutEntry)i.Tag).Id == Git), Is.False);
                Assert.That(profiles.Effective("windows"), Is.Empty);
                Assert.That(profiles.Effective("ssh").ContainsKey(Git), Is.True);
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

        [Test]
        public void RecordingDoesNotTriggerTheHelpMenuAndEscapeCancels()
        {
            var entry = new ShortcutCatalog().Entries[Git];
            using (var dialog = new ShortcutCaptureForm(entry))
            {
                dialog.Show();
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
