using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void ShortcutDefaultsAndListActionsAreAvailableWithoutAProfile()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                void Check(string name, Shortcut expected)
                {
                    Assert.That(FormTestDriver.Field<MenuItem>(form, name).Shortcut, Is.EqualTo(expected), name);
                }
                Check("_openWorkspaceFileMenuItem", Shortcut.CtrlO);
                Check("_newSessionFileMenuItem", Shortcut.CtrlN);
                Check("_workspaceNewMenuItem", Shortcut.CtrlO);
                Check("_workspaceAppServerFilesMenuItem", Shortcut.CtrlE);
                Check("_workspaceRemoveMenuItem", Shortcut.Del);
                Check("_sessionNewMenuItem", Shortcut.CtrlN);
                Check("_sessionRenameMenuItem", Shortcut.F2);
                Check("_sessionRemoveMenuItem", Shortcut.Del);
                Check("_removeSelectedAttachmentMenuItem", Shortcut.Del);
                void Press(string field, Keys key)
                {
                    var list = FormTestDriver.Field<ListView>(form, field);
                    var args = new KeyEventArgs(key);
                    FormTestDriver.Invoke(list, "OnKeyDown", args);
                    Assert.That(args.SuppressKeyPress && args.Handled, Is.True, key.ToString());
                }
                Press("_workspaceList", Keys.Delete);
                Press("_sessionList", Keys.Delete);
                Press("_sessionList", Keys.F2);
                Assert.That(FormTestDriver.Invoke<bool>(form, "ProcessCmdKey", new Message(), Keys.Alt | Keys.Enter), Is.True);
            }
        }

        [Test]
        public void ShortcutRebindingKeepsNativeCommands()
        {
            using (var fixture = new TargetFormFixture())
            using (var menu = new ContextMenu())
            {
                int clicks = 0;
                var item = menu.MenuItems.Add("Copy (&Y)", (sender, args) => clicks++);
                void Click(char key)
                {
                    Assert.That(char.ToUpperInvariant(item.Mnemonic), Is.EqualTo(key));
                    var id = GetMenuItemID(menu.Handle, item.Index);
                    SendMessage(fixture.Form.Handle, 0x0111, new IntPtr(id), IntPtr.Zero);
                }
                Click('Y');
                Assert.That(clicks, Is.EqualTo(1));
                foreach (var key in "PZY")
                {
                    clicks = 0;
                    item.Text = "Copy (&" + key + ")";
                    ShortcutRuntime.RefreshMnemonics(menu);
                    Click(key);
                    Assert.That(clicks, Is.EqualTo(1), key.ToString());
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EscapeRespectsWindowCloseSetting(bool hide)
        {
            using (var host = new Panel())
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                FormTestDriver.AttachOfflineMainForm(host, form);
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").CloseSessionWorkbenchOnEscape = hide;
                form.Show();
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.Escape), Is.True);
                Assert.That(form.Visible, Is.EqualTo(!hide));
            }
        }

        [Test]
        public void ShortcutValidationReadsDamagedTargetBackupWithoutRewritingItsConfiguration()
        {
            using (var fixture = new TargetFormFixture(withSshTarget: true))
            {
                var config = fixture.Paths.GetConfigFilePath();
                var ssh = FormTestDriver.Field<TargetProfileSnapshot>(fixture.Form, "_fixedTarget").Id;
                File.Copy(config, config + ".bak", true);
                File.WriteAllText(config, "{");
                var visited = new List<string>();
                Assert.That(fixture.Catalog.TrySaveShortcuts(fixture.Catalog.LoadShortcuts(),
                    (id, modifiers, key, talk) => visited.Add(id)), Is.True);
                Assert.That(visited, Does.Contain(ssh).And.Contain("windows"));
                Assert.That(File.ReadAllText(config), Is.EqualTo("{"));
                File.WriteAllText(config + ".bak", "{");
                Assert.Catch(() => fixture.Catalog.TrySaveShortcuts(fixture.Catalog.LoadShortcuts(),
                    (id, modifiers, key, talk) => { }));
                Assert.That(fixture.Catalog.LoadShortcuts().Revision, Is.EqualTo(1));
            }
        }

        [Test]
        public void RecoveredTalkConflictInAnotherTargetDoesNotBlockLocalShortcuts()
        {
            try
            {
                using (var fixture = new TargetFormFixture(withSshTarget: true))
                {
                    var ssh = FormTestDriver.Field<TargetProfileSnapshot>(fixture.Form, "_fixedTarget").Id;
                    var profiles = new ShortcutProfiles(fixture.Catalog.LoadShortcuts());
                    profiles.Overrides(ssh)["Session.Rename"] = (int)Keys.F7;
                    profiles.Overrides("windows")["Session.Rename"] = (int)Keys.F6;
                    Assert.That(fixture.Catalog.TrySaveShortcuts(profiles.Settings), Is.True);
                    profiles.Overrides("windows")["Session.Rename"] = (int)Keys.F9;
                    Assert.That(fixture.Catalog.TrySaveShortcuts(profiles.Settings), Is.True);
                    var windows = new MyCodex.Infrastructure.Persistence.JsonAppConfigStore(fixture.Catalog.GetPaths("windows"));
                    var config = windows.Load();
                    config.VoiceChat.TalkVirtualKey = (int)Keys.F6;
                    windows.Save(config);
                    File.WriteAllText(fixture.Catalog.ShortcutFilePath, "{");
                    FormTestDriver.Invoke(fixture.Form, "OnActivated", EventArgs.Empty);
                    Assert.That(FormTestDriver.Field<MenuItem>(fixture.Form, "_sessionRenameMenuItem").Shortcut,
                        Is.EqualTo(Shortcut.F7));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }

        [Test]
        public void ShortcutRecoveryDoesNotActivateKeysReservedForVoice()
        {
            try
            {
                using (var fixture = new TargetFormFixture())
                {
                    var profiles = new ShortcutProfiles(fixture.Catalog.LoadShortcuts());
                    profiles.Assigned("windows").Keys["Session.Rename"] = (int)Keys.F7;
                    Assert.That(fixture.Catalog.TrySaveShortcuts(profiles.Settings), Is.True);
                    profiles.Assigned("windows").Keys["Session.Rename"] = (int)Keys.F6;
                    Assert.That(fixture.Catalog.TrySaveShortcuts(profiles.Settings), Is.True);
                    var config = fixture.Config.Load();
                    config.VoiceChat.TalkVirtualKey = (int)Keys.F7;
                    fixture.Config.Save(config);
                    File.WriteAllText(fixture.Catalog.ShortcutFilePath, "{");
                    FormTestDriver.Invoke(fixture.Form, "OnActivated", EventArgs.Empty);
                    Assert.That(FormTestDriver.Field<MenuItem>(fixture.Form, "_sessionRenameMenuItem").Shortcut,
                        Is.Not.EqualTo(Shortcut.F7));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }

        [Test]
        public void ShortcutChangesFromWindowsReachAnOpenSshTargetWithoutReplacingItsOwnBindings()
        {
            try
            {
                using (var fixture = new TargetFormFixture(withSshTarget: true))
                {
                    var ssh = FormTestDriver.Field<TargetProfileSnapshot>(fixture.Form, "_fixedTarget").Id;
                    var profiles = new ShortcutProfiles(fixture.Catalog.LoadShortcuts());
                    profiles.Overrides(ssh)["Session.Rename"] = (int)Keys.F7;
                    profiles.Assigned("windows").Keys["Session.Rename"] = 0;
                    FormTestDriver.Invoke(fixture.Form, "SetHighPriorityStatus", "save failed");
                    var git = FormTestDriver.Field<Button>(fixture.Form, "_diffWorkbenchButton");
                    Assert.That(git.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+B").IgnoreCase);
                    using (var editor = new ShortcutManagerForm(profiles, "windows", "Windows",
                        () => fixture.Catalog.TrySaveShortcuts(profiles.Settings)))
                    {
                        editor.Show();
                        FormTestDriver.Field<TextBox>(editor, "_search").Text = "Alt+B";
                        FormTestDriver.Invoke(editor, "Change", (Keys?)(Keys.Alt | Keys.Z));
                        editor.Controls.Find("Save", true).OfType<Button>().Single().PerformClick();
                    }
                    FormTestDriver.Invoke(fixture.Form, "OnActivated", EventArgs.Empty);
                    Assert.That(git.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+Z").IgnoreCase);
                    Assert.That(FormTestDriver.Field<ToolStripStatusLabel>(fixture.Form, "_statusLabel").Text, Is.EqualTo("save failed"));
                    Assert.That(FormTestDriver.Field<MenuItem>(fixture.Form, "_sessionRenameMenuItem").Shortcut,
                        Is.EqualTo(Shortcut.F7));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }

        [Test]
        public void ShortcutOpenChecksTheCurrentModeEvenWhenTheMenuHasNotReopened()
        {
            try
            {
                using (var fixture = new TargetFormFixture())
                {
                    var form = fixture.Form;
                    var item = FormTestDriver.Field<MenuItem>(form, "_openWorkspaceFileMenuItem");
                    FormTestDriver.DetachMenuClick(form, item, "OnOpenWorkspaceFileMenuItemClick");
                    int clicks = 0;
                    item.Click += (sender, args) => clicks++;
                    var key = Keys.Control | Keys.Alt | Keys.Y;
                    ShortcutRuntime.Apply(new Dictionary<string, int> { ["Command.Open"] = (int)key });
                    item.Enabled = false;
                    Assert.That(FormTestDriver.ProcessCmdKey(form, key), Is.True);
                    Assert.That(clicks, Is.EqualTo(1));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }

        [Test]
        public void ShortcutMenuHintsSurviveRefreshingLocalizedText()
        {
            try
            {
                using (var fixture = new TargetFormFixture())
                {
                    var key = Keys.Control | Keys.Alt | Keys.Y;
                    ShortcutRuntime.Apply(new Dictionary<string, int> { ["Command.New"] = (int)key });
                    FormTestDriver.Invoke(fixture.Form, "ApplyConfiguredUiLanguage");
                    Assert.That(FormTestDriver.Field<MenuItem>(fixture.Form, "_newSessionFileMenuItem").Text,
                        Does.EndWith("\t" + ShortcutRuntime.Format(key)));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }

        [Test]
        public void ShortcutEditorSavesToActiveTargetAndAppliesToRealMenus()
        {
            try
            {
                using (var fixture = new TargetFormFixture())
                {
                    var form = fixture.Form;
                    var settings = FormTestDriver.Field<MenuItem>(form, "_settingsMenuItem");
                    var command = settings.MenuItems.Cast<MenuItem>().Single(i => i.Name == "Shortcuts.Manager");
                    Assert.That(char.ToUpperInvariant(settings.Mnemonic), Is.EqualTo('T'));
                    Assert.That(char.ToUpperInvariant(command.Mnemonic), Is.EqualTo('K'));
                    // WinForms caches the mnemonic once a menu was accessed.
                    Assert.That(char.ToUpperInvariant(FormTestDriver.Field<MenuItem>(form, "_helpMenuItem").Mnemonic), Is.EqualTo('H'));
                    Assert.That(char.ToUpperInvariant(FormTestDriver.Field<MenuItem>(form, "_sessionRenameMenuItem").Mnemonic), Is.EqualTo('E'));
                    Exception error = null;
                    form.BeginInvoke(new Action(() =>
                    {
                        var editor = System.Windows.Forms.Application.OpenForms.OfType<ShortcutManagerForm>().SingleOrDefault();
                        try
                        {
                            Assert.That(editor, Is.Not.Null);
                            var profiles = FormTestDriver.Field<ShortcutProfiles>(editor, "_profiles");
                            var layer = profiles.Overrides("windows");
                            layer["MainForm.Button.DiffWorkbench"] = (int)(Keys.Alt | Keys.H);
                            layer["MainMenu.Help"] = (int)(Keys.Alt | Keys.B);
                            layer["Session.Rename"] = (int)Keys.F7;
                            layer["Command.Open"] = 0;
                            layer["Menu.Settings"] = (int)(Keys.Alt | Keys.Z);
                            var save = editor.Controls.Find("Save", true).OfType<Button>().Single();
                            save.PerformClick();
                        }
                        catch (Exception ex) { error = ex; editor?.Close(); }
                    }));
                    command.PerformClick();
                    if (error != null) throw error;
                    Assert.That(fixture.Catalog.LoadShortcuts().Targets["windows"].Overrides["Command.Open"], Is.Zero);
                    Assert.That(char.ToUpperInvariant(settings.Mnemonic), Is.EqualTo('Z'));
                    Assert.That(char.ToUpperInvariant(command.Mnemonic), Is.EqualTo('K'));
                    Assert.That(settings.MenuItems["Shortcuts.Manager"], Is.SameAs(command));
                    var git = FormTestDriver.Field<Button>(form, "_diffWorkbenchButton");
                    Assert.That(git.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+H").IgnoreCase);
                    var rename = FormTestDriver.Field<MenuItem>(form, "_sessionRenameMenuItem");
                    Assert.That(rename.Shortcut, Is.EqualTo(Shortcut.F7));
                    Assert.That(char.ToUpperInvariant(rename.Mnemonic), Is.EqualTo('E'));
                    Assert.That(FormTestDriver.Field<MenuItem>(form, "_openWorkspaceFileMenuItem").Shortcut, Is.EqualTo(Shortcut.None));
                    Assert.That(char.ToUpperInvariant(FormTestDriver.Field<MenuItem>(form, "_helpMenuItem").Mnemonic), Is.EqualTo('B'));
                }
            }
            finally { ShortcutRuntime.Apply(new Dictionary<string, int>()); }
        }
    }
}
