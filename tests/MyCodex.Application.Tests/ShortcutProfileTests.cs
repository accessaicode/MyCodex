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
        public void FailedShortcutExportPreservesThePreviousFile()
        {
            var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N") + ".json");
            var original = new byte[] { 1, 2, 3 };
            var updated = new byte[] { 4, 5 };
            TargetCatalogStore.ExportShortcuts(file, original);
            using (File.OpenRead(file))
                Assert.That(() => TargetCatalogStore.ExportShortcuts(file, updated),
                    Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(original));
            TargetCatalogStore.ExportShortcuts(file, updated);
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(updated));
        }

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
        public void RecoverInvalidCurrentProfilesButNeverReplaceANewerFileFormat()
        {
            var root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shortcuts", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new TargetCatalogStore(root, root, "MyCodex");
            var book = store.LoadShortcuts();
            Assert.That(store.TrySaveShortcuts(book), Is.True);
            Assert.That(store.TrySaveShortcuts(book), Is.True);
            const string future = @"{""Version"":2}";
            File.WriteAllText(store.ShortcutFilePath, future);
            Assert.That(() => store.LoadShortcuts(), Throws.TypeOf<InvalidDataException>());
            Assert.That(File.ReadAllText(store.ShortcutFilePath), Is.EqualTo(future));
            File.WriteAllText(store.ShortcutFilePath, @"{""Version"":1}");
            Assert.That(store.LoadShortcuts().Revision, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(store.ShortcutFilePath), Is.EqualTo(File.ReadAllBytes(store.ShortcutFilePath + ".bak")));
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
