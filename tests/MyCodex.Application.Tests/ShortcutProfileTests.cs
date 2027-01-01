using System;
using System.IO;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ShortcutProfileTests
    {
        [Test]
        public void MissingPrimaryCanRecoverThePreviousShortcutRevision()
        {
            var root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shortcuts", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new TargetCatalogStore(root, root, "MyCodex");
            var book = store.LoadShortcuts();
            Assert.That(store.TrySaveShortcuts(book), Is.True);
            File.Move(store.ShortcutFilePath, store.ShortcutFilePath + ".bak");
            Assert.That(store.LoadShortcuts().Revision, Is.EqualTo(1));
            Assert.That(File.Exists(store.ShortcutFilePath), Is.True);
        }

        [Test]
        public void SharedProfileChangesFlowThroughUnlessTargetRebindsOrDisables()
        {
            var root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shortcuts", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new TargetCatalogStore(root, root, "MyCodex");
            var book = store.LoadShortcuts();
            var stale = store.LoadShortcuts();
            var profiles = new ShortcutProfiles(book);
            const string action = "MainForm.Button.DiffWorkbench";
            var dev = profiles.Add("Development");
            profiles.Select("ssh", dev.Id);
            profiles.Select("wsl", dev.Id);
            dev.Keys[action] = (int)(Keys.Alt | Keys.Z);
            profiles.Overrides("ssh")[action] = 0;
            Assert.That(store.TrySaveShortcuts(book), Is.True);
            Assert.That(store.TrySaveShortcuts(stale), Is.False);

            var loaded = new ShortcutProfiles(store.LoadShortcuts());
            Assert.That(loaded.Effective("ssh")[action], Is.Zero);
            Assert.That(loaded.Effective("wsl")[action], Is.EqualTo((int)(Keys.Alt | Keys.Z)));
            Assert.That(loaded.Effective("windows").ContainsKey(action), Is.False);
            loaded.Assigned("wsl").Keys[action] = (int)(Keys.Alt | Keys.H);
            loaded.Overrides("ssh").Remove(action);
            Assert.That(loaded.Effective("ssh")[action], Is.EqualTo((int)(Keys.Alt | Keys.H)));
        }
    }
}
