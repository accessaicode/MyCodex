using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerMcpToolApprovalMapper
    {
        internal const string QuestionId = "mycodex_mcp_approval";

        internal static bool IsToolApproval(IDictionary<string, object> parameters)
        {
            var meta = AppServerJsonValueReader.GetDictionary(parameters, "_meta");
            var schema = AppServerJsonValueReader.GetDictionary(parameters, "requestedSchema");
            object properties;
            return AppServerJsonValueReader.GetString(parameters, "mode") == "form" &&
                AppServerJsonValueReader.GetString(meta, "codex_approval_kind") == "mcp_tool_call" &&
                (!meta.ContainsKey("codex_request_type") || AppServerJsonValueReader.GetString(meta, "codex_request_type") == "approval_request") &&
                IsAbsentOrFalse(meta, "codex_requires_user_input") &&
                IsAbsentOrFalse(meta, "codex_strict_auto_review") &&
                AppServerJsonValueReader.GetString(schema, "type") == "object" &&
                schema.Keys.All(key => key == "type" || key == "properties") &&
                schema.TryGetValue("properties", out properties) &&
                properties is IDictionary<string, object> fields && fields.Count == 0;
        }

        internal static IReadOnlyList<AppServerToolUserInputQuestion> BuildChoices(IDictionary<string, object> parameters)
        {
            var question = new AppServerToolUserInputQuestion
            {
                Id = QuestionId,
                Question = SharedLocalization.Text("AppServerClient.McpApproval.Decision", "Approval choice")
            };
            question.Options.Add(new AppServerToolUserInputOption
            {
                Value = "once", Label = SharedLocalization.Text("AppServerClient.McpApproval.Once", "Allow once")
            });
            if (SupportsPersist(parameters, "session")) question.Options.Add(new AppServerToolUserInputOption
            {
                Value = "session", Label = SharedLocalization.Text("AppServerClient.McpApproval.Session", "Allow for this session")
            });
            if (SupportsPersist(parameters, "always")) question.Options.Add(new AppServerToolUserInputOption
            {
                Value = "always", Label = PersistentChoiceLabel(parameters)
            });
            return new[] { question };
        }

        internal static IDictionary<string, object> BuildResponse(IDictionary<string, object> parameters,
            IDictionary<string, string[]> answers)
        {
            string[] values;
            var choice = answers != null && answers.TryGetValue(QuestionId, out values) && values != null && values.Length == 1
                ? values[0] : null;
            if (choice != "once" && ((choice != "session" && choice != "always") || !SupportsPersist(parameters, choice)))
                return AppServerInteractionRequestMapper.BuildMcpElicitationCancelResponse();

            var response = new Dictionary<string, object>
            {
                { "action", "accept" }, { "content", new Dictionary<string, object>() }
            };
            if (choice != "once") response["_meta"] = new Dictionary<string, object> { { "persist", choice } };
            return response;
        }

        private static bool SupportsPersist(IDictionary<string, object> parameters, string value)
        {
            var meta = AppServerJsonValueReader.GetDictionary(parameters, "_meta");
            object persist;
            if (!meta.TryGetValue("persist", out persist)) return false;
            if (persist is string text) return string.Equals(text, value, StringComparison.Ordinal);
            return persist is IList values && values.Cast<object>().Any(item => item is string scope && scope == value);
        }

        private static string PersistentChoiceLabel(IDictionary<string, object> parameters)
        {
            var meta = AppServerJsonValueReader.GetDictionary(parameters, "_meta");
            if (AppServerJsonValueReader.GetString(meta, "connector_id") == "browser-use" &&
                (!string.IsNullOrWhiteSpace(AppServerJsonValueReader.GetString(AppServerJsonValueReader.GetDictionary(meta, "tool_params"), "origin")) ||
                    !string.IsNullOrWhiteSpace(AppServerJsonValueReader.GetString(meta, "origin"))))
                return SharedLocalization.Text("AppServerClient.McpApproval.AlwaysSite", "Always allow this site");
            return SharedLocalization.Text("AppServerClient.McpApproval.Always", "Always allow this tool");
        }

        private static bool IsAbsentOrFalse(IDictionary<string, object> meta, string key)
        {
            object value;
            return !meta.TryGetValue(key, out value) || (value is bool flag && !flag);
        }
    }
}
