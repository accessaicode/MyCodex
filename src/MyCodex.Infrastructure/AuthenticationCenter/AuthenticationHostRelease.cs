using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;

namespace MyCodex.Infrastructure.AuthenticationCenter
{
    internal static class AuthenticationHostRelease
    {
        internal const string Tag = "auth-core-v0.6.2";
        internal const string SourceRevision = "b88878d3c13e4597219b5408bcbb0765f6b5b8fd";
        private const string BaseUrl = "https://api.gitcode.com/api/v5/repos/gcw_SpGZ48lW/mycodex-auth-host/releases/";
        private const long MaxArchiveBytes = 16 * 1024 * 1024;
        private static readonly SemaphoreSlim DownloadGate = new SemaphoreSlim(1, 1);

        // Earlier official Unix builds that this app can still drive, by executable SHA-256 and source revision:
        // same protocol and database schema, with newer features hidden through their capabilities.
        // When moving the pin, add the outgoing release only if that still holds, and drop any that no longer does.
        // 0.3.11-0.4.2 were dropped with 0.5.0, which moved the database schema from 23 to 27.
        // The public 0.5.0 release predates Vault protocol 1.
        // 0.5.1-0.5.4 were dropped with 0.5.5: MyCodex repairs a session before every resume, and their
        // repair shifts the rollout without rebasing Codex's paginated history index, so paginated
        // reads and forks land on the wrong records.
        // 0.5.5 and 0.5.6 were dropped with 0.6.0: they never shipped to users, so no remote target needs them.
        // 0.6.0 was built without guarded vault writes and sync-all, which cloud synchronization requires.
        private static readonly Dictionary<string, string> CompatibleReleases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { AuthenticationHostUpgradeSources.V061LinuxX64, AuthenticationHostUpgradeSources.V061Source },
                { AuthenticationHostUpgradeSources.V061LinuxArm64, AuthenticationHostUpgradeSources.V061Source },
                { AuthenticationHostUpgradeSources.V061MacArm64, AuthenticationHostUpgradeSources.V061Source },
            };

        internal sealed class Archive
        {
            internal string Target;
            internal string Sha256;
            internal string ExecutableSha256;
            internal string System;
            internal string Architecture;
            internal string BundledPath;
            internal string Revision = SourceRevision;
            internal bool Development;

            internal string FileName => "mycodex-auth-host-0.6.2-" + Target + ".tar.gz";
        }

        internal static Archive ForTarget(string system, string architecture)
        {
            var target = RemoteAuthenticationHost.TargetTriple(system, architecture);
            using (var pin = typeof(AuthenticationHostRelease).Assembly.GetManifestResourceStream("MyCodex.UnixAuth." + target))
            {
                if (pin != null)
                {
                    using (var reader = new StreamReader(pin))
                        return BundledArchive(reader.ReadToEnd(), target, system, architecture, AppDomain.CurrentDomain.BaseDirectory);
                }
            }
            switch (target)
            {
                case "x86_64-unknown-linux-gnu":
                    return new Archive { Target = target, System = system, Architecture = architecture,
                        Sha256 = "fc5065b5e0b1c993c68307f6ef2ec856722ba0de296026995427eb8cff8fe629",
                        ExecutableSha256 = "fb8287fc3d085335393e7f5ea59e9d832f93d3392f0403f8237a4e3bb0b3777e" };
                case "aarch64-unknown-linux-gnu":
                    return new Archive { Target = target, System = system, Architecture = architecture,
                        Sha256 = "bf3a7cb754db7eb0c30d3a0e546f8f0040729eb6d2e1d4a5146c1b49f2b3e179",
                        ExecutableSha256 = "9e7b40ff850d3ad221278e0b6a69d25611b1a1d86fe4533d3fc7f957717dae9f" };
                case "aarch64-apple-darwin":
                    return new Archive { Target = target, System = system, Architecture = architecture,
                        Sha256 = "0fd7c7f50c40795e1faca6606d6426c9ef20214a99822bc52a31f1ab732d5988",
                        ExecutableSha256 = "61bda24be20780f65f75fc824bbaa79b27564b9a05fe10aad6da21c2e8101af5" };
                default:
                    throw new AuthenticationCenterException("unsupported_platform");
            }
        }

