using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture, Apartment(ApartmentState.STA), NonParallelizable]
    public sealed class ShortcutBindingTests
    {
        private const string Git = "MainForm.Button.DiffWorkbench";
        private const string Help = "MainMenu.Help";
        private const string History = "GitWorkbenchForm.Button.BranchesAndCommits";
        private readonly ShortcutCatalog _catalog = new ShortcutCatalog();

        [TestCase(Keys.Control | Keys.Shift | Keys.Left)]
        [TestCase(Keys.Control | Keys.Shift | Keys.Right)]
        [TestCase(Keys.Control | Keys.Insert)]
        public void ShortcutCannotOverrideWordSelectionOrCopy(Keys chord)
        {
            Assert.That(_catalog.Entries["Command.Messages"].Accepts(chord), Is.False);
            var saved = new Dictionary<string, int> { ["Command.Messages"] = (int)chord, ["Session.Rename"] = (int)Keys.F7 };
            Assert.That(_catalog.Valid(saved), Is.False);
            _catalog.KeepSupported(saved);
            Assert.That(saved.Keys, Is.EquivalentTo(new[] { "Session.Rename" }));
        }

        [Test]
        public void OnlyActionShortcutsCanBeEditedOrImported()
        {
            var entries = _catalog.Entries;
            foreach (var id in new[] { Git, Help, History, "Command.Open", "Command.New", "Session.Rename",
                "Navigate.H", "MainForm.Button.Stop", "VoiceChat.Button.Start", "GitWorkbenchForm.Button.Push" })
                Assert.That(entries.ContainsKey(id), Is.True, id);
            foreach (var id in new[] { "Common.OK", "Common.Cancel", "Shortcuts.Manager", "Shortcuts.Record",
                "OptionsForm.FontSize", "MainForm.Session.Rename", "MainForm.ExitAll.Menu", "AppServerFileBrowserForm.Menu.Delete",
                "GitCommitHistoryForm.Menu.CopySubject", "ApprovalRequestForm.Button.AllowOnce.Generic",
                "Settings.Menu.Options", "GitWorkbenchForm.Label.CommitBody", "Prefixes.Edit", "Pairs.New" })
            {
                Assert.That(entries.ContainsKey(id), Is.False, id);
                Assert.That(_catalog.Valid(new Dictionary<string, int> { [id] = 0 }), Is.False);
            }
            Assert.That(entries.Values.Any(x => x.Id.Contains(".Menu.")), Is.False);
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [History] = (int)(Keys.Alt | Keys.M) }), Is.False);
        }

        [TestCase(Git, Keys.F, "MainMenu.File")]
        [TestCase("Command.Messages", Keys.G, "MainMenu.Git")]
        [TestCase("Session.Close", Keys.F, "MainMenu.File")]
        [TestCase("MainForm.Button.Send", Keys.G, "MainMenu.Git")]
        public void SessionToolButtonsKeepTheirKeysEvenWhenTheMainMenuChanges(string id, Keys letter, string menu)
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var key = Keys.Alt | letter;
            Assert.That(_catalog.TryChange(profiles, "windows", true, id, key, ShortcutConflict.Swap), Is.False);
            Assert.That(profiles.Effective("windows"), Is.Empty);
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [menu] = 0, [id] = (int)key }), Is.False);
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [menu] = (int)key }), Is.True);
        }

        [Test]
        public void ConflictIsScopedAndCanSwapNativeMenuWithButton()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var local = profiles.Overrides("ssh");
            var h = Keys.Alt | Keys.H;
            Assert.That(_catalog.Conflicts(Git, h, local), Is.EqualTo(new[] { Help }));
            Assert.That(_catalog.TryChange(profiles, "ssh", false, Git, h, ShortcutConflict.Cancel), Is.False);
            Assert.That(local, Is.Empty);
            Assert.That(_catalog.TryChange(profiles, "ssh", false, Git, h, ShortcutConflict.Swap), Is.True);
            var active = profiles.Effective("ssh");
            Assert.That(active[Help], Is.EqualTo((int)(Keys.Alt | Keys.B)));
            Assert.That(active[Git], Is.EqualTo((int)h));
            Assert.That(active.ContainsKey(History), Is.False);
            Assert.That(profiles.Effective("windows"), Is.Empty);
            Assert.That(_catalog.TryChange(profiles, "ssh", false, Git, null, ShortcutConflict.Cancel), Is.False);
            Assert.That(_catalog.TryChange(profiles, "ssh", false, Git, null, ShortcutConflict.Swap), Is.True);
            Assert.That(profiles.Effective("ssh")[Help], Is.EqualTo((int)h));
            Assert.That(profiles.Effective("ssh").ContainsKey(Git), Is.False);
        }

        [TestCase(Keys.Z)]
        [TestCase(Keys.D3)]
        [TestCase(Keys.D4)]
        [TestCase(Keys.D5)]
        public void FixedControlsOnlyReserveKeysInTheirWindowAndForGlobalHotkeys(Keys key)
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [Git] = (int)(Keys.Alt | key) }), Is.True);
            Assert.Catch<InvalidOperationException>(() => ShortcutManagerMenu.CheckGlobalKey(
                profiles, _catalog, MyCodex.Shared.Constants.MainWindowHotKeyConfig.ModifierAlt, (int)key, true));
        }

        [Test]
        public void GlobalHotKeyCannotStealKeysFromSecondaryWindows()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            Assert.Catch<InvalidOperationException>(() => ShortcutManagerMenu.CheckGlobalKey(
                profiles, _catalog, MyCodex.Shared.Constants.MainWindowHotKeyConfig.ModifierControl, (int)Keys.S, true));
            Assert.DoesNotThrow(() => ShortcutManagerMenu.CheckGlobalKey(
                profiles, _catalog, MyCodex.Shared.Constants.MainWindowHotKeyConfig.ModifierControl, (int)Keys.S, false));
        }

        [TestCase("zh-CN", Keys.O)]
        [TestCase("en-US", Keys.J)]
        public void RejectConflictInAnotherUserInterfaceLanguage(string language, Keys key)
        {
            var old = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var catalog = new ShortcutCatalog();
                Assert.That(catalog.Valid(new Dictionary<string, int> { [Git] = (int)(Keys.Alt | key) }), Is.False);
                Assert.That(catalog.Valid(new Dictionary<string, int> { [Git] = (int)(Keys.Alt | Keys.H),
                    [Help] = (int)(Keys.Alt | Keys.B) }), Is.True);
                Assert.That(catalog.Valid(new Dictionary<string, int> { ["MainForm.ImportSync.Menu"] = (int)Keys.D }), Is.False);
                Assert.That(catalog.Valid(new Dictionary<string, int> { ["Attachment.Remove"] = (int)(Keys.Control | Keys.W) }), Is.False);
            }
            finally { CultureInfo.CurrentUICulture = old; }
        }

        [Test]
        public void SharedButtonsAndTalkKeyCannotStealOtherActions()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var local = profiles.Overrides("windows");
            local["Common.Cancel"] = (int)(Keys.Alt | Keys.D);
            Assert.That(_catalog.Valid(local), Is.False);
            local.Clear();
            local["GuardianDeniedActionApprovalForm.Button.Approve"] = (int)(Keys.Alt | Keys.C);
            Assert.That(_catalog.Valid(local), Is.False);
            local.Clear();
            local["Command.Find"] = (int)(Keys.Control | Keys.F8);
            Assert.Catch<InvalidOperationException>(() => ShortcutManagerMenu.CheckTalk(profiles, _catalog, "windows", (int)Keys.F8));
            Assert.DoesNotThrow(() => ShortcutManagerMenu.CheckTalk(profiles, _catalog, "ssh", (int)Keys.F8));
            local.Clear();
            local["Navigate.H"] = (int)Keys.Z;
            Assert.Catch<InvalidOperationException>(() => ShortcutManagerMenu.CheckGlobalKey(profiles, _catalog,
                MyCodex.Shared.Constants.MainWindowHotKeyConfig.ModifierShift, (int)Keys.Z, false));
            Assert.Catch<InvalidOperationException>(() => ShortcutManagerMenu.CheckGlobalKey(profiles, _catalog,
                MyCodex.Shared.Constants.MainWindowHotKeyConfig.ModifierAlt, (int)Keys.NumPad1, true));
        }

        [Test]
        public void RestoringAnInheritedKeyDoesNotDisableAnotherLanguageDefault()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var id = "MainMenu.File";
            profiles.Overrides("ssh")[id] = (int)(Keys.Alt | Keys.Z);
            Assert.That(_catalog.TryChange(profiles, "ssh", false, id, null, ShortcutConflict.Cancel), Is.True);
            Assert.That(profiles.Overrides("ssh"), Is.Empty);
            Assert.That(_catalog.Valid(new Dictionary<string, int> { ["Refresh.SubAgentWorkbenchForm"] = (int)(Keys.Alt | Keys.S) }), Is.False);
        }

        [TestCase("Refresh.SubAgentWorkbenchForm")]
        [TestCase("Agents.Delete")]
        public void SubagentKeysCannotHideActivity(string id)
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int>
                { ["Command.Activity"] = (int)Keys.F7, [id] = (int)Keys.F7 }), Is.False);
        }

        [Test, SetUICulture("zh-CN")]
        public void CatalogUsesLocalizedScopeNamesAndGroupsVariantButtons()
        {
            var catalog = new ShortcutCatalog();
            var raw = catalog.Entries.Values.Select(x => x.Scope).Distinct()
                .Where(x => !catalog.DescribeScope(x).Any(c => c >= 0x4e00 && c <= 0x9fff)).ToList();
            Assert.That(raw, Is.Empty, string.Join(", ", raw));
            Assert.That(catalog.Entries["Providers.Up"].Default, Is.EqualTo(Keys.Alt | Keys.Up));
            Assert.That(catalog.Entries["Find.Backwards"].Default, Is.EqualTo(Keys.Shift | Keys.Enter));
            Assert.That(catalog.Entries[History].Category.Name, Is.EqualTo("Git 工作台"));
            Assert.That(catalog.Entries.ContainsKey("VoiceChat.Button.Stop"), Is.False);
            Assert.That(catalog.Entries.ContainsKey("GitWorkbenchForm.Button.PushSetUpstream"), Is.False);
            Assert.That(catalog.Categories.SelectMany(c => c.Actions), Is.EquivalentTo(catalog.Entries.Values));
        }

        [Test]
        public void DeleteIsLocalToTheFocusedList()
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int>
                { ["Agents.Delete"] = (int)Keys.Delete, ["Attachment.Remove"] = (int)Keys.Delete }), Is.True);
        }

        [TestCase("Find.Backwards", Keys.Alt | Keys.N)]
        [TestCase("Find.Backwards", Keys.Alt | Keys.P)]
        [TestCase("Files.New", Keys.Alt | Keys.H)]
        [TestCase("Files.New", Keys.Alt | Keys.N)]
        [TestCase("Files.New", Keys.Alt | Keys.X)]
        [TestCase("Refresh.GitWorkbenchForm", Keys.Alt | Keys.D)]
        [TestCase("Reading.Enter", Keys.F5)]
        [TestCase("Attachment.Remove", Keys.F5)]
        public void ReusedControlsRespectTheirHostShortcuts(string id, Keys key)
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [id] = (int)key }), Is.False);
        }

        [Test]
        public void RetiredDialogKeysCannotOverrideFixedControlsInOldProfiles()
        {
            var older = new Dictionary<string, int>
            {
                [Git] = (int)(Keys.Alt | Keys.Z), ["Common.OK"] = 0, ["MainForm.Session.Rename"] = (int)Keys.B,
                [History] = (int)(Keys.Alt | Keys.M), ["GitWorkbenchForm.Label.CommitSubject"] = (int)(Keys.Alt | Keys.H)
            };
            _catalog.KeepSupported(older);
            Assert.That(older.Keys, Is.EquivalentTo(new[] { Git }));
            Assert.That(_catalog.Valid(older), Is.True);
        }

        [Test]
        public void FileMenuKeysDoNotBlockCtrlCommands()
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int>
            {
                ["Files.New"] = (int)(Keys.Control | Keys.N)
            }), Is.True);
        }

        [Test]
        public void NewTargetsReserveTheDefaultTalkKeyOnlyOnTheSharedDefaultProfile()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            Assert.That(_catalog.TryChange(profiles, "windows", true, "Command.Find", Keys.F8, ShortcutConflict.Cancel), Is.False);
            Assert.That(_catalog.TryChange(profiles, "windows", false, "Command.Find", Keys.F8, ShortcutConflict.Cancel), Is.True);
        }

        [TestCase(Keys.Control | Keys.V)]
        [TestCase(Keys.Control | Keys.Enter)]
        [TestCase(Keys.Alt | Keys.F4)]
        [TestCase(Keys.Alt | Keys.Space)]
        [TestCase(Keys.Control | Keys.LButton)]
        public void DoNotInterceptEditingAndSystemKeys(Keys key)
        {
            Assert.That(_catalog.Entries["Command.Find"].Accepts(key), Is.False);
        }

        [Test]
        public void ChangingSharedProfileCannotClobberLocalKeysInAnotherTarget()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            profiles.Overrides("ssh")[Help] = (int)(Keys.Alt | Keys.Z);
            Assert.That(_catalog.TryChange(profiles, "windows", true, Git, Keys.Alt | Keys.Z, ShortcutConflict.Cancel), Is.False);
            Assert.That(profiles.Assigned("windows").Keys, Is.Empty);
        }
    }
}
