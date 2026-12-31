using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Application.CodingRemote
{
    // Provider errors may echo URLs, credentials or the request body. Only send known descriptions.
    public static class RemoteTurnNotice
    {
        public static bool HasHistory(AppServerThreadDetails details)
        {
            return details != null && (details.Messages.Count > 0 ||
                details.ActivityEvents.Any(e => e.EventType != "turn_retrying" && Kind(e) != null));
        }

        public static List<CodingRemoteMessageItem> IncludeNotices(
            List<CodingRemoteMessageItem> messages, AppServerThreadDetails details,
            string sessionId, IEnumerable<(string Key, string Text, int AfterUsers)> header)
        {
            var result = new List<CodingRemoteMessageItem>();
            if (details != null)
            {
                var turnIndex = 0;
                var next = 0;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in details.ActivityEvents)
                {
                    if (e.EventType == "turn_started") { turnIndex++; continue; }
                    var kind = Kind(e);
                    if (kind == null || kind == "retrying") continue;
                    var turn = string.IsNullOrWhiteSpace(e.TurnId) ? "#" + turnIndex.ToString(CultureInfo.InvariantCulture) : e.TurnId;
                    var id = Id(e.ThreadId, turn, kind);
                    if (!seen.Add(id)) continue;
                    // Messages and activity events are recorded separately, in turn order. Include empty failed turns too.
                    while (next < messages.Count && messages[next].TurnIndex <= turnIndex)
                        result.Add(messages[next++]);
                    var row = SystemRow(id, Text(kind));
                    row.NoticeKind = kind;
                    row.ThreadId = e.ThreadId;
                    row.TurnId = e.TurnId;
                    row.TurnIndex = turnIndex;
                    row.TurnCount = details.TurnCount;
                    result.Add(row);
                }
                result.AddRange(messages.Skip(next));
            }
            if (header == null) return result;

            // The first send assigns a thread ID, so local rows use the stable session ID.
            var rows = new List<CodingRemoteMessageItem>();
            var index = 0;
            var users = 0;
            foreach (var line in header)
            {
                while (line.AfterUsers >= 0 && index < result.Count)
                {
                    if (result[index].Role == CodingRemoteMessageRoles.User)
                    {
                        if (users >= line.AfterUsers) break;
                        users++;
                    }
                    rows.Add(result[index++]);
                }
                rows.Add(SystemRow(RemoteConversationStableIdentity.CreateNoticeId("header", sessionId, line.Key), line.Text));
            }
            rows.AddRange(result.Skip(index));
            return rows;
        }

        private static CodingRemoteMessageItem SystemRow(string id, string text)
        {
            return new CodingRemoteMessageItem
            {
                MessageId = id, Role = CodingRemoteMessageRoles.System, Text = text,
                ContentVersion = RemoteConversationStableIdentity.CreateContentVersion(text),
                Status = CodingRemoteMessageStatuses.Complete, Actions = new CodingRemoteMessageActions { Copy = true }
            };
        }

        internal static string FailureKind(string reason, string message)
        {
            var value = ((reason ?? string.Empty) + " " + message).ToLowerInvariant();
            bool Contains(params string[] markers) => Array.Exists(markers, value.Contains);
            bool Status(string code) => reason == code || message == code ||
                Contains("http " + code, "status " + code, "status: " + code, "status code: " + code, "status code " + code);

            if (Contains("contextwindowexceeded", "context_length_exceeded", "context window", "maximum context length", "上下文长度", "上下文已达"))
                return "context";
            if (Contains("usagelimitexceeded", "usage_limit_reached", "usage_limit_exceeded", "usage limit", "insufficient_quota",
                "quota_exceeded", "quota exceeded", "quota exhausted", "exceeded your current quota", "insufficient balance",
                "billing_hard_limit_reached", "额度用完", "额度已用完", "额度用尽", "额度不足", "余额不足", "用量上限"))
                return "quota";
            if (Status("429") || Contains("ratelimitexceeded", "rate_limit", "rate limit", "too many requests", "请求过于频繁"))
                return "rate_limit";
            if (Status("401") || Contains("unauthorized", "invalid_api_key", "incorrect api key", "authentication failed", "认证失败", "登录已过期"))
                return "auth";
            if (Contains("model_not_found", "modelnotfound", "model is not supported", "model is not available", "模型不可用", "模型不存在"))
                return "model";
            if (Status("403") || Contains("permission_denied", "forbidden", "access denied", "无权使用", "没有权限"))
                return "permission";
            if (Status("503") || Contains("serveroverloaded", "modeloverloaded", "overloaded", "service unavailable", "服务繁忙"))
                return "busy";
            if (Contains("connectionfailed", "streamdisconnected", "connection refused", "stream disconnected", "timed out", "timeout", "network error", "连接超时", "连接失败"))
                return "network";
            return "failed";
        }

        internal static string Kind(AppServerEventArgs e)
        {
            switch (e.EventType)
            {
                case "turn_failed":
                case "error": return FailureKind(e.Reason, e.Content);
                case "turn_interrupted": return "interrupted";
                case "turn_retrying": return "retrying";
                case "context_compaction_completed": return "compacted";
                default: return null;
            }
        }

        internal static string Text(string kind)
        {
            switch (kind)
            {
                case "interrupted": return SharedLocalization.Text("AppServerClient.Turn.Interrupted");
                case "compacted": return SharedLocalization.Text("AppServerClient.Thread.ContextCompacted");
                case "quota": return SharedLocalization.Text("Remote.Turn.quota");
                case "rate_limit": return SharedLocalization.Text("Remote.Turn.rate_limit");
                case "context": return SharedLocalization.Text("Remote.Turn.context");
                case "auth": return SharedLocalization.Text("Remote.Turn.auth");
                case "model": return SharedLocalization.Text("Remote.Turn.model");
                case "network": return SharedLocalization.Text("Remote.Turn.network");
                case "busy": return SharedLocalization.Text("Remote.Turn.busy");
                case "permission": return SharedLocalization.Text("Remote.Turn.permission");
                case "retrying": return SharedLocalization.Text("Remote.Turn.retrying");
                default: return SharedLocalization.Text("Remote.Turn.failed");
            }
        }

        internal static string Id(string threadId, string turnId, string kind)
        {
            // An error notification and the final failed turn describe the same outcome.
            var slot = kind == "retrying" || kind == "compacted" ? kind : "end";
            return RemoteConversationStableIdentity.CreateNoticeId(threadId, turnId, slot);
        }
    }
}