        private sealed class PackagePin
        {
            public string Archive { get; set; }
            public string Sha256 { get; set; }
            public PackageIdentity Manifest { get; set; }
        }
        private sealed class PackageIdentity
        {
            public string Target { get; set; }
            public string Sha256 { get; set; }
            public string SourceRevision { get; set; }
            public bool? SourceDirty { get; set; }
            public int VaultProtocolVersion { get; set; }
            public bool SupportsSyncAll { get; set; }
            public bool GuardedVaultWrites { get; set; }
        }
        internal static Archive BundledArchive(string json, string target, string system, string architecture, string root)
        {
            var pin = new JavaScriptSerializer { MaxJsonLength = 65536 }.Deserialize<PackagePin>(json);
            var info = pin?.Manifest;
            var archive = new Archive { Target = target, System = system, Architecture = architecture };
            if (info == null || info.VaultProtocolVersion != 1 || !info.SupportsSyncAll || !info.GuardedVaultWrites ||
                info.Target != target || info.SourceDirty == null || pin.Archive != archive.FileName ||
                !IsDigest(pin.Sha256, 64) || !IsDigest(info.Sha256, 64) || !IsDigest(info.SourceRevision, 40))
                throw new AuthenticationCenterException("backend_manifest_invalid");
#if !DEBUG
            if (info.SourceDirty.Value) throw new AuthenticationCenterException("backend_incompatible");
#endif
            archive.BundledPath = Path.Combine(root, "runtime", "auth-core-unix", archive.FileName);
            archive.Sha256 = pin.Sha256;
            archive.ExecutableSha256 = info.Sha256;
            archive.Revision = info.SourceRevision;
            archive.Development = info.SourceDirty.Value;
            return archive;
        }
        private static bool IsDigest(string value, int length) =>
            value != null && value.Length == length && System.Linq.Enumerable.All(value, Uri.IsHexDigit);

        // The caller has already checked the manifest's target and that actualHash is the installed file's.
        internal static bool IsCompatibleRelease(string manifestText, string actualHash)
        {
            var values = new JavaScriptSerializer { MaxJsonLength = 65536 }
                .DeserializeObject(manifestText) as IDictionary<string, object>;
            return values != null && CompatibleReleases.TryGetValue(actualHash, out var source) &&
                Equals(values["sourceRevision"], source) && Equals(values["sourceDirty"], false) &&
                AuthenticationHostUpgradeSources.Contains(values["hostVersion"] as string, source,
                    values["target"] as string, actualHash);
        }

        internal static bool IsInstalledRelease(string manifestText, string actualHash, Archive archive)
        {
            AuthenticationHostArtifact.LoadTarget(manifestText, actualHash, archive.Target);
            var values = new JavaScriptSerializer { MaxJsonLength = 65536 }
                .DeserializeObject(manifestText) as System.Collections.Generic.IDictionary<string, object>;
            return values != null && Equals(values["sourceRevision"], archive.Revision) &&
                Equals(values["sourceDirty"], archive.Development) &&
                string.Equals(actualHash, archive.ExecutableSha256, StringComparison.OrdinalIgnoreCase);
        }

