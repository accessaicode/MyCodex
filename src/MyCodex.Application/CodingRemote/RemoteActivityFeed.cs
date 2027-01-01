using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.CodingRemote
{
    // One per execution target. Only the selected session's activity is read, never pushed or saved.
    public sealed class RemoteActivityFeed
    {
        private const int MaxSessions = 8;
        private const int MaxRows = 40;
        private const int MaxOutput = 65536;
        private const int PageSize = 4096;
        private readonly List<Timeline> _timelines = new List<Timeline>();

        private sealed class Timeline
        {
            internal string SessionId, ThreadId;
            internal bool Office, Loaded, Limited;
            internal object Reading;
            internal DateTime RetryAt;
            internal readonly List<Entry> Rows = new List<Entry>();
        }

        private sealed class Entry
        {
            internal readonly string Id = Guid.NewGuid().ToString("N");
            internal string Kind, Turn, Item, Agent, AgentEnd, Label = "", Directory = "", Status = "running";
            internal DateTime? Started;
            internal int? Exit;
            internal long? Duration;
            internal readonly StringBuilder Output = new StringBuilder();
            internal bool Truncated, HasOutput, Disconnected, FinalOutput;
            internal string Version = Guid.NewGuid().ToString("N");

            internal void Append(string text)
            {
                if (text == null) return;
                HasOutput = true;
                var count = Math.Min(MaxOutput - Output.Length, text.Length);
                Output.Append(text, 0, count);
                Truncated |= count < text.Length;
            }

            internal void ReplaceOutput(string value)
            {
                if (Output.Length > 0 && !value.StartsWith(Output.ToString(), StringComparison.Ordinal))
                    Version = Guid.NewGuid().ToString("N");
                Output.Clear();
                Truncated = false;
                Append(value);
            }

            internal void Finish(string status)
            {
                Status = status;
                if (Started.HasValue && !Duration.HasValue)
                    Duration = Math.Max(0, (long)(DateTime.UtcNow - Started.Value).TotalMilliseconds);
            }

            internal Dictionary<string, object> Payload(bool detail, string cursor, bool statusOnly = false)
            {
                var elapsed = Duration ?? (Started.HasValue ? Math.Max(0, (long)(DateTime.UtcNow - Started.Value).TotalMilliseconds) : (long?)null);
                var data = new Dictionary<string, object>
                {
                    { "id", Id }, { "kind", Kind }, { "status", Status },
                    { "label", RemoteActivityText.Limit(Label.Replace('\n', ' '), 160) },
                    { "elapsedMs", elapsed }, { "exitCode", Exit }
                };
                if (!detail) return data;

                var raw = Output.ToString();
                // A credential or ANSI sequence can straddle two output notifications.
                if (Status == "running" || Truncated)
                    raw = raw.Substring(0, raw.LastIndexOf('\n') + 1);
                var cleaned = RemoteActivityText.Clean(RemoteActivityText.Limit(raw, MaxOutput));
                var output = RemoteActivityText.Limit(cleaned, MaxOutput);
                var offset = 0;
                var reset = !string.IsNullOrEmpty(cursor) && (!cursor.StartsWith(Version + ":", StringComparison.Ordinal)
                    || !int.TryParse(cursor.Substring(Version.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out offset)
                    || offset > output.Length || (offset < output.Length && char.IsLowSurrogate(output[offset])));
                if (reset) offset = 0;
                var chunk = statusOnly && !reset ? "" : RemoteActivityText.Limit(output.Substring(offset), PageSize);
                var next = offset + chunk.Length;
                data["command"] = Label;
                data["directory"] = Directory;
                data["output"] = chunk;
                data["cursor"] = Version + ":" + next.ToString(CultureInfo.InvariantCulture);
                data["reset"] = reset;
                data["more"] = next < output.Length;
                data["truncated"] = Truncated || output.Length < cleaned.Length;
                data["outputAvailable"] = HasOutput;
                return data;
            }
        }

        private Timeline Find(ChatSession session)
        {
            var office = session.Mode == Domain.Enums.AppInteractionMode.Office;
            var line = _timelines.Find(t => t.SessionId == session.Id && t.ThreadId == session.ThreadId && t.Office == office);
            if (line == null)
            {
                line = new Timeline { SessionId = session.Id, ThreadId = session.ThreadId, Office = office };
                if (_timelines.Count == MaxSessions) _timelines.RemoveAt(0);
            }
            else _timelines.Remove(line);
            _timelines.Add(line);
            return line;
        }

        public void Observe(AppServerEventArgs e, ChatSession session)
        {
            lock (_timelines)
            {
                if (e?.EventType == "app_server_disconnected")
                {
                    foreach (var line in _timelines)
                    {
                        line.Loaded = false;
                        line.Reading = null;
                        line.RetryAt = default;
                        foreach (var open in line.Rows.Where(x => x.Status == "running"))
                        {
                            open.Disconnected = true;
                            open.Finish("stopped");
                        }
                    }
                    return;
                }
                if (session == null || string.IsNullOrWhiteSpace(e?.ThreadId) || e.ThreadId != session.ThreadId) return;
                if (e.EventType == "thread_deleted" || e.EventType == "thread_rewritten" || e.EventType == "turn_rolled_back")
                {
                    _timelines.RemoveAll(t => t.ThreadId == e.ThreadId);
                    return;
                }
                if (Kind(e.EventType) != null) Apply(Find(session), e, false);
                else if (IsEnd(e.EventType) || e.EventType == "turn_started")
                {
                    var current = _timelines.Find(t => t.SessionId == session.Id && t.ThreadId == session.ThreadId);
                    if (current != null) Apply(current, e, false);
                }
            }
        }

        internal object BeginHistory(ChatSession session)
        {
            lock (_timelines)
            {
                var line = Find(session);
                if (line.Loaded || line.Reading != null || line.RetryAt > DateTime.UtcNow || string.IsNullOrEmpty(session.ThreadId)) return null;
                line.Reading = new object();
                return line.Reading;
            }
        }

        internal void Restore(ChatSession session, string thread, object reading, AppServerThreadDetails details)
        {
            lock (_timelines)
            {
                var line = _timelines.Find(t => t.SessionId == session.Id && t.ThreadId == thread && t.Reading == reading);
                if (line == null) return;
                line.Reading = null;
                if (details == null || details.ThreadId != thread || session.ThreadId != thread)
                {
                    line.RetryAt = DateTime.UtcNow.AddSeconds(15);
                    return;
                }
                var history = new Timeline();
                foreach (var e in details.ActivityEvents)
                    if (e?.ThreadId == thread) Apply(history, e, true);

                foreach (var item in history.Rows.AsEnumerable().Reverse())
                {
                    var existing = line.Rows.Find(x => x.Turn == item.Turn && x.Kind == item.Kind &&
                        (x.Item == item.Item || x.AgentEnd == item.Item || x.Item == item.AgentEnd ||
                         item.AgentEnd != null && x.AgentEnd == item.AgentEnd));
                    if (existing != null)
                    {
                        if (existing.Item == item.AgentEnd) existing.Item = item.Item;
                        existing.AgentEnd = existing.AgentEnd ?? item.AgentEnd;
                        if (existing.Label.Length == 0) existing.Label = item.Label;
                        if (existing.Directory.Length == 0) existing.Directory = item.Directory;
                        if (existing.Disconnected || existing.Status == "running" && item.Status != "running")
                        {
                            existing.Disconnected = false;
                            existing.Status = item.Status;
                            existing.Duration = item.Duration;
                            existing.Exit = item.Exit;
                            if (item.HasOutput)
                            {
                                existing.ReplaceOutput(item.Output.ToString());
                                existing.Truncated = item.Truncated;
                            }
                        }
                        continue;
                    }
                    if (line.Rows.Count == MaxRows) { line.Limited = true; continue; }
                    line.Rows.Insert(0, item);
                }
                line.Limited |= history.Limited;
                line.Loaded = true;
            }
        }

        internal Dictionary<string, object> Read(ChatSession session, string activityId, string cursor, bool statusOnly)
        {
            lock (_timelines)
            {
                var line = Find(session);
                var result = new Dictionary<string, object> { { "sessionId", session.Id } };
                if (activityId == null)
                {
                    result["activities"] = line.Rows.AsEnumerable().Reverse().Select(x => x.Payload(false, null)).ToArray();
                    result["limited"] = line.Limited;
                    result["historyUnavailable"] = !line.Loaded && !string.IsNullOrEmpty(session.ThreadId);
                }
                else
                {
                    var item = line.Rows.Find(x => x.Id == activityId);
                    if (item == null) throw new CodingRemoteOperationException("activity_not_found", "Activity unavailable.");
                    if (item.Disconnected && !line.Loaded)
                        throw new CodingRemoteOperationException("unavailable", "Activity is reconnecting.");
                    result["activity"] = item.Payload(true, cursor, statusOnly);
                }
                return result;
            }
        }

        private static string Kind(string type)
        {
            switch (type)
            {
                case "command_started": case "command_output": case "command_output_snapshot": case "command_completed": return "command";
                case "file_change_progress": case "file_change_completed": return "file";
                case "mcp_tool_progress": case "mcp_tool_completed": return "tool";
                case "network_activity_started": case "network_activity_completed": return "search";
                case "subagent_activity": case "collab_agent_tool_call": return "agent";
                default: return null;
            }
        }

        private static bool IsEnd(string type) =>
            type == "turn_completed" || type == "turn_interrupted" || type == "turn_failed";

        private static void Apply(Timeline line, AppServerEventArgs e, bool history)
        {
            if (IsEnd(e.EventType) || e.EventType == "turn_started")
            {
                foreach (var open in line.Rows)
                    if (open.Status == "running" && (e.EventType == "turn_started" ?
                        !string.IsNullOrEmpty(e.TurnId) && open.Turn != e.TurnId :
                        string.IsNullOrEmpty(e.TurnId) || open.Turn == e.TurnId))
                        open.Finish(e.EventType == "turn_failed" ? "failed" : "stopped");
                return;
            }
            var kind = Kind(e.EventType);
            if (kind == null) return;
            var key = e.ItemId;
            if (string.IsNullOrEmpty(key)) key = e.SubAgentActivity?.AgentThreadId;
            if (string.IsNullOrEmpty(key)) return;

            var row = line.Rows.Find(x => (x.Item == key || x.AgentEnd == key) && x.Turn == e.TurnId && x.Kind == kind);
            var agent = e.SubAgentActivity?.AgentThreadId;
            if (row == null && !string.IsNullOrEmpty(agent))
                row = line.Rows.FindLast(x => x.Agent == agent && x.Turn == e.TurnId && x.Status == "running");
            if (row == null)
            {
                row = new Entry { Kind = kind, Turn = e.TurnId, Item = key, Agent = agent, Started = history ? null : (DateTime?)DateTime.UtcNow };
                if (line.Rows.Count == MaxRows) { line.Rows.RemoveAt(0); line.Limited = true; }
                line.Rows.Add(row);
            }
            if (row.Status != "running" && !e.EventType.EndsWith("_completed", StringComparison.Ordinal)) return;
            row.Disconnected = false;
            string label;
            switch (kind)
            {
                case "command":
                    label = e.CommandText;
                    if (!string.IsNullOrEmpty(e.WorkingDirectory)) row.Directory = Safe(e.WorkingDirectory, 2048);
                    if (e.EventType == "command_output" && !row.FinalOutput) row.Append(e.Content);
                    if (e.EventType == "command_output_snapshot" && e.CommandOutput != null)
                    {
                        row.ReplaceOutput(e.CommandOutput);
                        row.FinalOutput = true;
                    }
                    if (e.EventType == "command_completed")
                    {
                        row.Exit = e.CommandExitCode;
                        row.Duration = e.CommandDurationMs;
                        if (e.CommandOutput != null && (row.Output.Length == 0 || e.CommandOutput.Length > 0))
                            row.ReplaceOutput(e.CommandOutput);
                    }
                    break;
                case "file": label = e.ChangedFiles == null ? null : string.Join(", ", e.ChangedFiles.Take(10)); break;
                case "tool": label = string.Join(" / ", new[] { e.McpServerName, e.McpToolName }.Where(s => !string.IsNullOrWhiteSpace(s))); break;
                case "search": label = e.Details; break;
                default: label = e.SubAgentActivity?.AgentPath ?? e.Collaboration?.Tool; break;
            }
            if (!string.IsNullOrWhiteSpace(label)) row.Label = Safe(label, 8192);
            var status = e.ItemStatus;
            if (status == "inProgress" || status == "running" || status == "started" || status == "interacted" || status == "pendingInit") return;
            if (e.EventType.EndsWith("_completed", StringComparison.Ordinal) || kind == "agent")
            {
                if (!string.IsNullOrEmpty(agent)) row.AgentEnd = key;
                if (status == "interrupted" || status == "cancelled" || status == "canceled") row.Finish("stopped");
                else if (status == "failed" || status == "errored" || status == "declined" || row.Exit.GetValueOrDefault() != 0)
                    row.Finish("failed");
                else row.Finish("completed");
            }
        }

        private static string Safe(string value, int limit)
        {
            if (value.Length > limit) value = value.Substring(0, value.LastIndexOf('\n', limit - 1) + 1) + "…";
            var clean = RemoteActivityText.Clean(value);
            return clean.Length > limit ? RemoteActivityText.Limit(clean, limit - 1) + "…" : clean;
        }
    }
}
