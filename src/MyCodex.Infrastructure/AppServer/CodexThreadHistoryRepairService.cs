using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;

namespace MyCodex.Infrastructure.AppServer
{
    public sealed class CodexThreadHistoryRepairService : IThreadHistoryRepairService
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false, true);
        private readonly List<string> _allowedRoots;
        private readonly Action<string, string, string> _replaceFile;

        public CodexThreadHistoryRepairService()
            : this(new string[0])
        {
        }

        public CodexThreadHistoryRepairService(IEnumerable<string> allowedRoots)
            : this(allowedRoots, File.Replace)
        {
        }

        internal CodexThreadHistoryRepairService(
            IEnumerable<string> allowedRoots,
            Action<string, string, string> replaceFile)
        {
            _replaceFile = replaceFile ?? throw new ArgumentNullException(nameof(replaceFile));
            _allowedRoots = new List<string>();
            foreach (var root in allowedRoots ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                try
                {
                    _allowedRoots.Add(AppServerPathUtilities.NormalizeLocalPath(root));
                }
                catch
                {
                }
            }
        }

        public Task<ThreadHistoryRepairResult> TryRepairInvalidEncryptedContentAsync(ChatSession session)
        {
            if (session == null || string.IsNullOrWhiteSpace(session.SessionPath))
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("session path missing"));
            }

            if (!TryNormalizeRepairTarget(session.SessionPath, out var sessionPath))
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("unsupported session path"));
            }

            var source = new FileInfo(sessionPath);
            if (!source.Exists)
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("session file missing"));
            }

            if (source.Length == 0)
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("session file empty"));
            }

            var temporaryPath = sessionPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var backupPath = sessionPath + "." + Guid.NewGuid().ToString("N") + ".bak";
            try
            {
                // Keep appenders out until File.Replace completes. Windows needs delete sharing for the swap.
                using (var input = new FileStream(sessionPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks: false))
                {
                    int repairCount;
                    using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(output, Utf8NoBom))
                    {
                        repairCount = WriteRepairedHistory(reader, writer);
                    }

                    if (repairCount == 0)
                    {
                        return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("no corrupted encrypted content found"));
                    }

                    VerifyJsonLines(temporaryPath);
                    if (!TryNormalizeRepairTarget(sessionPath, out sessionPath))
                    {
                        return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("unsupported session path"));
                    }

                    var current = new FileInfo(sessionPath);
                    if (!current.Exists || current.Length != source.Length || current.LastWriteTimeUtc != source.LastWriteTimeUtc ||
                        new FileInfo(temporaryPath).Length != source.Length)
                    {
                        return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("session file changed"));
                    }

                    _replaceFile(temporaryPath, sessionPath, backupPath);
                    return Task.FromResult(ThreadHistoryRepairResult.CreateRepaired(repairCount));
                }
            }
            catch (DecoderFallbackException)
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("invalid session encoding"));
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is InvalidDataException ||
                ex is UnauthorizedAccessException ||
                ex is InvalidOperationException ||
                ex is ArgumentException ||
                ex is NotSupportedException)
            {
                return Task.FromResult(ThreadHistoryRepairResult.NotRepaired("repair failed"));
            }
            finally
            {
                TryDeleteTaskOwnedTemporaryFile(temporaryPath);
            }
        }

        private bool TryNormalizeRepairTarget(string sessionPath, out string normalizedPath)
        {
            normalizedPath = null;
            if (string.IsNullOrWhiteSpace(sessionPath) ||
                AppServerPathUtilities.LooksLikeUnixAbsolutePath(sessionPath))
            {
                return false;
            }

            try
            {
                normalizedPath = CodexSessionPathPolicy.ValidateDeletePath(sessionPath, _allowedRoots);
                return string.Equals(Path.GetExtension(normalizedPath), ".jsonl", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static int WriteRepairedHistory(StreamReader reader, StreamWriter writer)
        {
            if (reader.Peek() == '\uFEFF')
            {
                writer.Write((char)reader.Read());
            }

            var repairs = 0;
            var serializer = AppServerJsonValue.CreateSerializer();
            foreach (var line in ReadLinesWithEndings(reader))
            {
                var result = line;
                if (line.IndexOf("encrypted", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    serializer.DeserializeObject(line) is IDictionary<string, object> record)
                {
                    repairs += RepairLine(line, record, out result);
                }

                writer.Write(result);
            }

            return repairs;
        }

        // ReadLine drops mixed CRLF/LF endings and the distinction between a final newline and EOF.
        private static IEnumerable<string> ReadLinesWithEndings(StreamReader reader)
        {
            var buffer = new char[8192];
            var line = new StringBuilder();
            int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                var start = 0;
                int end;
                while ((end = Array.IndexOf(buffer, '\n', start, count - start)) >= 0)
                {
                    line.Append(buffer, start, end - start + 1);
                    yield return line.ToString();
                    line.Clear();
                    start = end + 1;
                }

                line.Append(buffer, start, count - start);
            }

            if (line.Length > 0)
            {
                yield return line.ToString();
            }
        }

        private static void VerifyJsonLines(string path)
        {
            var serializer = AppServerJsonValue.CreateSerializer();
            foreach (var line in File.ReadLines(path, Utf8NoBom))
            {
                if (!string.IsNullOrWhiteSpace(line) && !(serializer.DeserializeObject(line) is IDictionary<string, object>))
                {
                    throw new InvalidDataException("Repaired session history contains an invalid JSON line.");
                }
            }
        }

        private static void TryDeleteTaskOwnedTemporaryFile(string temporaryPath)
        {
            if (string.IsNullOrWhiteSpace(temporaryPath))
            {
                return;
            }

            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
            }
        }

        private static int RepairLine(string line, IDictionary<string, object> record, out string repairedLine)
        {
            repairedLine = line;
            var payload = AppServerJsonValueReader.GetValue(record, "payload") as IDictionary<string, object>;
            var item = payload ?? record;
            var type = AppServerJsonValueReader.GetString(item, "type");
            // Only reasoning is disposable. Compaction summaries require confirmation, and tool data may use the same keys.
            if (!string.IsNullOrEmpty(type) && !string.Equals(type, "reasoning", StringComparison.Ordinal))
            {
                return 0;
            }

            var objectStart = 0;
            if (payload != null)
            {
                var recordType = AppServerJsonValueReader.GetString(record, "type");
                if ((!string.IsNullOrEmpty(recordType) && !string.Equals(recordType, "response_item", StringComparison.Ordinal)) ||
                    !TryLocateProperty(line, 0, "payload", out _, out objectStart))
                {
                    return 0;
                }
            }

            var repairCount = 0;
            foreach (var pair in item)
            {
                if (!(pair.Value is string) ||
                    (!string.Equals(pair.Key, "encrypted_content", StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(pair.Key, "encryptedContent", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (TryLocateProperty(repairedLine, objectStart, pair.Key, out var start, out var valueStart) &&
                    valueStart < repairedLine.Length && repairedLine[valueStart] == '"')
                {
                    var end = FindJsonStringEnd(repairedLine, valueStart);
                    if (end < 0) throw new InvalidDataException();
                    repairedLine = RemoveJsonProperty(repairedLine, start, end + 1);
                    repairCount++;
                }
            }

            return repairCount;
        }

        // Locate only a direct member of the parsed object, skipping nested objects and quoted JSON in tool output.
        private static bool TryLocateProperty(string line, int objectStart, string key, out int start, out int valueStart)
        {
            var depth = 0;
            for (var i = objectStart; i < line.Length; i++)
            {
                if (line[i] == '{' || line[i] == '[')
                {
                    depth++;
                }
                else if (line[i] == '}' || line[i] == ']')
                {
                    if (--depth == 0) break;
                }
                else if (line[i] == '"')
                {
                    var quote = i;
                    i = FindJsonStringEnd(line, quote);
                    if (i < 0) break;
                    if (depth != 1 || i - quote - 1 != key.Length ||
                        string.CompareOrdinal(line, quote + 1, key, 0, key.Length) != 0)
                    {
                        continue;
                    }

                    var colon = SkipWhitespace(line, i + 1);
                    if (colon < line.Length && line[colon] == ':')
                    {
                        start = quote;
                        valueStart = SkipWhitespace(line, colon + 1);
                        return true;
                    }
                }
            }

            start = valueStart = -1;
            return false;
        }

        private static string RemoveJsonProperty(string line, int removeStartIndex, int removeEndIndex)
        {
            var nextIndex = SkipWhitespace(line, removeEndIndex);
            if (nextIndex < line.Length && line[nextIndex] == ',')
            {
                removeEndIndex = nextIndex + 1;
            }
            else
            {
                var previousIndex = PreviousNonWhitespace(line, removeStartIndex - 1);
                if (previousIndex >= 0 && line[previousIndex] == ',')
                {
                    removeStartIndex = previousIndex;
                }
            }

            // Codex paginates by UTF-8 byte offset. JSON whitespace keeps later records in place.
            var length = removeEndIndex - removeStartIndex;
            var padding = new string(' ', Utf8NoBom.GetByteCount(line.Substring(removeStartIndex, length)));
            return line.Remove(removeStartIndex, length).Insert(removeStartIndex, padding);
        }

        private static int SkipWhitespace(string value, int startIndex)
        {
            var index = Math.Max(0, startIndex);
            while (index < value.Length && char.IsWhiteSpace(value[index]))
            {
                index++;
            }

            return index;
        }

        private static int PreviousNonWhitespace(string value, int startIndex)
        {
            var index = Math.Min(value.Length - 1, startIndex);
            while (index >= 0 && char.IsWhiteSpace(value[index]))
            {
                index--;
            }

            return index;
        }

        private static int FindJsonStringEnd(string value, int valueStartIndex)
        {
            var escaped = false;
            for (var i = valueStartIndex + 1; i < value.Length; i++)
            {
                var ch = value[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (ch == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (ch == '"')
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