        internal static async Task<string> ReadVerifiedBase64Async(Archive archive, CancellationToken cancellationToken)
        {
            await DownloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return await ReadVerifiedBase64CoreAsync(archive, cancellationToken).ConfigureAwait(false); }
            finally { DownloadGate.Release(); }
        }

        internal static async Task CleanupCacheAsync(string target, string localData = null)
        {
            if (target != "x86_64-unknown-linux-gnu" && target != "aarch64-unknown-linux-gnu" &&
                target != "aarch64-apple-darwin") return;
            await DownloadGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var root = CacheRoot(localData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (!Directory.Exists(root)) return;
                // Do not follow redirected cache directories into user data.
                for (var parent = new DirectoryInfo(root); parent != null; parent = parent.Parent)
                    if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return;
                const string prefix = "auth-core-v";
                var installedVersion = Version.Parse(Tag.Substring(prefix.Length));
                foreach (var directory in Directory.EnumerateDirectories(root, prefix + "*"))
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                    var versionText = Path.GetFileName(directory).Substring(prefix.Length);
                    if (!Version.TryParse(versionText, out var version) || version.ToString() != versionText ||
                        version > installedVersion) continue;
                    var path = Path.Combine(directory, "mycodex-auth-host-" + versionText + "-" + target + ".tar.gz");
                    if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                        File.Delete(path);
                    using (var entries = Directory.EnumerateFileSystemEntries(directory).GetEnumerator())
                        if (entries.MoveNext()) continue;
                    Directory.Delete(directory, false);
                }
            }
            // Cleanup must not turn a completed installation into a failed update.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            catch (AuthenticationCenterException) { }
            finally { DownloadGate.Release(); }
        }

        private static string CacheRoot(string localData)
        {
            if (string.IsNullOrWhiteSpace(localData)) throw new AuthenticationCenterException("backend_download_failed");
            return Path.Combine(localData, "MyCodex", "auth-core", "release-cache");
        }

        private static async Task<string> ReadVerifiedBase64CoreAsync(Archive archive, CancellationToken cancellationToken)
        {
            if (archive.BundledPath != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!File.Exists(archive.BundledPath)) throw new AuthenticationCenterException("backend_integrity_failed");
                using (var file = File.OpenRead(archive.BundledPath))
                using (var reader = new BinaryReader(file))
                using (var hash = SHA256.Create())
                {
                    if (file.Length > MaxArchiveBytes) throw new AuthenticationCenterException("backend_integrity_failed");
                    var bytes = reader.ReadBytes((int)file.Length);
                    if (!string.Equals(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty),
                        archive.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new AuthenticationCenterException("backend_integrity_failed");
                    return Convert.ToBase64String(bytes);
                }
            }
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var cache = Path.Combine(CacheRoot(localData), Tag);
            Directory.CreateDirectory(cache);
            var path = Path.Combine(cache, archive.FileName);
            if (!File.Exists(path) || !Verify(path, archive.Sha256))
            {
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".download";
                try
                {
                    using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
                    using (var response = await client.GetAsync(BaseUrl + Tag + "/attach_files/" + archive.FileName + "/download",
                        HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        if (response.Content.Headers.ContentLength > MaxArchiveBytes)
                            throw new AuthenticationCenterException("backend_download_failed");
                        using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = File.Create(temporary))
                        {
                            var buffer = new byte[65536];
                            int count;
                            while ((count = await source.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                            {
                                if (output.Length + count > MaxArchiveBytes)
                                    throw new AuthenticationCenterException("backend_download_failed");
                                await output.WriteAsync(buffer, 0, count, cancellationToken).ConfigureAwait(false);
                            }
                        }
                    }
                    if (!Verify(temporary, archive.Sha256))
                        throw new AuthenticationCenterException("backend_integrity_failed");
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(temporary, path);
                }
                catch (OperationCanceledException) { throw; }
                catch (AuthenticationCenterException) { throw; }
                catch (Exception) { throw new AuthenticationCenterException("backend_download_failed"); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Convert.ToBase64String(File.ReadAllBytes(path));
        }

        private static bool Verify(string path, string expected)
        {
            if (new FileInfo(path).Length > MaxArchiveBytes) return false;
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return string.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", string.Empty),
                    expected, StringComparison.OrdinalIgnoreCase);
        }
    }
}
