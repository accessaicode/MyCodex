using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Shared.Helpers;

namespace MyCodex.Infrastructure.RemoteRelay
{
    internal sealed class CloudTaskOutbox
    {
        private readonly string _root;
        private readonly object _gate = new object();
        // Released when a notice is queued, so the reporter sends it at once instead of on its next poll.
        private readonly SemaphoreSlim _queued = new SemaphoreSlim(0, 1);
        internal const int TitleLimit = 200;
        internal const int TextLimit = 4000;
        private static readonly Regex SessionId = new Regex("^[a-zA-Z0-9_-]{1,128}$");

        public CloudTaskOutbox(string directory) { _root = Path.Combine(directory, "cloud-v2-events"); }

        public class Notice
        {
            public string eventId { get; set; }
            public string sessionId { get; set; }
            public string kind { get; set; }
            public string mode { get; set; }
            public string occurredAt { get; set; }
            // Shown in the phone's notification: the conversation title and the final reply or
            // the request waiting for a decision. Older queued notices have neither.
            public string title { get; set; }
            public string text { get; set; }
        }

        private sealed class StoredNotice : Notice
        {
            public string protectedPreview { get; set; }
        }

        private static byte[] PreviewScope(string account, Notice notice) =>
            Encoding.UTF8.GetBytes("MyCodex/task-preview/" + Guid.Parse(account).ToString("D") + "/" + notice.sessionId + "/" + notice.eventId);

        private static string SerializeNotice(string account, Notice notice)
        {
            var json = new JavaScriptSerializer();
            var stored = new StoredNotice { eventId = notice.eventId, sessionId = notice.sessionId,
                kind = notice.kind, mode = notice.mode, occurredAt = notice.occurredAt };
            if (notice.title != null || notice.text != null)
            {
                var preview = Encoding.UTF8.GetBytes(json.Serialize(new[] { notice.title, notice.text }));
                try
                {
                    stored.protectedPreview = Convert.ToBase64String(ProtectedData.Protect(preview, PreviewScope(account, notice), DataProtectionScope.CurrentUser));
                }
                catch (CryptographicException) { } // When Windows can't protect the preview, queue the routing fields alone.
            }
            return json.Serialize(stored);
        }

        private static Notice ReadNotice(string path, string account)
        {
            var json = new JavaScriptSerializer();
            var stored = json.Deserialize<StoredNotice>(File.ReadAllText(path));
            if (stored.protectedPreview == null) return stored; // Includes notices from earlier builds.
            try
            {
                var preview = ProtectedData.Unprotect(Convert.FromBase64String(stored.protectedPreview), PreviewScope(account, stored), DataProtectionScope.CurrentUser);
                var fields = json.Deserialize<string[]>(Encoding.UTF8.GetString(preview));
                stored.title = fields[0];
                stored.text = fields[1];
            }
            catch (CryptographicException) { } // The reminder can still be delivered without its preview.
            catch (FormatException) { }
            return stored;
        }

        internal static Notice Select(RemoteRelayEvent item)
        {
            if (item?.Payload == null || !item.Payload.TryGetValue("sessionId", out var value) ||
                !(value is string sessionId) || !SessionId.IsMatch(sessionId)) return null;
            string kind, operation;
            switch (item.EventType)
            {
                case RemoteEventTypes.CodingMessageCompleted:
                case RemoteEventTypes.OfficeMessageCompleted:
                    kind = "completed";
                    operation = item.OperationId;
                    break;
                case RemoteEventTypes.ApprovalRequested:
                case RemoteEventTypes.PlanExecutionRequested:
                case RemoteEventTypes.ToolInputRequested:
                    kind = "approval";
                    operation = item.RequestId;
                    break;
                default: return null;
            }
            if (string.IsNullOrEmpty(operation)) return null;
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(sessionId + "\n" + item.EventType + "\n" + operation));
                return new Notice { eventId = new Guid(digest.Take(16).ToArray()).ToString("D"), sessionId = sessionId,
                    mode = item.EventType == RemoteEventTypes.OfficeMessageCompleted || (item.Payload.TryGetValue("mode",out var mode) && Equals(mode,"office")) ? "office" : "coding",
                    kind = kind, occurredAt = DateTime.UtcNow.ToString("o"),
                    title = Clip(item.NoticeTitle, TitleLimit),
                    text = Clip(kind == "completed" ? item.NoticeText : RequestText(item.Payload), TextLimit) };
            }
        }

        /// <summary>What the computer is waiting for: the request's heading, question and summary.</summary>
        internal static string RequestText(System.Collections.Generic.IDictionary<string, object> payload)
        {
            string Read(string key) => payload != null && payload.TryGetValue(key, out var value) ? TextValueHelper.TrimToNull(value as string) : null;
            var parts = new[]
            {
                Read("title"),
                TextValueHelper.TrimToNull(TextValueHelper.FirstNonEmptyTrimmed(Read("questionText"), Read("headerText"))),
                TextValueHelper.TrimToNull(TextValueHelper.FirstNonEmptyTrimmed(Read("summaryText"), Read("planText"), FirstQuestion(payload), Read("detailsText")))
            };
            var lines = parts.Where(p => p != null).Distinct(StringComparer.Ordinal).ToArray();
            return lines.Length == 0 ? null : string.Join("\n", lines);
        }

        // Tool input lists its questions; the reminder names the first one.
        private static string FirstQuestion(System.Collections.Generic.IDictionary<string, object> payload)
        {
            if (payload == null || !payload.TryGetValue("questions", out var value) || !(value is System.Collections.IEnumerable questions)) return null;
            foreach (var item in questions)
            {
                if (!(item is System.Collections.Generic.IDictionary<string, object> question)) continue;
                question.TryGetValue("question", out var text);
                question.TryGetValue("header", out var header);
                var line = TextValueHelper.TrimToNull(TextValueHelper.FirstNonEmptyTrimmed(text as string, header as string));
                if (line != null) return line;
            }
            return null;
        }

        /// <summary>Trims the text and shortens it to at most <paramref name="limit"/> characters, ending in "…".</summary>
        internal static string Clip(string value, int limit)
        {
            var text = TextValueHelper.TrimToNull(value);
            if (text == null || text.Length <= limit) return text;
            var end = limit - 1;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end).TrimEnd() + "…";
        }

        public void Enqueue(string account, Notice notice)
        {
            var path = Path.Combine(_root, Guid.ParseExact(account,"D").ToString("D"), notice.eventId + ".json");
            lock (_gate)
            {
                if (!File.Exists(path)) AtomicFileWriter.WriteText(path, SerializeNotice(account, notice));
            }
            try { if (_queued.CurrentCount == 0) _queued.Release(); }
            catch (SemaphoreFullException) { }
        }

        /// <summary>Waits until a notice is queued or the timeout passes.</summary>
        public Task WaitForNoticeAsync(TimeSpan timeout, CancellationToken token)
        {
            return _queued.WaitAsync(timeout, token);
        }

        public async Task DrainAsync(string account, Func<Notice,Task> send, CancellationToken token)
        {
            var directory = Path.Combine(_root, Guid.ParseExact(account,"D").ToString("D"));
            if (!Directory.Exists(directory)) return;
            foreach (var path in Directory.EnumerateFiles(directory, "*.json").Take(100))
            {
                token.ThrowIfCancellationRequested();
                if (File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-7))
                {
                    var notice = ReadNotice(path, account);
                    try { await send(notice).ConfigureAwait(false); }
                    catch (CloudRequestException e) when (e.Status == 410) { }
                }
                lock (_gate) { File.Delete(path); }
            }
        }
    }
}
