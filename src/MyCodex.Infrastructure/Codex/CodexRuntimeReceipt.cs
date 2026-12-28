using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.Codex
{
    // Local change detection following a verified package install. Never trust a version directory alone.
    internal static class CodexRuntimeReceipt
    {
        internal const string FileName = ".mycodex-verified";
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("MyCodex/verified-codex/1");

        internal static byte[] Create(string version, string target, IEnumerable<KeyValuePair<string, string>> files)
        {
            var digest = Digest(version, target, files);
            return ProtectedData.Protect(digest, Purpose, DataProtectionScope.CurrentUser);
        }

        internal static void Save(string codexDirectory, byte[] receipt)
        {
            AtomicFileWriter.Write(Path.Combine(codexDirectory, FileName), output => output.Write(receipt, 0, receipt.Length));
        }

        internal static bool Matches(string codexDirectory, string version, string target)
        {
            var file = new FileInfo(Path.Combine(codexDirectory, FileName));
            var package = Path.Combine(codexDirectory, version, target);
            if (!file.Exists || file.Length > 4096 || (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !File.Exists(CodexRuntimeUpdateService.ResolvePackageCodexExecutablePath(package, target))) return false;
            try
            {
                var digest = ProtectedData.Unprotect(File.ReadAllBytes(file.FullName), Purpose, DataProtectionScope.CurrentUser);
                return digest.SequenceEqual(Digest(version, target, Hashes(package)));
            }
            catch (CryptographicException) { return false; }
        }

        internal static IEnumerable<KeyValuePair<string, string>> Hashes(string package)
        {
            using (var sha = SHA256.Create())
            foreach (var file in EnumerateFiles(package))
                yield return new KeyValuePair<string, string>(file.Substring(package.Length + 1), HashFile(sha, file));
        }

        internal static string HashFile(SHA256 sha, string file)
        {
            // Avoid a 4 KiB disk read per hash block on the large runtime binaries.
            var bufferSize = new FileInfo(file).Length > 128 * 1024 ? 128 * 1024 : 4096;
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize, FileOptions.SequentialScan))
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        private static byte[] Digest(string version, string target, IEnumerable<KeyValuePair<string, string>> files)
        {
            var inventory = new StringBuilder().AppendLine(version).AppendLine(target);
            foreach (var file in files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
                inventory.Append(file.Key.ToUpperInvariant()).Append('|').AppendLine(file.Value.ToUpperInvariant());
            using (var sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(inventory.ToString()));
        }

        internal static IEnumerable<string> EnumerateFiles(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
                if ((item.Attributes & FileAttributes.Directory) == 0) yield return item.FullName;
                else foreach (var file in EnumerateFiles(item.FullName)) yield return file;
            }
        }
    }
}
