using System;
using System.Collections.Generic;
using System.Globalization;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    /// <summary>
    /// Turns a completed command, reasoning, file change, MCP tool, web search or compaction item into the
    /// activity event the live notification path raises, so history replay shows the same text.
    /// </summary>
    internal static class AppServerCompletedItemEventMapper
    {
        internal static AppServerEventArgs Map(
            IDictionary<string, object> item,
            string threadId,
            string turnId,
            Func<string, string> mapServerPathToClient,
            AppServerCompletedItemStreamState streamed = null)
        {
            var itemId = AppServerJsonValueReader.GetString(item, "id");
            switch (AppServerJsonValueReader.GetString(item, "type"))
            {
                case "commandExecution":
                    return MapCommand(item, threadId, turnId, itemId, mapServerPathToClient, streamed?.CommandOutput);
                case "reasoning":
                    return MapReasoning(item, threadId, turnId, itemId, streamed);
                case "fileChange":
                    List<string> changedFiles;
                    var fileChangeDetails = AppServerProtocolTextComposer.BuildFileChangeSummaryText(
                        item, streamed != null ? streamed.FileChangeOutput : null, out changedFiles);
                    return new AppServerEventArgs(
                        "file_change_completed",
                        SharedLocalization.Text("AppServerClient.FileChange.Completed", "File changes completed"),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId,
                        details: fileChangeDetails,
                        changedFiles: changedFiles, itemStatus: AppServerJsonValueReader.GetString(item, "status"));
                case "mcpToolCall":
                    return MapMcpToolCall(item, threadId, turnId, itemId, streamed);
                case "webSearch":
                    return new AppServerEventArgs(
                        "network_activity_completed",
                        BuildWebSearchStatusText(item, false),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId,
                        details: ExtractWebSearchDetails(item),
                        itemStatus: AppServerJsonValueReader.GetString(item, "status"));
                case "contextCompaction":
                    return new AppServerEventArgs("context_compaction_completed", "Session context compressed.", threadId, turnId, itemId);
                default:
                    return null;
            }
        }

        internal static string BuildWebSearchStatusText(IDictionary<string, object> item, bool started)
        {
            var details = ExtractWebSearchDetails(item);
            var prefix = started
                ? SharedLocalization.Text("AppServerClient.Network.WebSearchStarted", "Web search started")
                : SharedLocalization.Text("AppServerClient.Network.WebSearchCompleted", "Web search completed");
            return string.IsNullOrWhiteSpace(details)
                ? prefix
                : prefix + ": " + details;
        }

        internal static string ExtractWebSearchDetails(IDictionary<string, object> item)
        {
            return AppServerJsonValueReader.GetFirstNonEmptyString(
                item,
                "query",
                "searchQuery",
                "title",
                "summary",
                "content",
                "text");
        }

        private static AppServerEventArgs MapCommand(
            IDictionary<string, object> item,
            string threadId,
            string turnId,
            string itemId,
            Func<string, string> mapServerPathToClient, string streamedOutput)
        {
            var output = AppServerJsonValueReader.GetString(item, "aggregatedOutput");
            if (string.IsNullOrEmpty(output) && streamedOutput != null) output = streamedOutput;
            var command = AppServerJsonValueReader.GetString(item, "command");
            var cwd = AppServerJsonValueReader.GetString(item, "cwd");
            var workingDirectory = mapServerPathToClient != null ? mapServerPathToClient(cwd) : cwd;
            var status = AppServerJsonValueReader.GetString(item, "status");
            var exitCode = AppServerJsonValueReader.GetNullableInt(item, "exitCode");
            var summary = string.Format(
                SharedLocalization.Text("AppServerClient.Command.CompletedSummary.Template", "Command finished: {0}, status: {1}{2}"),
                string.IsNullOrWhiteSpace(command) ? SharedLocalization.Text("AppServerClient.Value.UnknownCommand", "(Unknown command)") : command,
                string.IsNullOrWhiteSpace(status) ? SharedLocalization.Text("AppServerClient.Value.Unknown", "(Unknown)") : status,
                exitCode.HasValue
                    ? string.Format(CultureInfo.CurrentCulture,
                        SharedLocalization.Text("AppServerClient.Command.ExitCodeSuffix.Template", ", exit code: {0}"), exitCode.Value)
                    : string.Empty);
            return new AppServerEventArgs("command_completed", summary, threadId, turnId, itemId,
                commandText: command, workingDirectory: workingDirectory, itemStatus: status, commandExitCode: exitCode,
                commandDurationMs: AppServerJsonValueReader.GetNullableLong(item, "durationMs"),
                commandOutput: output);
        }

        private static AppServerEventArgs MapReasoning(
            IDictionary<string, object> item,
            string threadId,
            string turnId,
            string itemId,
            AppServerCompletedItemStreamState streamed)
        {
            var summary = JoinStringArray(item, "summary");
            if (string.IsNullOrWhiteSpace(summary) && streamed != null)
            {
                summary = streamed.ReasoningSummary ?? string.Empty;
            }

            var content = JoinStringArray(item, "content");
            if (string.IsNullOrWhiteSpace(content) && streamed != null)
            {
                content = streamed.ReasoningContent ?? string.Empty;
            }

            var preview = AppServerProtocolTextComposer.BuildRecentTextPreview(content, 3, 220);
            return new AppServerEventArgs(
                "reasoning_completed",
                !string.IsNullOrWhiteSpace(summary)
                    ? summary
                    : (!string.IsNullOrWhiteSpace(preview)
                        ? preview
                        : SharedLocalization.Text("AppServerClient.Reasoning.Completed", "Analysis completed")),
                threadId: threadId,
                turnId: turnId,
                itemId: itemId,
                details: preview);
        }

        private static AppServerEventArgs MapMcpToolCall(
            IDictionary<string, object> item,
            string threadId,
            string turnId,
            string itemId,
            AppServerCompletedItemStreamState streamed)
        {
            var serverName = AppServerJsonValueReader.GetString(item, "server") ?? (streamed != null ? streamed.McpServerName : null);
            var toolName = AppServerJsonValueReader.GetString(item, "tool") ?? (streamed != null ? streamed.McpToolName : null);
            var status = AppServerJsonValueReader.GetString(item, "status") ?? (streamed != null ? streamed.McpStatus : null);
            var error = AppServerJsonValueReader.GetDictionary(item, "error");
            var errorMessage = AppServerJsonValueReader.GetFirstNonEmptyString(error, "message", "text");
            var isCompleted = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase);
            var isFailed = string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase);
            return new AppServerEventArgs(
                "mcp_tool_completed",
                !string.IsNullOrWhiteSpace(errorMessage)
                    ? errorMessage
                    : (isCompleted
                        ? SharedLocalization.Text("AppServerClient.Status.Completed", "Completed")
                        : (isFailed
                            ? SharedLocalization.Text("AppServerClient.Status.Failed", "Failed")
                            : SharedLocalization.Text("AppServerClient.Status.Ended", "Ended"))),
                threadId: threadId,
                turnId: turnId,
                itemId: itemId,
                mcpServerName: serverName,
                mcpToolName: toolName,
                itemStatus: status);
        }

        private static string JoinStringArray(IDictionary<string, object> source, string key)
        {
            var lines = new List<string>();
            foreach (var value in AppServerJsonValueReader.GetArray(source, key))
            {
                var text = Convert.ToString(value);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    lines.Add(text.Trim());
                }
            }

            return lines.Count == 0 ? string.Empty : string.Join(Environment.NewLine, lines.ToArray());
        }
    }

    /// <summary>Text streamed before a live item completed, used when the completed item omits it.</summary>
    internal sealed class AppServerCompletedItemStreamState
    {
        internal string ReasoningSummary { get; set; }

        internal string ReasoningContent { get; set; }

        internal string CommandOutput { get; set; }

        internal string FileChangeOutput { get; set; }

        internal string McpServerName { get; set; }

        internal string McpToolName { get; set; }

        internal string McpStatus { get; set; }
    }
}
