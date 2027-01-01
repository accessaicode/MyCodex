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
            var id = "MainForm.Button.NewWorkspace";
            profiles.Overrides("ssh")[id] = (int)(Keys.Alt | Keys.Z);
            Assert.That(_catalog.TryChange(profiles, "ssh", false, id, null, ShortcutConflict.Cancel), Is.True);
            Assert.That(profiles.Overrides("ssh"), Is.Empty);
            Assert.That(_catalog.Valid(new Dictionary<string, int> { ["Refresh.SubAgentWorkbenchForm"] = (int)(Keys.Alt | Keys.S) }), Is.False);
        }

        [Test, SetUICulture("zh-CN")]
        public void CatalogUsesLocalizedScopeNamesAndGroupsVariantButtons()
        {
            var catalog = new ShortcutCatalog();
            var raw = catalog.Entries.Values.Select(x => x.Scope).Distinct()
                .Where(x => !catalog.DescribeScope(x).Any(c => c >= 0x4e00 && c <= 0x9fff)).ToList();
            Assert.That(raw, Is.Empty, string.Join(", ", raw));
            Assert.That(catalog.Entries["AuthenticationModels.Edit"].Kind, Is.EqualTo(ShortcutKind.Menu));
            Assert.That(catalog.Entries["AuthenticationCenter.Button.MoveUp"].Kind, Is.EqualTo(ShortcutKind.Menu));
            Assert.That(catalog.Entries["Prefixes.Edit"].Default, Is.EqualTo(Keys.F2));
            Assert.That(catalog.Entries["Find.Backwards"].Default, Is.EqualTo(Keys.Shift | Keys.Enter));
            Assert.That(catalog.Entries["Models.Delete"].Default, Is.EqualTo(Keys.Delete));
            Assert.That(catalog.Entries["Pairs.New"].Default, Is.EqualTo(Keys.Insert));
            Assert.That(catalog.Entries.Values.Count(x => x.Id.StartsWith("ApprovalRequestForm.Button.AllowOnce.")), Is.EqualTo(1));
        }

        [TestCase("GitRemoteRepositoriesForm.VisibilityForm.Button.Save", Keys.Alt | Keys.C)]
        [TestCase("Shortcuts.AccountDelete", Keys.Alt | Keys.R)]
        [TestCase("AppServerFileBrowserForm.Menu.Delete", Keys.C)]
        [TestCase("AppServerFileBrowserForm.Menu.Delete", Keys.H)]
        [TestCase("AppServerFileBrowserForm.Menu.NewFile", Keys.H)]
        [TestCase("AppServerFileBrowserForm.Menu.NewFolder", Keys.H)]
        [TestCase("AppServerFileBrowserForm.Button.Home", Keys.Alt | Keys.N)]
        [TestCase("Reading.Enter", Keys.F5)]
        [TestCase("Attachment.Remove", Keys.F5)]
        public void ReusedControlsRespectTheirHostShortcuts(string id, Keys key)
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int> { [id] = (int)key }), Is.False);
        }

        [Test]
        public void FileMenuKeysDoNotBlockCtrlCommands()
        {
            Assert.That(_catalog.Valid(new Dictionary<string, int>
            {
                ["AppServerFileBrowserForm.Menu.NewFile"] = (int)Keys.N,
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
