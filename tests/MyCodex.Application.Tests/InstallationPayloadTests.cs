using System;
using System.IO;
using System.Linq;
using MyCodex.Infrastructure.Codex;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.Updates;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class InstallationPayloadTests
    {
        private const string Target = "x86_64-pc-windows-msvc";
        private const string Exe = @"vendor\x86_64-pc-windows-msvc\bin\codex.exe";
        private string _work, _root, _temp, _codex;

        [SetUp]
        public void Prepare()
        {
            _work = Path.Combine(TestContext.CurrentContext.WorkDirectory, "update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            _root = Path.Combine(_work, "app");
            _temp = Path.Combine(_work, "tmp");
            _codex = Path.Combine(_root, "runtime", "codex");
            Directory.CreateDirectory(_temp);
            Put(_root, "MyCodex.exe", "previous client");
            Put(_root, @"runtime\auth-core\mycodex-auth-host.exe", "previous backend");
            Put(_root, @"runtime\git\cmd\git.exe", "previous git");
            WriteManifest("0.178.0");
        }

        [TearDown]
        public void Clean()
        {
            if (Directory.Exists(_work)) Directory.Delete(_work, true);
        }

        [TestCase("missing")]
        [TestCase("unreadable")]
        [TestCase("matching")]
        [TestCase("replaced")]
        public void OlderInstallerLeavesNewerRuntimeAndItsReceiptUntouched(string state)
        {
            const string version = "0.179.0";
            var package = Path.Combine(_codex, version, Target);
            var marker = Path.Combine(_codex, CodexRuntimeReceipt.FileName);
            Put(package, Exe, "newer runtime");
            if (state == "unreadable") Put(_codex, CodexRuntimeReceipt.FileName, "old record");
            if (state == "matching" || state == "replaced")
            {
                CodexRuntimeReceipt.Save(_codex, CodexRuntimeReceipt.Create(version, Target, CodexRuntimeReceipt.Hashes(package)));
            }
            if (state == "replaced") Put(package, Exe, "manual replacement");
            var original = File.Exists(marker) ? File.ReadAllBytes(marker) : null;

            // A newer runtime is outside this transaction, even when its files cannot be opened for reading.
            using (File.Open(Path.Combine(package, Exe), FileMode.Open, FileAccess.Read, FileShare.None))
            using (original == null ? null : File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.That(new InstallationPayload(_root, _temp).CheckBeforeClosing(out _), Is.Zero);
                Assert.That(Run("plan"), Is.Zero);
                Assert.That(File.ReadAllLines(Path.Combine(_temp, "components.txt")), Does.Contain("keep-newer-codex"));
                Assert.That(Run("stage"), Is.Zero);
                InstallChangedFiles();
                Assert.That(Run("verify"), Is.Zero);
                Assert.That(Run("commit"), Is.Zero);
            }
            Assert.That(File.ReadAllText(Path.Combine(_root, "MyCodex.exe")), Is.EqualTo("current client"));
            Assert.That(File.ReadAllText(Path.Combine(package, Exe)), Is.EqualTo(state == "replaced" ? "manual replacement" : "newer runtime"));
            Assert.That(Directory.Exists(Path.Combine(_codex, "0.178.0")), Is.False);
            Assert.That(new AppConfigService(_root).GetLatestInstalledBundledCodexVersion(Target), Is.EqualTo(version));
            Assert.That(File.Exists(marker) ? File.ReadAllBytes(marker) : null, Is.EqualTo(original));
            Assert.That(CodexRuntimeReceipt.Matches(_codex, version, Target), Is.EqualTo(state == "matching"));
        }

        [Test]
        public void MissingPreservedRuntimeAbortsTheUpdateWithoutChangingTheReceipt()
        {
            const string legacyExe = @"vendor\x86_64-pc-windows-msvc\codex\codex.exe";
            var package = Path.Combine(_codex, "0.179.0", Target);
            Put(package, legacyExe, "legacy layout");
            Put(_codex, CodexRuntimeReceipt.FileName, "original");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(File.ReadAllLines(Path.Combine(_temp, "components.txt")), Does.Contain("keep-newer-codex"));
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            File.Delete(Path.Combine(package, legacyExe));
            Assert.Throws<InvalidDataException>(() => Run("verify"));
            Assert.That(Run("rollback"), Is.Zero);
            Assert.That(File.ReadAllText(Path.Combine(_root, "MyCodex.exe")), Is.EqualTo("previous client"));
            Assert.That(File.ReadAllText(Path.Combine(_codex, CodexRuntimeReceipt.FileName)), Is.EqualTo("original"));
        }

        [Test]
        public void SetupChecksTheSameVersionThatTheApplicationWillLaunch()
        {
            Put(Path.Combine(_codex, "0.178.0-beta.1", Target), Exe, "unknown");
            Assert.That(new AppConfigService(_root).GetLatestInstalledBundledCodexVersion(Target), Is.EqualTo("0.178.0-beta.1"));
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(File.ReadAllLines(Path.Combine(_temp, "components.txt")), Does.Contain("keep-newer-codex"));
            WriteManifest("0.179.0-beta.2");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.179.0-beta.2", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            Assert.That(Run("commit"), Is.Zero);
            Assert.That(CodexRuntimeReceipt.Matches(_codex, "0.179.0-beta.2", Target), Is.True);
        }

        [TestCase("0.177.0", "previous", false)]
        [TestCase("0.178.0", "damaged", false)]
        [TestCase("0.178.0", "bundled", true)]
        public void LowerOrSameRuntimeUsesTheInstallerInventory(string installed, string contents, bool reuse)
        {
            var package = Path.Combine(_codex, "0.178.0", Target);
            Put(Path.Combine(_codex, installed, Target), Exe, contents);
            Put(Path.Combine(_codex, "0.179.0", Target), "metadata.json", "no executable");
            Put(_codex, @"0.179.0\aarch64-pc-windows-msvc\vendor\aarch64-pc-windows-msvc\bin\codex.exe", "other architecture");
            Assert.That(Run("plan"), Is.Zero);
            var components = File.ReadAllLines(Path.Combine(_temp, "components.txt"));
            Assert.That(components.Contains("codex"), Is.EqualTo(reuse));
            Assert.That(components, Does.Not.Contain("keep-newer-codex"));
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            if (!reuse) Put(package, Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            Assert.That(Run("commit"), Is.Zero);
            Assert.That(new AppConfigService(_root).GetLatestInstalledBundledCodexVersion(Target), Is.EqualTo("0.178.0"));
            Assert.That(CodexRuntimeReceipt.Matches(_codex, "0.178.0", Target), Is.True);
        }

        [Test]
        public void LateRuntimeUseLeavesTheWholeOldVersionIntact()
        {
            var old = Path.Combine(_codex, "0.177.0", Target);
            Put(old, Exe, "running");
            Put(old, "metadata.json", "old");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            using (File.OpenRead(Path.Combine(old, Exe))) Assert.That(Run("commit"), Is.Zero);
            Assert.That(File.ReadAllText(Path.Combine(old, "metadata.json")), Is.EqualTo("old"));
            Assert.That(File.Exists(Path.Combine(old, Exe)), Is.True);
        }

        [Test]
        public void BusyBackupAfterCommitDoesNotBlockWakeOrTheNextUpdate()
        {
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            var backup = Path.Combine(_root, ".mc-backup");
            using (File.Open(Path.Combine(backup, "paths.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Catch<IOException>(() => Run("commit"));
            Assert.That(InstallationPayload.NeedsRecovery(_root), Is.False);
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            Assert.That(Run("rollback"), Is.Zero);
            Assert.That(Directory.Exists(backup), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(_root, "MyCodex.exe")), Is.EqualTo("current client"));
        }

        [Test]
        public void CannotStartBackupLeavesOriginalFilesAndNoStaleDirectory()
        {
            Assert.That(Run("plan"), Is.Zero);
            Directory.CreateDirectory(Path.Combine(_temp, "backup.id"));
            Assert.Catch<IOException>(() => Run("stage"));
            Assert.That(Directory.GetFiles(_temp, "*.tmp"), Is.Empty);
            Assert.That(Run("rollback"), Is.Zero);
            Assert.That(File.ReadAllText(Path.Combine(_root, "MyCodex.exe")), Is.EqualTo("previous client"));
            Assert.That(Run("plan"), Is.Zero);
        }

        [Test]
        public void RollbackAfterVerificationRestoresThePreviousReceipt()
        {
            Put(_codex, CodexRuntimeReceipt.FileName, "original receipt");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            Assert.That(CodexRuntimeReceipt.Matches(_codex, "0.178.0", Target), Is.True);
            Assert.That(Run("rollback-keep"), Is.Zero);
            Assert.That(File.ReadAllText(Path.Combine(_codex, CodexRuntimeReceipt.FileName)), Is.EqualTo("original receipt"));
            Assert.That(Run("plan"), Is.EqualTo(13));
        }

        [Test]
        public void AVerifiedInstallerCanBeFollowedByAnOlderInstallerWithoutDowngrade()
        {
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            Assert.That(Run("commit"), Is.Zero);
            WriteManifest("0.177.0");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(File.ReadAllLines(Path.Combine(_temp, "components.txt")), Does.Contain("keep-newer-codex"));
            Put(Path.Combine(_codex, "0.178.0", Target), "extra.dll", "user file");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(File.ReadAllLines(Path.Combine(_temp, "components.txt")), Does.Contain("keep-newer-codex"));
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void UpgradeRemovesRetiredReaderAndOnlyEmptyDirectoryAtCommit(bool hasLibrary, bool hasSettings)
        {
            const string library = @"tts\byctrl\byctrl-x64.dll";
            const string settings = @"tts\byctrl\custom.conf";
            var directory = Path.Combine(_root, @"tts\byctrl");
            Directory.CreateDirectory(directory);
            if (hasLibrary)
            {
                Put(_root, library, "legacy reader");
                File.SetAttributes(Path.Combine(_root, library), FileAttributes.ReadOnly);
            }
            if (hasSettings) Put(_root, settings, "user settings");
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
            Assert.That(Run("verify"), Is.Zero);
            Assert.That(Directory.Exists(directory), Is.True);
            Assert.That(File.Exists(Path.Combine(_root, library)), Is.EqualTo(hasLibrary));
            Assert.That(Run("commit"), Is.Zero);
            Assert.That(File.Exists(Path.Combine(_root, library)), Is.False);
            Assert.That(Directory.Exists(directory), Is.EqualTo(hasSettings));
            if (hasSettings) Assert.That(File.ReadAllText(Path.Combine(_root, settings)), Is.EqualTo("user settings"));
        }

        [Test]
        public void RetiringReadOnlyFilesDoesNotBlockTheNextUpgrade()
        {
            var git = Path.Combine(_root, @"runtime\git\cmd\git.exe");
            File.SetAttributes(git, FileAttributes.ReadOnly);
            try
            {
                Assert.That(Run("plan"), Is.Zero);
                Assert.That(Run("stage"), Is.Zero);
                InstallChangedFiles();
                Put(Path.Combine(_codex, "0.178.0", Target), Exe, "bundled");
                Assert.That(Run("verify"), Is.Zero);
                Assert.That(Run("commit"), Is.Zero);
                Assert.That(Run("plan"), Is.Zero);
            }
            finally
            {
                foreach (var file in Directory.EnumerateFiles(_work, "git.exe", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
            }
        }

        [Test]
        public void CorruptCopyRollsBackBothTheApplicationAndTheRuntime()
        {
            Assert.That(Run("plan"), Is.Zero);
            Assert.That(Run("stage"), Is.Zero);
            InstallChangedFiles();
            Put(_root, @"runtime\git\cmd\git.exe", "bad copy");
            Assert.Throws<InvalidDataException>(() => Run("verify"));
            var client = Path.Combine(_root, "MyCodex.exe");
            File.SetAttributes(client, FileAttributes.ReadOnly);
            try { Assert.That(Run("rollback"), Is.Zero); }
            finally { if (File.Exists(client)) File.SetAttributes(client, FileAttributes.Normal); }
            Assert.That(File.ReadAllText(Path.Combine(_root, "MyCodex.exe")), Is.EqualTo("previous client"));
            Assert.That(File.ReadAllText(Path.Combine(_root, @"runtime\auth-core\mycodex-auth-host.exe")), Is.EqualTo("previous backend"));
            Assert.That(File.ReadAllText(Path.Combine(_root, @"runtime\git\cmd\git.exe")), Is.EqualTo("previous git"));
            Assert.That(Directory.Exists(Path.Combine(_root, ".mc-backup")), Is.False);
        }

        [Test]
        public void RejectsLeftoverBackupAndUnownedDirectoriesBeforeWriting()
        {
            var backup = Path.Combine(_root, ".mc-backup");
            Directory.CreateDirectory(backup);
            Put(backup, "cleanup.id", "unrecognized");
            Assert.That(Run("plan"), Is.EqualTo(13));
            Assert.That(InstallationPayload.NeedsRecovery(_root), Is.True);
            File.Delete(Path.Combine(backup, "cleanup.id"));
            Directory.Delete(backup);
            File.Delete(Path.Combine(_root, "MyCodex.exe"));
            Assert.That(Run("plan"), Is.EqualTo(14));
            Assert.That(File.ReadAllText(Path.Combine(_root, @"runtime\git\cmd\git.exe")), Is.EqualTo("previous git"));
            Directory.Move(Path.Combine(_root, "runtime"), Path.Combine(_work, "previous-runtime"));
            Put(Path.Combine(_codex, "0.179.0", Target), Exe, "unowned");
            Assert.That(Run("plan"), Is.EqualTo(14));
            Put(_root, @"tools\installation-exit.version", "fixture");
            Put(_root, "unins000.dat", "fixture");
            Assert.That(Run("plan"), Is.Zero, "A repair can restore a missing executable");
        }

        [Test]
        public void InventoryPathsCannotEscapeInstallation()
        {
            File.AppendAllText(Path.Combine(_temp, "payload.sha256"), new string('A', 64) + @"|..\file");
            Assert.Throws<InvalidDataException>(() => Run("plan"));
        }

        private void InstallChangedFiles()
        {
            Put(_root, "MyCodex.exe", "current client");
            Put(_root, @"runtime\auth-core\mycodex-auth-host.exe", "current backend");
            Put(_root, @"runtime\git\cmd\git.exe", "current git");
        }

        private void WriteManifest(string version)
        {
            var folder = Path.Combine(_work, version);
            Put(folder, "MyCodex.exe", "current client");
            Put(folder, @"runtime\auth-core\mycodex-auth-host.exe", "current backend");
            Put(folder, @"runtime\git\cmd\git.exe", "current git");
            Put(Path.Combine(folder, "runtime", "codex", version, Target), Exe, "bundled");
            File.WriteAllLines(Path.Combine(_temp, "payload.sha256"),
                CodexRuntimeReceipt.Hashes(folder).Select(pair => pair.Value + "|" + pair.Key));
        }

        private int Run(string mode) => new InstallationPayload(_root, _temp).Run(mode);

        private static void Put(string root, string name, string value)
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, value);
        }
    }
}
