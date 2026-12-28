using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.Codex;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.Updates
{
    // The inventory is extracted from Setup, never read from the installation being repaired.
    internal sealed class InstallationPayload
    {
        internal const string KeepNewerCodex = "keep-newer-codex";
        private const string ReceiptPath = @"runtime\codex\" + CodexRuntimeReceipt.FileName;
        private const string ExitMarker = @"tools\installation-exit.version";
        private readonly string _root;
        private readonly string _temp;
        private readonly string _backup;
        private readonly Dictionary<string, string> _hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _directories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _appFiles = new List<string>();
        private readonly HashSet<string> _reuse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string[] _components = { "browser", "browser-host", "codex", "git" };

        internal InstallationPayload(string root, string temp)
        {
            _root = root;
            _temp = temp;
            _backup = Path.Combine(root, ".mc-backup");
            CheckPath(root);
            foreach (var line in File.ReadLines(Path.Combine(temp, "payload.sha256")))
            {
                if (line.Length < 66 || line[64] != '|' || !Regex.IsMatch(line.Substring(0, 64), "^[a-fA-F0-9]{64}$"))
                    throw new InvalidDataException();
                var relative = line.Substring(65);
                var parts = relative.Split('\\');
                if (parts.Any(p => p.Length == 0 || p.EndsWith(".", StringComparison.Ordinal) || p.EndsWith(" ", StringComparison.Ordinal) ||
                    p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || parts[0].Equals(".mc-backup", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                _hashes.Add(relative, line.Substring(0, 64));
                if (!parts[0].Equals("runtime", StringComparison.OrdinalIgnoreCase))
                {
                    _appFiles.Add(relative);
                    continue;
                }
                if (parts.Length < 3) throw new InvalidDataException();
                var group = parts[1];
                var depth = group == "codex" ? 4 : group == "browser" || group == "browser-host" ? 3 : 2;
                if (parts.Length <= depth || (!_components.Contains(group) &&
                    group != "auth-core" && group != "auth-core-unix" && group != "putty")) throw new InvalidDataException();
                var directory = string.Join("\\", parts, 0, depth);
                if (_directories.TryGetValue(group, out var previous) && previous != directory) throw new InvalidDataException();
                _directories[group] = directory;
            }
            if (!_hashes.ContainsKey("MyCodex.exe") || !_directories.ContainsKey("auth-core")) throw new InvalidDataException();
            if (_directories.ContainsKey("codex")) _appFiles.Add(ReceiptPath);
            _appFiles.Add(ExitMarker);
        }

        internal int Run(string action)
        {
            var plan = Path.Combine(_temp, "components.txt");
            if (action == "plan") return Plan(plan);
            foreach (var component in File.ReadAllLines(plan))
            {
                if (component == KeepNewerCodex)
                {
                    if (action == "verify" && !HasNewerRuntime()) throw new InvalidDataException();
                    ExcludeCodex();
                    continue;
                }
                if (!_components.Contains(component)) throw new InvalidDataException();
                _reuse.Add(component);
            }
            switch (action)
            {
                case "stage": Stage(); break;
                case "verify": Verify(); break;
                case "rollback": Rollback(false); break;
                case "rollback-keep": Rollback(true); break;
                case "commit": Commit(); break;
                default: throw new InvalidDataException();
            }
            return 0;
        }

        internal int CheckBeforeClosing(out bool keepNewerCodex)
        {
            keepNewerCodex = false;
            if (File.Exists(At(".mc-backup")) || NeedsRecovery(_root)) return 13;
            keepNewerCodex = HasNewerRuntime();
            if (_directories.ContainsKey("codex") && !keepNewerCodex && Directory.Exists(At(ReceiptPath)))
                throw new InvalidDataException();
            return 0;
        }

        private int Plan(string plan)
        {
            var issue = CheckBeforeClosing(out var keepNewerCodex);
            if (issue != 0) return issue;
            var existing = ExistingInstallation();
            if (keepNewerCodex)
            {
                if (!existing && !AuthenticationInstallationMaintenance.WasInstalled(_root)) return 14;
                ExcludeCodex();
                _reuse.Add(KeepNewerCodex);
            }
            foreach (var relative in _appFiles) At(relative);
            foreach (var component in _directories)
            {
                var directory = At(component.Value);
                if (!existing && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    // A prior installation allows reuse, never replacement of an unowned directory.
                    if (component.Key != "codex" || !AuthenticationInstallationMaintenance.WasInstalled(_root) ||
                        !Intact(component.Value)) return 14;
                    _reuse.Add(component.Key);
                }
                else if (_components.Contains(component.Key) && Intact(component.Value)) _reuse.Add(component.Key);
            }
            File.WriteAllLines(plan, _reuse, Encoding.ASCII);
            return 0;
        }

        // A repair may start with the main EXE missing. Require both of Setup's other markers then.
        private bool ExistingInstallation()
        {
            return File.Exists(At("MyCodex.exe")) ||
                (File.Exists(At(@"tools\installation-exit.version")) && File.Exists(At("unins000.dat")));
        }

        private bool HasNewerRuntime()
        {
            if (!_directories.TryGetValue("codex", out var relative)) return false;
            var parts = relative.Split('\\');
            At(@"runtime\codex");
            var paths = new AppConfigService(_root);
            var latest = paths.GetLatestInstalledBundledCodexVersion(parts[3]);
            if (latest == null || AppConfigService.CompareCodexRuntimeVersions(latest, parts[2]) <= 0) return false;
            CheckPath(paths.GetBundledCodexExecutablePath(latest, parts[3]));
            return true;
        }

        private void ExcludeCodex()
        {
            // A newer runtime belongs to the user. Keep its files and receipt outside the entire transaction.
            _directories.Remove("codex");
            _appFiles.Remove(ReceiptPath);
        }

        private bool Intact(string directory)
        {
            var path = At(directory);
            if (!Directory.Exists(path)) return false;
            var expected = _hashes.Keys.Count(name => name.StartsWith(directory + "\\", StringComparison.OrdinalIgnoreCase));
            var count = 0;
            using (var sha = SHA256.Create())
            {
                foreach (var file in CodexRuntimeReceipt.EnumerateFiles(path))
                {
                    var relative = file.Substring(_root.Length + 1);
                    if (!Matches(relative, sha)) return false;
                    count++;
                }
            }
            return count == expected;
        }

        private bool Matches(string relative, SHA256 sha)
        {
            if (!_hashes.TryGetValue(relative, out var expected)) return false;
            return expected.Equals(CodexRuntimeReceipt.HashFile(sha, Path.Combine(_root, relative)), StringComparison.OrdinalIgnoreCase);
        }

        private void Verify()
        {
            using (var sha = SHA256.Create())
                foreach (var relative in _appFiles)
                {
                    if (relative == ReceiptPath || relative == ExitMarker) continue;
                    At(relative);
                    if (!Matches(relative, sha)) throw new InvalidDataException();
                }
            foreach (var component in _directories)
            {
                if (!Intact(component.Value)) throw new InvalidDataException();
                if (component.Key == "codex") SaveRuntimeReceipt(component.Value);
            }
        }

        private void SaveRuntimeReceipt(string codex)
        {
            var parts = codex.Split('\\');
            // Seal the verified manifest while the previous files can still be restored.
            var files = _hashes.Where(pair => pair.Key.StartsWith(codex + "\\", StringComparison.OrdinalIgnoreCase))
                .Select(pair => new KeyValuePair<string, string>(pair.Key.Substring(codex.Length + 1), pair.Value));
            At(ReceiptPath);
            CodexRuntimeReceipt.Save(At(@"runtime\codex"), CodexRuntimeReceipt.Create(parts[2], parts[3], files));
        }

        internal static bool NeedsRecovery(string root)
        {
            var backup = Path.Combine(root, ".mc-backup");
            if (!Directory.Exists(backup)) return false;
            try
            {
                var marker = Path.Combine(backup, "cleanup.id");
                CheckPath(marker);
                return File.Exists(Path.Combine(backup, "id")) || !File.Exists(marker) ||
                    new FileInfo(marker).Length != 32 || !Guid.TryParseExact(File.ReadAllText(marker), "N", out _);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException)
            {
                return true;
            }
        }

        private void Stage()
        {
            if (File.Exists(At(".mc-backup"))) throw new IOException();
            if (Directory.Exists(_backup))
            {
                if (NeedsRecovery(_root)) throw new IOException();
                CheckTree(_backup);
                DeleteCommittedBackup();
            }
            var marker = Path.Combine(_temp, "backup.id");
            var id = Guid.NewGuid().ToString("N");
            try
            {
                // Never expose a partial marker if either volume runs out of space.
                AtomicFileWriter.WriteText(marker, id);
                Directory.CreateDirectory(_backup);
                AtomicFileWriter.WriteText(Path.Combine(_backup, "id"), id);
            }
            catch
            {
                if (File.Exists(marker)) File.Delete(marker);
                if (Directory.Exists(_backup) && !Directory.EnumerateFileSystemEntries(_backup).Any()) Directory.Delete(_backup);
                throw;
            }
            if (ExistingInstallation()) File.WriteAllText(Path.Combine(_backup, "upgrade"), "1");
            File.WriteAllLines(Path.Combine(_backup, "paths.txt"),
                _appFiles.Select((relative, i) => "f" + i + "|" + relative)
                .Concat(_directories.Select(group => group.Key + "|" + group.Value)));
            for (var i = 0; i < _appFiles.Count; i++)
            {
                var file = At(_appFiles[i]);
                if (File.Exists(file)) File.Copy(file, Path.Combine(_backup, "f" + i));
            }
            foreach (var group in _directories)
            {
                if (_reuse.Contains(group.Key)) continue;
                var directory = At(group.Value);
                if (!Directory.Exists(directory)) continue;
                CheckTree(directory);
                // A short same-volume rename avoids copying hundreds of MB or extending deep browser paths.
                TargetCatalogStore.PublishStagedDirectory(directory, Path.Combine(_backup, group.Key), CheckPath);
            }
            File.WriteAllText(Path.Combine(_backup, "ready"), "1");
        }

        private void Rollback(bool keepBackup)
        {
            if (!File.Exists(Path.Combine(_temp, "backup.id"))) return;
            RequireBackup();
            var ready = File.Exists(Path.Combine(_backup, "ready"));
            foreach (var group in _directories)
            {
                if (_reuse.Contains(group.Key)) continue;
                var previous = Path.Combine(_backup, group.Key);
                var directory = At(group.Value);
                if (ready && Directory.Exists(directory)) DeleteTree(directory);
                if (Directory.Exists(previous))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(directory));
                    TargetCatalogStore.PublishStagedDirectory(previous, directory, CheckPath);
                }
            }
            if (ready)
                for (var i = 0; i < _appFiles.Count; i++)
                {
                    var file = At(_appFiles[i]);
                    var previous = Path.Combine(_backup, "f" + i);
                    if (File.Exists(file)) ClearReadOnly(file);
                    if (File.Exists(previous))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        File.Copy(previous, file, true);
                    }
                    else if (File.Exists(file)) File.Delete(file);
                }
            if (!keepBackup) DeleteTree(_backup);
        }

        private void Commit()
        {
            RequireBackup();
            if (!File.Exists(Path.Combine(_backup, "ready"))) throw new InvalidDataException();
            var upgrade = File.Exists(Path.Combine(_backup, "upgrade"));
            // Once Setup has committed, a locked backup file must not masquerade as a failed rollback.
            File.Move(Path.Combine(_backup, "id"), Path.Combine(_backup, "cleanup.id"));
            DeleteCommittedBackup();
            if (upgrade) RemoveRetiredComponents();
        }

        private void DeleteCommittedBackup()
        {
            CheckPath(_backup);
            var marker = Path.Combine(_backup, "cleanup.id");
            foreach (var directory in Directory.GetDirectories(_backup)) DeleteTree(directory);
            foreach (var file in Directory.GetFiles(_backup))
            {
                if (string.Equals(file, marker, StringComparison.OrdinalIgnoreCase)) continue;
                CheckPath(file);
                ClearReadOnly(file);
                File.Delete(file);
            }
            var id = File.ReadAllText(marker);
            File.Delete(marker);
            try { Directory.Delete(_backup); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                if (Directory.Exists(_backup) && !Directory.EnumerateFileSystemEntries(_backup).Any())
                    AtomicFileWriter.WriteText(At(@".mc-backup\cleanup.id"), id);
                throw;
            }
        }

        private void RemoveRetiredComponents()
        {
            foreach (var path in new[] { "computer-use", @"browser-use\host", @"runtime\cua", @"runtime\computer-use",
                @"runtime\node", @"runtime\auth-center", @"runtime\relay" })
                if (Directory.Exists(At(path))) DeleteTree(At(path));
            if (!_directories.ContainsKey("auth-core-unix") && Directory.Exists(At(@"runtime\auth-core-unix")))
                DeleteTree(At(@"runtime\auth-core-unix"));
            var retiredScript = At(@"tools\Update-AuthenticationHosts.ps1");
            if (File.Exists(retiredScript)) File.Delete(retiredScript);
            var retiredReader = At(@"tts\byctrl\byctrl-x64.dll");
            if (File.Exists(retiredReader))
            {
                ClearReadOnly(retiredReader);
                File.Delete(retiredReader);
            }
            var readerDirectory = Path.GetDirectoryName(retiredReader);
            if (Directory.Exists(readerDirectory) && !Directory.EnumerateFileSystemEntries(readerDirectory).Any())
                Directory.Delete(readerDirectory);
            foreach (var group in new[] { "browser", "browser-host", "codex" })
            {
                if (!_directories.TryGetValue(group, out var active)) continue;
                var parts = active.Split('\\');
                var parent = At(Path.Combine("runtime", group));
                foreach (var path in Directory.GetDirectories(parent))
                {
                    var name = Path.GetFileName(path);
                    if (group == "codex")
                    {
                        if (AppConfigService.ParseCodexRuntimeVersion(name) == null ||
                            AppConfigService.CompareCodexRuntimeVersions(name, parts[2]) >= 0) continue;
                        var target = Path.Combine(path, parts[3]);
                        CheckPath(target);
                        if (File.Exists(CodexRuntimeUpdateService.ResolvePackageCodexExecutablePath(target, parts[3])))
                            using (var reservation = new SharedRuntimeMutationReservation(parent))
                                reservation.RemoveUnusedVersion(target);
                        if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
                    }
                    else if (name != parts[2] && Regex.IsMatch(name, group == "browser" ? "^b[0-9]+$" : "^h[0-9]+$") &&
                        File.Exists(Path.Combine(path, group == "browser" ? "bundle.json" : "extension-host.exe"))) DeleteTree(path);
                }
            }
        }

        private void RequireBackup()
        {
            CheckTree(_backup);
            if (File.ReadAllText(Path.Combine(_backup, "id")) != File.ReadAllText(Path.Combine(_temp, "backup.id")))
                throw new InvalidDataException();
        }

        private string At(string relative)
        {
            var path = Path.GetFullPath(Path.Combine(_root, relative));
            if (!path.StartsWith(_root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            CheckPath(path);
            return path;
        }

        internal static void CheckPath(string path)
        {
            for (var current = path; current != null; current = Path.GetDirectoryName(current))
            {
                try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        private static void CheckTree(string path)
        {
            CheckPath(path);
            foreach (var file in CodexRuntimeReceipt.EnumerateFiles(path)) { }
        }

        private static void DeleteTree(string path)
        {
            CheckTree(path);
            try { Directory.Delete(path, true); }
            catch (UnauthorizedAccessException)
            {
                // A retired binary may be read-only. Only change files left in the tree being discarded.
                CheckPath(path);
                foreach (var file in CodexRuntimeReceipt.EnumerateFiles(path)) ClearReadOnly(file);
                Directory.Delete(path, true);
            }
        }

        private static void ClearReadOnly(string file)
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
    }
}
