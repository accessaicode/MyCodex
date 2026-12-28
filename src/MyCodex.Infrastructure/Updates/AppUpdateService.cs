using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Shared.Helpers;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.Updates
{
    public sealed class AppUpdateService
    {
        public static bool StartInstaller(AppUpdateDownloadResult download, string installationDirectory)
        {
            // The user may have left the confirmation dialog open. Keep the file locked through launch.
            var start = CreateInstallerStartInfo(download.InstallerPath, installationDirectory);
            using (File.OpenRead(start.FileName))
            {
                UpdatePackageDownloader.VerifyInstaller(download);
                using (var installer = Process.Start(start))
                    return installer != null;
            }
        }

        internal static ProcessStartInfo CreateInstallerStartInfo(string installerPath, string installationDirectory)
        {
            var installer = Path.GetFullPath(installerPath ?? throw new ArgumentNullException(nameof(installerPath)));
            if (!File.Exists(installer) || !string.Equals(Path.GetExtension(installer), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(SharedLocalization.Text(
                    "AppUpdate.Error.InstallerMissing", "The downloaded installer is unavailable. Download the update again."));
            var installation = Path.GetFullPath(installationDirectory ?? throw new ArgumentNullException(nameof(installationDirectory)))
                .TrimEnd(Path.DirectorySeparatorChar);
            // Setup owns save/cancel, the installation mutex and the final resource check.
            // Starting it must not depend on the client's target discovery or exit dialog.
            return new ProcessStartInfo
            {
                FileName = installer,
                Arguments = "/SP- /MYCODEXUPDATE=1 /LANG=" + (System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
                    ? "chinesesimp" : "english") + " /DIR=" + WindowsCommandLineArgumentEscaper.Quote(installation),
                UseShellExecute = true
            };
        }

        private readonly AppConfigService _appConfigService;
        private readonly UpdateManifestClient _manifestClient;
        private readonly UpdatePackageDownloader _downloader;

        public AppUpdateService(AppConfigService appConfigService, UpdateSettingsSnapshot settings)
            : this(
                  appConfigService,
                  new UpdateManifestClient(settings),
                  new UpdatePackageDownloader())
        {
        }

        public AppUpdateService(
            AppConfigService appConfigService,
            UpdateManifestClient manifestClient,
            UpdatePackageDownloader downloader)
        {
            _appConfigService = appConfigService ?? throw new ArgumentNullException(nameof(appConfigService));
            _manifestClient = manifestClient ?? throw new ArgumentNullException(nameof(manifestClient));
            _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        }

        public async Task<AppUpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken)
        {
            currentVersion = (currentVersion ?? string.Empty).Trim();
            if (!_manifestClient.IsConfigured)
            {
                return new AppUpdateCheckResult
                {
                    CurrentVersion = currentVersion,
                    IsConfigured = false,
                    IsUpdateAvailable = false
                };
            }

            var manifest = await _manifestClient.LoadAsync(cancellationToken).ConfigureAwait(false);
            var appPackage = manifest.App;
            if (appPackage == null || string.IsNullOrWhiteSpace(appPackage.Version))
            {
                throw new InvalidOperationException(SharedLocalization.Text(
                    "AppUpdate.Error.AppPackageMissing",
                    "Update manifest does not include an app package."));
            }

            // Bind the prompt and the signed product version to the same stable release.
            var version = appPackage.Version.Trim();
            if (version.StartsWith("v", StringComparison.OrdinalIgnoreCase)) version = version.Substring(1);
            if (!Version.TryParse(version, out var parsed) || parsed.Build < 0 || parsed.ToString() != version)
                throw new InvalidOperationException(SharedLocalization.Text(
                    "UpdateManifest.Error.Invalid", "Update manifest is invalid."));
            appPackage.Version = parsed.Revision == 0 ? parsed.ToString(3) : version;

            return new AppUpdateCheckResult
            {
                CurrentVersion = currentVersion,
                LatestVersion = appPackage.Version,
                IsConfigured = true,
                IsUpdateAvailable = UpdateVersionComparer.Compare(appPackage.Version, currentVersion) > 0,
                ReleaseNotes = appPackage.ReleaseNotes,
                ReleaseNotesZhCn = appPackage.ReleaseNotesZhCn,
                ReleaseNotesEnUs = appPackage.ReleaseNotesEnUs,
                Manifest = manifest,
                Package = appPackage
            };
        }

        private string IgnoredVersionPath => Path.Combine(_appConfigService.GetSharedDataDirectory(), "config", "ignored-app-version");

        public void IgnoreVersion(string version)
        {
            AtomicFileWriter.WriteText(IgnoredVersionPath, version);
        }

        public bool ShouldPrompt(AppUpdateCheckResult check, bool automatic)
        {
            if (!check.IsUpdateAvailable) return false;
            if (!automatic || !File.Exists(IgnoredVersionPath)) return true;
            try
            {
                return !string.Equals(File.ReadAllText(IgnoredVersionPath), check.LatestVersion, StringComparison.Ordinal);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return true;
            }
        }

        public async Task<AppUpdateDownloadResult> DownloadAsync(
            AppUpdateCheckResult checkResult,
            CancellationToken cancellationToken)
        {
            return await DownloadAsync(checkResult, null, cancellationToken).ConfigureAwait(false);
        }

        public async Task<AppUpdateDownloadResult> DownloadAsync(
            AppUpdateCheckResult checkResult,
            IProgress<UpdateDownloadProgress> progress,
            CancellationToken cancellationToken)
        {
            if (checkResult == null)
            {
                throw new ArgumentNullException(nameof(checkResult));
            }

            if (checkResult.Manifest == null || checkResult.Package == null || checkResult.Package.Asset == null)
            {
                throw new InvalidOperationException(SharedLocalization.Text(
                    "AppUpdate.Error.AppAssetMissing",
                    "Update manifest does not include an app installer asset."));
            }

            // The version comes from the manifest; "..\.." in it must not move the installer out of the update directory.
            var versionDirectoryName = "app";
            if (!string.IsNullOrWhiteSpace(checkResult.Package.Version) &&
                !AppConfigService.TryValidateRuntimePathSegment(checkResult.Package.Version, out versionDirectoryName))
            {
                throw new InvalidOperationException(SharedLocalization.Text(
                    "UpdatePackage.Error.DestinationEscaped",
                    "Update asset destination escapes the download directory."));
            }

            var updateDirectory = Path.Combine(_appConfigService.GetUpdateTempDirectory(), versionDirectoryName);
            var sourceUri = _manifestClient.ResolveAssetUri(checkResult.Package.Asset, checkResult.Manifest);
            return await _downloader.DownloadVerifiedAsync(
                sourceUri,
                checkResult.Package.Asset,
                checkResult.Package.Version,
                updateDirectory,
                progress,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
