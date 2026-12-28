using System;
using System.Collections.Generic;
using System.Globalization;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerGuardianApprovalReviewMapper
    {
        internal static AppServerGuardianApprovalReviewEvent BuildStartedEvent(IDictionary<string, object> parameters)
        {
            return BuildEvent(parameters, false);
        }

        internal static AppServerGuardianApprovalReviewEvent BuildCompletedEvent(IDictionary<string, object> parameters)
        {
            return BuildEvent(parameters, true);
        }

        internal static AppServerGuardianApprovalReviewActionSummary BuildActionSummary(IDictionary<string, object> action)
        {
            var actionType = AppServerJsonValueReader.GetString(action, "type");
            switch (actionType)
            {
                case "command":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.Command", "Command"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "command"), AppServerJsonValueReader.GetString(action, "cwd"))
                    };
                case "execve":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.Execve", "Program execution"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "program"), JoinArray(action, "argv"), AppServerJsonValueReader.GetString(action, "cwd"))
                    };
                case "applyPatch":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.ApplyPatch", "Apply patch"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "cwd"), JoinArray(action, "files"))
                    };
                case "networkAccess":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.NetworkAccess", "Network access"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "target"), AppServerJsonValueReader.GetString(action, "host"), AppServerJsonValueReader.GetString(action, "protocol"), AppServerJsonValueReader.GetString(action, "port"))
                    };
                case "mcpToolCall":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.McpToolCall", "MCP tool call"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "server"), AppServerJsonValueReader.GetString(action, "toolTitle"), AppServerJsonValueReader.GetString(action, "toolName"))
                    };
                case "requestPermissions":
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = actionType,
                        Title = SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.RequestPermissions", "Permission request"),
                        Details = JoinNonEmpty(AppServerJsonValueReader.GetString(action, "reason"), SerializeValue(AppServerJsonValueReader.GetValue(action, "permissions")))
                    };
                default:
                    return new AppServerGuardianApprovalReviewActionSummary
                    {
                        ActionType = string.IsNullOrWhiteSpace(actionType) ? "unknown" : actionType,
                        Title = string.IsNullOrWhiteSpace(actionType)
                            ? SharedLocalization.Text("AppServerGuardianApprovalReviewMapper.Action.Unknown", "Guardian action")
                            : actionType,
                        Details = action == null ? string.Empty : SerializeValue(action)
                    };
            }
        }

        private static AppServerGuardianApprovalReviewEvent BuildEvent(IDictionary<string, object> parameters, bool completed)
        {
            var review = AppServerJsonValueReader.GetDictionary(parameters, "review");
            var result = new AppServerGuardianApprovalReviewEvent
            {
                ThreadId = AppServerJsonValueReader.GetString(parameters, "threadId"),
                TurnId = AppServerJsonValueReader.GetString(parameters, "turnId"),
                ReviewId = AppServerJsonValueReader.GetString(parameters, "reviewId"),
                TargetItemId = AppServerJsonValueReader.GetString(parameters, "targetItemId"),
                Status = AppServerJsonValueReader.GetString(review, "status"),
                RiskLevel = AppServerJsonValueReader.GetString(review, "riskLevel"),
                UserAuthorization = AppServerJsonValueReader.GetString(review, "userAuthorization"),
                Rationale = AppServerJsonValueReader.GetString(review, "rationale"),
                DecisionSource = AppServerJsonValueReader.GetString(parameters, "decisionSource"),
                StartedAtMs = GetNullableLong(parameters, "startedAtMs"),
                CompletedAtMs = GetNullableLong(parameters, "completedAtMs"),
                IsCompleted = completed,
                Action = BuildActionSummary(AppServerJsonValueReader.GetDictionary(parameters, "action"))
            };
            result.ApprovalRequest = AppServerGuardianDeniedActionMapper.BuildRequest(
                result, AppServerJsonValueReader.GetDictionary(parameters, "action"));
            return result;
        }

        private static long? GetNullableLong(IDictionary<string, object> source, string key)
        {
            object value;
            long result;
            return source != null &&
                   source.TryGetValue(key, out value) &&
                   value != null &&
                   long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out result)
                ? (long?)result
                : null;
        }

        private static string JoinArray(IDictionary<string, object> source, string key)
        {
            var parts = new List<string>();
            foreach (var item in AppServerJsonValueReader.GetArray(source, key))
            {
                if (item != null)
                {
                    parts.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
                }
            }

            return string.Join(" ", parts.ToArray());
        }

        private static string JoinNonEmpty(params string[] values)
        {
            var parts = new List<string>();
            if (values != null)
            {
                for (var i = 0; i < values.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(values[i]))
                    {
                        parts.Add(values[i].Trim());
                    }
                }
            }

            return string.Join(" | ", parts.ToArray());
        }

        private static string SerializeValue(object value)
        {
            return value == null ? null : AppServerJsonValue.CreateSerializer().Serialize(value);
        }
    }
}
