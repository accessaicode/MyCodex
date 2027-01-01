using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.Updates;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public class UpdateManifestClientTests
    {
        // Old clients still read the runtimes entries; this client must ignore them.
        [Test]
        public void Parse_ReadsAppAndIgnoresLegacyRuntimeEntries()
        {
            var manifest = new UpdateManifestClient("https://gitcode.com/demo/mycodex/raw/main/updates/stable.json")
                .Parse(
                    "{" +
                    "\"schemaVersion\":\"1\"," +
                    "\"channel\":\"stable\"," +
                    "\"packageBaseUrl\":\"https://gitcode.com/demo/mycodex/releases/download/v3.1.0/\"," +
                    "\"app\":{\"version\":\"3.1.0\",\"releaseNotes\":{\"zh-CN\":\"中文日志\",\"en-US\":\"English notes\"},\"asset\":{\"url\":\"MyCodex.exe\",\"sha256\":\"sha256:abc\",\"size\":123}}," +
                    "\"runtimes\":[{\"source\":\"Bundled\",\"version\":\"0.125.0\",\"targetTriple\":\"x86_64-pc-windows-msvc\",\"asset\":{\"url\":\"codex.tgz\",\"fileName\":\"codex.tgz\",\"sha256\":\"def\"}}]" +
                    "}");

            Assert.That(manifest.Channel, Is.EqualTo("stable"));
            Assert.That(manifest.App.Version, Is.EqualTo("3.1.0"));
            Assert.That(manifest.App.ReleaseNotesZhCn, Is.EqualTo("中文日志"));
            Assert.That(manifest.App.ReleaseNotesEnUs, Is.EqualTo("English notes"));
            Assert.That(manifest.App.ReleaseNotes, Is.Null);
            Assert.That(manifest.App.Asset.Sha256, Is.EqualTo("abc"));
        }

        [Test]
        public void ResolveAssetUri_AllowsAbsoluteOrPackageBaseRelativeUrls()
        {
            var client = new UpdateManifestClient("https://gitcode.com/demo/mycodex/raw/main/updates/stable.json");
            var manifest = new UpdateManifest
            {
                PackageBaseUrl = "https://cdn.example.com/mycodex/"
            };

            var absolute = client.ResolveAssetUri(
                new UpdateAssetReference { Url = "https://example.com/file.exe" },
                manifest);
            var relative = client.ResolveAssetUri(
                new UpdateAssetReference { Url = "packages/file.exe" },
                manifest);

            Assert.That(absolute.ToString(), Is.EqualTo("https://example.com/file.exe"));
            Assert.That(relative.ToString(), Is.EqualTo("https://cdn.example.com/mycodex/packages/file.exe"));
        }

        [TestCase("http://example.com/file.exe")]
        [TestCase("ftp://example.com/file.exe")]
        [TestCase(@"\\fileserver\share\file.exe")]
        public void ResolveAssetUri_RejectsInsecureAbsoluteUrls(string url)
        {
            var client = new UpdateManifestClient("https://gitcode.com/demo/mycodex/raw/main/updates/stable.json");

            Assert.That(
                () => client.ResolveAssetUri(new UpdateAssetReference { Url = url }, new UpdateManifest()),
                Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void ResolveAssetUri_RejectsRelativeUrlUnderHttpPackageBase()
        {
            var client = new UpdateManifestClient("https://gitcode.com/demo/mycodex/raw/main/updates/stable.json");

            Assert.That(
                () => client.ResolveAssetUri(
                    new UpdateAssetReference { Url = "packages/file.exe" },
                    new UpdateManifest { PackageBaseUrl = "http://cdn.example.com/mycodex/" }),
                Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void LoadAsync_RejectsHttpManifestUrl()
        {
            var client = new UpdateManifestClient("http://example.invalid/stable.json");

            Assert.That(
                () => client.LoadAsync(CancellationToken.None).GetAwaiter().GetResult(),
                Throws.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void Parse_AllowsLegacyStringReleaseNotes()
        {
            var manifest = new UpdateManifestClient("https://gitcode.com/demo/mycodex/raw/main/updates/stable.json")
                .Parse("{\"app\":{\"version\":\"3.1.0\",\"releaseNotes\":\"legacy notes\",\"asset\":{\"url\":\"MyCodex.exe\",\"sha256\":\"abc\"}}}");

            Assert.That(manifest.App.ReleaseNotes, Is.EqualTo("legacy notes"));
            Assert.That(manifest.App.ReleaseNotesZhCn, Is.Null);
            Assert.That(manifest.App.ReleaseNotesEnUs, Is.Null);
        }

        [Test]
        public void AppUpdateService_RejectsUnsignedManifestAssetEvenWithMatchingSizeAndHash()
        {
            var rootPath = CreateTempDirectory();
            try
            {
                var packagePath = Path.Combine(rootPath, "MyCodex_v99.0.0_Setup.exe");
                File.WriteAllText(packagePath, "installer");
                var sha256 = UpdatePackageDownloader.ComputeSha256Hex(packagePath);
                var manifestPath = Path.Combine(rootPath, "stable.json");
                File.WriteAllText(
                    manifestPath,
                    "{" +
                    "\"app\":{\"version\":\"99.0.0\",\"asset\":{\"url\":\"" + new Uri(packagePath).AbsoluteUri + "\",\"fileName\":\"MyCodex_v99.0.0_Setup.exe\",\"size\":9,\"sha256\":\"" + sha256 + "\"}}" +
                    "}");

                var service = new AppUpdateService(
                    new AppConfigService(Path.Combine(rootPath, "appdata")),
                    new UpdateSettingsSnapshot { ManifestUrl = new Uri(manifestPath).AbsoluteUri });

                var check = service.CheckAsync("3.0.0", CancellationToken.None).GetAwaiter().GetResult();
                Assert.That(check.IsUpdateAvailable, Is.True);
                var failure = Assert.Throws<InvalidOperationException>(() =>
                    service.DownloadAsync(check, CancellationToken.None).GetAwaiter().GetResult());
                Assert.That(failure.Message, Is.EqualTo(MyCodex.Shared.Localization.SharedLocalization.Text(
                    "UpdatePackage.Error.Signature", "missing error")));
                Assert.That(Directory.GetFiles(rootPath, Path.GetFileName(packagePath), SearchOption.AllDirectories),
                    Is.EqualTo(new[] { packagePath }));
            }
            finally
            {
                DeleteDirectory(rootPath);
            }
        }

        [TestCase("v9.0.1", "9.0.1", true)]
        [TestCase("9.0.0.0", "9.0.0", false)]
        [TestCase("9.0.1-beta.1", null, false)]
        public void InstallerVersionIsCheckedBeforeOfferingTheDownload(string raw, string expected, bool newer)
        {
            var root = CreateTempDirectory();
            try
            {
                var path = Path.Combine(root, "stable.json");
                File.WriteAllText(path, "{\"app\":{\"version\":\"" + raw + "\"}}");
                var service = new AppUpdateService(new AppConfigService(root),
                    new UpdateManifestClient(new Uri(path).AbsoluteUri), new UpdatePackageDownloader());
                var task = service.CheckAsync("9.0.0", CancellationToken.None);
                if (expected == null)
                {
                    Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
                    return;
                }
                var result = task.GetAwaiter().GetResult();
                Assert.That(result.LatestVersion, Is.EqualTo(expected));
                Assert.That(result.Package.Version, Is.EqualTo(expected));
                Assert.That(result.IsUpdateAvailable, Is.EqualTo(newer));
            }
            finally { DeleteDirectory(root); }
        }

        [Test]
        public void IgnoredVersionOnlySkipsAutomaticPromptsAcrossTargetsInTheSameChannel()
        {
            var root = CreateTempDirectory();
            try
            {
                AppUpdateService ForTarget(string channel, string target) => new AppUpdateService(
                    new AppConfigService(Path.Combine(root, channel, target), root, channel, Path.Combine(root, channel)),
                    new UpdateSettingsSnapshot());
                var update = new AppUpdateCheckResult { LatestVersion = "9.1.0", IsUpdateAvailable = true };
                var first = ForTarget("MyCodex", "windows");
                Assert.That(first.ShouldPrompt(update, true), Is.True);
                first.IgnoreVersion(update.LatestVersion);

                var other = ForTarget("MyCodex", "wsl");
                Assert.That(other.ShouldPrompt(update, true), Is.False);
                Assert.That(other.ShouldPrompt(update, false), Is.True);
                Assert.That(ForTarget("MyCodex-Dev", "windows").ShouldPrompt(update, true), Is.True);
                update.LatestVersion = "9.1.1";
                Assert.That(other.ShouldPrompt(update, true), Is.True);
            }
            finally { DeleteDirectory(root); }
        }

        [TestCase("zh-CN", Keys.Enter, DialogResult.OK)]
        [TestCase("en-US", Keys.Escape, DialogResult.Cancel)]
        [Apartment(ApartmentState.STA)]
        public void VerifiedDownloadDefaultsToExitAndInstallAndKeepsCancel(string language, Keys key, DialogResult expected)
        {
            var root = CreateTempDirectory();
            var previous = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(language);
                var service = new AppUpdateService(new AppConfigService(root), new UpdateSettingsSnapshot());
                using (var form = new AppUpdateDownloadForm(service, new AppUpdateCheckResult()))
                {
                    FormTestDriver.DetachShown(form, "AppUpdateDownloadForm_Shown");
                    form.Size = form.MinimumSize;
                    form.Opacity = 0;
                    form.Show();
                    var confirm = FormTestDriver.Field<Button>(form, "_installButton");
                    var cancel = (Button)form.CancelButton;
                    Assert.That(confirm.Enabled, Is.False);
                    var result = new AppUpdateDownloadResult("fixture.exe", "9.1.0", new UpdateAssetReference());
                    FormTestDriver.Invoke(form, "ShowInstallConfirmation", result);
                    Assert.That(form.DownloadResult, Is.SameAs(result));
                    Assert.That(form.AcceptButton, Is.SameAs(confirm));
                    Assert.That(form.ActiveControl, Is.SameAs(confirm));
                    Assert.That(form.CancelButton, Is.SameAs(cancel));
                    Assert.That(confirm.Enabled, Is.True);
                    Assert.That(confirm.AccessibleName, Is.Not.Empty.And.Not.EqualTo(cancel.AccessibleName));
                    Assert.That(confirm.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+I").IgnoreCase);
                    Assert.That(cancel.AccessibilityObject.KeyboardShortcut, Is.EqualTo("Alt+C").IgnoreCase);
                    var status = FormTestDriver.Field<Label>(form, "_statusLabel");
                    Assert.That(status.AccessibilityObject.Name, Is.EqualTo(UiLocalization.Text("AppUpdateDownloadForm.Status.Completed")));
                    foreach (var button in new[] { confirm, cancel })
                    {
                        Assert.That(button.AccessibilityObject.Name, Is.EqualTo(UiLocalization.WithoutMnemonic(button.Text)));
                        Assert.That(button.AccessibilityObject.Description, Is.Null.Or.Empty);
                    }
                    Assert.That(confirm.TabIndex, Is.LessThan(cancel.TabIndex));
                    Assert.That(status.GetPreferredSize(status.Size).Height, Is.LessThanOrEqualTo(status.Height));
                    Assert.That(confirm.Visible && cancel.Visible, Is.True);
                    Assert.That(confirm.Parent.ClientRectangle.Contains(confirm.Bounds), Is.True);
                    Assert.That(cancel.Parent.ClientRectangle.Contains(cancel.Bounds), Is.True);
                    Assert.That(confirm.Bounds.IntersectsWith(cancel.Bounds), Is.False);
                    Assert.That(FormTestDriver.PreprocessPlainKey(form.ActiveControl, key), Is.EqualTo(PreProcessControlState.MessageProcessed));
                    Assert.That(form.DialogResult, Is.EqualTo(expected));
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentUICulture = previous;
                DeleteDirectory(root);
            }
        }

        [Test, Apartment(ApartmentState.STA)]
        public void CancelledUpdateIgnoresLateProgressAndVerificationErrors()
        {
            var root = CreateTempDirectory();
            try
            {
                var service = new AppUpdateService(new AppConfigService(root), new UpdateSettingsSnapshot());
                using (var form = new AppUpdateDownloadForm(service, new AppUpdateCheckResult()))
                {
                    FormTestDriver.Invoke(form, "CancelButton_Click", form, EventArgs.Empty);
                    var status = FormTestDriver.Field<Label>(form, "_statusLabel");
                    var cancelling = status.Text;
                    FormTestDriver.Invoke(form, "UpdateProgress", new UpdateDownloadProgress { Percentage = 100 });
                    Assert.That(status.Text, Is.EqualTo(cancelling));
                    FormTestDriver.InvokeAndWait(form, "DownloadAsync");
                    Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Cancel));
                    Assert.That(form.DownloadResult, Is.Null);
                }
            }
            finally { DeleteDirectory(root); }
        }

        [Test]
        public void VersionComparer_HandlesVPrefixAndPrereleaseSuffix()
        {
            Assert.That(UpdateVersionComparer.Compare("v3.1.0", "3.0.9"), Is.GreaterThan(0));
            Assert.That(UpdateVersionComparer.Compare("3.1.0-beta.1", "3.1.0"), Is.EqualTo(0));
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "MyCodex-UpdateManifestTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteDirectory(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
    }
}
