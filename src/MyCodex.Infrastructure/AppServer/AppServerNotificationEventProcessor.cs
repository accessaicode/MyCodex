using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    internal sealed class AppServerNotificationEventProcessor
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly object _syncRoot = new object();
        private readonly AppServerNotificationEventContext _context;
        private readonly Dictionary<string, StringBuilder> _agentMessageBuffers = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        private readonly Dictionary<string, StringBuilder> _planItemBuffers = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        private sealed class CommandBuffer
        {
            internal readonly StringBuilder Pending = new StringBuilder();
            // UI output is batched and can reach the activity list after completion. Keep one extra character to signal truncation.
            internal readonly StringBuilder Result = new StringBuilder();
        }

        private readonly Dictionary<Tuple<string, string, string>, CommandBuffer> _commandOutputBuffers =
            new Dictionary<Tuple<string, string, string>, CommandBuffer>();
        private readonly Dictionary<string, StringBuilder> _fileChangeOutputBuffers = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingMcpToolCallItem> _mcpToolCalls = new Dictionary<string, PendingMcpToolCallItem>(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingReasoningItem> _reasoningItems = new Dictionary<string, PendingReasoningItem>(StringComparer.Ordinal);
        // Trailing bytes of a UTF-8 character split across command output chunks, per process stream.
        private readonly Dictionary<string, byte[]> _commandOutputPendingBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        // Temporary threads such as the voice preview never become sessions.
        private readonly HashSet<string> _ephemeralThreadIds = new HashSet<string>(StringComparer.Ordinal);

        public AppServerNotificationEventProcessor(AppServerNotificationEventContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>Drops buffered streaming items; items of a stopped App Server process never complete.</summary>
        public void ClearPendingItems()
        {
            lock (_syncRoot)
            {
                _agentMessageBuffers.Clear();
                _planItemBuffers.Clear();
                _commandOutputBuffers.Clear();
                _fileChangeOutputBuffers.Clear();
                _mcpToolCalls.Clear();
                _reasoningItems.Clear();
                _commandOutputPendingBytes.Clear();
            }
        }

        public void HandleNotification(string method, IDictionary<string, object> parameters)
        {
            if (string.IsNullOrWhiteSpace(method))
            {
                return;
            }

            parameters = parameters ?? new Dictionary<string, object>();
            var action = AppServerNotificationDispatcher.Classify(method);
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turnId = AppServerJsonValueReader.GetString(parameters, "turnId");
            bool ephemeral;
            var ended = action == AppServerNotificationAction.ThreadClosed || action == AppServerNotificationAction.ThreadDeleted;
            lock (_syncRoot)
            {
                ephemeral = threadId != null && (ended ? _ephemeralThreadIds.Remove(threadId) : _ephemeralThreadIds.Contains(threadId));
            }

            if (ephemeral)
            {
                if (ended)
                {
                    _context.ForgetThreadState(threadId);
                }

                return;
            }

            switch (action)
            {
                case AppServerNotificationAction.Ignore:
                    break;
                case AppServerNotificationAction.ThreadStarted:
                    HandleThreadStarted(parameters);
                    break;
                case AppServerNotificationAction.ThreadArchived:
                    HandleThreadArchived(parameters);
                    break;
                case AppServerNotificationAction.ThreadDeleted:
                    HandleThreadDeleted(parameters);
                    break;
                case AppServerNotificationAction.ThreadClosed:
                    HandleThreadClosed(parameters);
                    break;
                case AppServerNotificationAction.ThreadUnarchived:
                    HandleThreadUnarchived(parameters);
                    break;
                case AppServerNotificationAction.ThreadCompacted:
                    HandleThreadCompacted(parameters);
                    break;
                case AppServerNotificationAction.ThreadStatusChanged:
                    HandleThreadStatusChanged(parameters);
                    break;
                case AppServerNotificationAction.ThreadNameUpdated:
                    HandleThreadNameUpdated(parameters);
                    break;
                case AppServerNotificationAction.ThreadGoalUpdated:
                    HandleThreadGoalUpdated(parameters);
                    break;
                case AppServerNotificationAction.ThreadGoalCleared:
                    HandleThreadGoalCleared(parameters);
                    break;
                case AppServerNotificationAction.TurnStarted:
                    HandleTurnStarted(parameters);
                    break;
                case AppServerNotificationAction.TurnPlanUpdated:
                    HandleTurnPlanUpdated(parameters);
                    break;
                case AppServerNotificationAction.TurnDiffUpdated:
                    HandleTurnDiffUpdated(parameters);
                    break;
                case AppServerNotificationAction.ItemStarted:
                    HandleItemStarted(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.AgentMessageDelta:
                    HandleAgentMessageOutputDelta(parameters);
                    break;
                case AppServerNotificationAction.PlanDelta:
                    HandlePlanOutputDelta(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.CommandExecutionOutputDelta:
                    HandleCommandOutputDelta(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.CommandTerminalInteraction:
                    HandleCommandTerminalInteraction(parameters);
                    break;
                case AppServerNotificationAction.FileChangeOutputDelta:
                    HandleFileChangeOutputDelta(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.FileChangePatchUpdated:
                    HandleFileChangePatchUpdated(parameters);
                    break;
                case AppServerNotificationAction.AutoApprovalReviewStarted:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateAutoApprovalReviewStarted(parameters));
                    break;
                case AppServerNotificationAction.AutoApprovalReviewCompleted:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateAutoApprovalReviewCompleted(parameters));
                    break;
                case AppServerNotificationAction.HookRun:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateHookRun(parameters));
                    break;
                case AppServerNotificationAction.McpToolCallProgress:
                    HandleMcpToolCallProgress(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.ReasoningSummaryTextDelta:
                    HandleReasoningSummaryTextDelta(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.ReasoningSummaryPartAdded:
                    HandleReasoningSummaryPartAdded(parameters);
                    break;
                case AppServerNotificationAction.ReasoningTextDelta:
                    HandleReasoningTextDelta(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.StandaloneCommandOutputDelta:
                    HandleStandaloneCommandOutputDelta(parameters);
                    break;
                case AppServerNotificationAction.ItemCompleted:
                    if (HandleContextCompactionItemCompleted(parameters))
                    {
                        break;
                    }

                    HandleItemCompleted(threadId, turnId, parameters);
                    break;
                case AppServerNotificationAction.TurnCompleted:
                    HandleTurnCompleted(threadId, parameters);
                    break;
                case AppServerNotificationAction.AccountUpdated:
                    HandleAccountUpdated(parameters);
                    break;
                case AppServerNotificationAction.AccountLoginCompleted:
                    HandleAccountLoginCompleted(parameters);
                    break;
                case AppServerNotificationAction.McpServerOauthLoginCompleted:
                    HandleMcpServerOauthLoginCompleted(parameters);
                    break;
                case AppServerNotificationAction.McpServerStartupStatusUpdated:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateMcpServerStartupStatusUpdated(parameters));
                    break;
                case AppServerNotificationAction.SkillsChanged:
                    HandleSkillsChanged();
                    break;
                case AppServerNotificationAction.ExternalAgentConfigImportCompleted:
                    HandleExternalAgentConfigImportCompleted();
                    break;
                case AppServerNotificationAction.FileSystemChanged:
                    HandleFileSystemChanged(parameters);
                    break;
                case AppServerNotificationAction.FuzzyFileSearchSessionUpdated:
                    HandleFuzzyFileSearchSessionUpdated(parameters);
                    break;
                case AppServerNotificationAction.FuzzyFileSearchSessionCompleted:
                    HandleFuzzyFileSearchSessionCompleted(parameters);
                    break;
                case AppServerNotificationAction.WindowsSandboxSetupCompleted:
                    HandleWindowsSandboxSetupCompleted(parameters);
                    break;
                case AppServerNotificationAction.RateLimitsUpdated:
                    HandleRateLimitsUpdated();
                    break;
                case AppServerNotificationAction.ThreadTokenUsageUpdated:
                    HandleThreadTokenUsageUpdated(parameters);
                    break;
                case AppServerNotificationAction.TurnModerationMetadata:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateTurnModerationMetadata(parameters));
                    break;
                case AppServerNotificationAction.WindowsWorldWritableWarning:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateWindowsWorldWritableWarning(parameters));
                    break;
                case AppServerNotificationAction.ConfigWarning:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateConfigWarning(parameters));
                    break;
                case AppServerNotificationAction.DeprecationNotice:
                    if (AppServerThreadHistoryReader.IsCompleteReadDeprecation(parameters))
                        AppServerHistoryLoadTrace.Information("complete-read-deprecated", null, string.Empty);
                    else _context.RaiseEvent(AppServerNotificationFactory.CreateDeprecationNotice(parameters));
                    break;
                case AppServerNotificationAction.GuardianWarning:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateGuardianWarning(parameters));
                    break;
                case AppServerNotificationAction.RuntimeWarning:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateRuntimeWarning(parameters));
                    break;
                case AppServerNotificationAction.ModelRerouted:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateModelRerouted(parameters));
                    break;
                case AppServerNotificationAction.ModelVerification:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateModelVerification(parameters));
                    break;
                case AppServerNotificationAction.ServerRequestResolved:
                    HandleServerRequestResolved(parameters);
                    break;
                case AppServerNotificationAction.Error:
                    HandleError(parameters);
                    break;
                case AppServerNotificationAction.Unhandled:
                default:
                    _context.RaiseEvent(AppServerNotificationFactory.CreateUnhandledNotification(method, parameters));
                    break;
            }
        }

        private void HandleExternalAgentConfigImportCompleted()
        {
            _context.RaiseEvent(new AppServerEventArgs(
                "external_agent_config_import_completed",
                SharedLocalization.Text("AppServerClient.ExternalAgentConfig.ImportCompleted", "External agent configuration import completed.")));
        }

        private void HandleFileSystemChanged(IDictionary<string, object> parameters)
        {
            var changedEvent = AppServerFileSystemMapper.BuildChangedEvent(parameters);
            _context.RaiseEvent(new AppServerEventArgs(
                "file_system_changed",
                SharedLocalization.Text("AppServerClient.FileSystem.Changed", "File system changed."),
                requestId: changedEvent.WatchId,
                changedFiles: changedEvent.ChangedPaths,
                fileSystemChanged: changedEvent));
        }

        private void HandleFuzzyFileSearchSessionUpdated(IDictionary<string, object> parameters)
        {
            var session = AppServerFuzzyFileSearchMapper.BuildSessionUpdated(parameters);
            _context.RaiseEvent(new AppServerEventArgs(
                "fuzzy_file_search_session_updated",
                SharedLocalization.Text("AppServerClient.FuzzyFileSearch.SessionUpdated", "File search results updated."),
                requestId: session.SessionId,
                fuzzyFileSearchSession: session));
        }

        private void HandleFuzzyFileSearchSessionCompleted(IDictionary<string, object> parameters)
        {
            var session = AppServerFuzzyFileSearchMapper.BuildSessionCompleted(parameters);
            _context.RaiseEvent(new AppServerEventArgs(
                "fuzzy_file_search_session_completed",
                SharedLocalization.Text("AppServerClient.FuzzyFileSearch.SessionCompleted", "File search completed."),
                requestId: session.SessionId,
                fuzzyFileSearchSession: session));
        }

        private void HandleWindowsSandboxSetupCompleted(IDictionary<string, object> parameters)
        {
            var result = AppServerWindowsSandboxMapper.BuildSetupCompleted(parameters);
            _context.RaiseEvent(new AppServerEventArgs(
                "windows_sandbox_setup_completed",
                result.Success
                    ? SharedLocalization.Text("AppServerClient.WindowsSandbox.SetupCompleted", "Windows Sandbox setup completed.")
                    : (string.IsNullOrWhiteSpace(result.Error)
                        ? SharedLocalization.Text("AppServerClient.WindowsSandbox.SetupFailed", "Windows Sandbox setup failed.")
                        : result.Error),
                itemStatus: result.Success ? "success" : "failed",
                windowsSandboxSetupCompleted: result));
        }

        private void HandleThreadStarted(IDictionary<string, object> parameters)
        {
            var thread = AppServerJsonValueReader.GetDictionary(parameters, "thread");
            var threadId = AppServerJsonValueReader.GetString(thread, "id");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.RememberLoadedThreadId(threadId);
            if (AppServerJsonValueReader.GetNullableBool(thread, "ephemeral") == true)
            {
                lock (_syncRoot)
                {
                    _ephemeralThreadIds.Add(threadId);
                }

                return;
            }

            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadStarted(threadId, AppServerThreadMapper.BuildThreadSummary(thread, _context.MapServerPathToClient)));
        }

        private void HandleThreadArchived(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.ForgetThreadState(threadId);
            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadArchived(threadId));
        }

        private void HandleThreadDeleted(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.ForgetThreadState(threadId);
            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadDeleted(threadId));
        }

        private void HandleThreadClosed(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.ForgetThreadState(threadId);
            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadClosed(threadId));
        }

        private void HandleThreadUnarchived(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadUnarchived(threadId));
        }

        private void HandleThreadCompacted(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.RaiseEvent(AppServerNotificationFactory.CreateThreadCompacted(threadId, AppServerJsonValueReader.GetString(parameters, "turnId")));
        }

        private void HandleThreadStatusChanged(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var status = AppServerJsonValueReader.GetDictionary(parameters, "status");
            var statusType = AppServerJsonValueReader.GetString(status, "type");
            if (!string.IsNullOrWhiteSpace(statusType))
            {
                Trace.TraceInformation(
                    "App Server thread status changed. ThreadId={0}; Status={1}",
                    threadId,
                    AppServerEventDiagnostics.AbbreviateForLog(statusType, 300));
                _context.RaiseEvent(AppServerNotificationFactory.CreateThreadStatusChanged(threadId, statusType, AppServerAgentActivityMapper.MapThreadStatus(status)));
            }
        }

        private void HandleThreadNameUpdated(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var threadName = AppServerJsonValueReader.GetString(parameters, "threadName");
            if (string.IsNullOrWhiteSpace(threadId) || string.IsNullOrWhiteSpace(threadName))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "thread_name_updated",
                threadName.Trim(),
                threadId: threadId));
        }

        private void HandleThreadGoalUpdated(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turnId = AppServerJsonValueReader.GetString(parameters, "turnId");
            var goal = AppServerProtocolMetadataMapper.BuildThreadGoalFromResult(parameters, threadId);
            if (goal == null)
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "thread_goal_updated",
                AppServerProtocolTextComposer.BuildThreadGoalUpdatedMessage(goal),
                threadId: goal.ThreadId,
                turnId: turnId,
                threadGoal: goal));
        }

        private void HandleThreadGoalCleared(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "thread_goal_cleared",
                SharedLocalization.Text("AppServerClient.ThreadGoal.Cleared", "Thread goal cleared."),
                threadId: threadId));
        }

        private void HandleTurnStarted(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turn = AppServerJsonValueReader.GetDictionary(parameters, "turn");
            var turnId = AppServerJsonValueReader.GetString(turn, "id");

            if (!string.IsNullOrWhiteSpace(threadId))
            {
                _context.RememberLoadedThreadId(threadId);
                if (!string.IsNullOrWhiteSpace(turnId))
                {
                    _context.RememberActiveTurnId(threadId, turnId);
                }
            }

            _context.RaiseEvent(AppServerNotificationFactory.CreateTurnStarted(threadId, turnId));
        }

        private void HandleTurnPlanUpdated(IDictionary<string, object> parameters)
        {
            _context.RaiseEvent(new AppServerEventArgs(
                "turn_plan_updated",
                SharedLocalization.Text("AppServerClient.Turn.PlanUpdated", "Plan updated."),
                threadId: AppServerJsonValueReader.GetString(parameters, "threadId"),
                turnId: AppServerJsonValueReader.GetString(parameters, "turnId"),
                explanation: AppServerJsonValueReader.GetString(parameters, "explanation"),
                planSteps: AppServerTurnPayloadMapper.BuildTurnPlanSteps(parameters)));
        }

        private void HandleTurnDiffUpdated(IDictionary<string, object> parameters)
        {
            var diffText = AppServerTurnPayloadMapper.ExtractDiffText(parameters);
            var changedFiles = AppServerTurnPayloadMapper.ExtractChangedFiles(parameters, diffText);
            if (string.IsNullOrWhiteSpace(diffText) && changedFiles.Count == 0)
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "turn_diff_updated",
                SharedLocalization.Text("AppServerClient.Turn.DiffUpdated", "Change summary updated."),
                threadId: AppServerJsonValueReader.GetString(parameters, "threadId"),
                turnId: AppServerJsonValueReader.GetString(parameters, "turnId"),
                diffText: diffText,
                changedFiles: changedFiles));
        }

        private bool NotifyUserMessage(string itemType, string threadId, string turnId, string itemId)
        {
            if (itemType != "userMessage") return false;
            _context.RaiseEvent(new AppServerEventArgs("user_message_changed", string.Empty, threadId, turnId, itemId));
            return true;
        }

        private void HandleItemStarted(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var item = AppServerJsonValueReader.GetDictionary(parameters, "item");
            var itemType = AppServerJsonValueReader.GetString(item, "type");
            var itemId = AppServerJsonValueReader.GetString(item, "id");
            if (string.IsNullOrWhiteSpace(itemType))
            {
                return;
            }

            if (NotifyUserMessage(itemType, threadId, turnId, itemId)) return;

            var canonicalActivity = AppServerCanonicalActivityMapper.Map(
                item,
                false,
                threadId,
                turnId,
                _context.MapServerPathToClient);
            if (canonicalActivity != null)
            {
                _context.RaiseEvent(canonicalActivity);
                return;
            }

            switch (itemType)
            {
                case "commandExecution":
                    _context.RaiseEvent(new AppServerEventArgs("command_started", string.Empty, threadId, turnId, itemId,
                        commandText: AppServerJsonValueReader.GetString(item, "command"),
                        workingDirectory: _context.MapServerPathToClient(AppServerJsonValueReader.GetString(item, "cwd"))));
                    break;
                case "mcpToolCall":
                    if (string.IsNullOrWhiteSpace(itemId))
                    {
                        return;
                    }

                    var serverName = AppServerJsonValueReader.GetString(item, "server");
                    var toolName = AppServerJsonValueReader.GetString(item, "tool");
                    var status = AppServerJsonValueReader.GetString(item, "status");

                    lock (_syncRoot)
                    {
                        _mcpToolCalls[itemId] = new PendingMcpToolCallItem
                        {
                            ItemId = itemId,
                            ServerName = serverName,
                            ToolName = toolName,
                            Status = status
                        };
                    }

                    _context.RaiseEvent(new AppServerEventArgs(
                        "mcp_tool_progress",
                        AppServerProtocolTextComposer.BuildMcpToolStatusText(null, false),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId,
                        mcpServerName: serverName,
                        mcpToolName: toolName,
                        itemStatus: status));
                    break;
                case "reasoning":
                    if (!string.IsNullOrWhiteSpace(itemId))
                    {
                        lock (_syncRoot)
                        {
                            _reasoningItems[itemId] = new PendingReasoningItem
                            {
                                ItemId = itemId
                            };
                        }
                    }

                    _context.RaiseEvent(new AppServerEventArgs(
                        "reasoning_started",
                        SharedLocalization.Text("AppServerClient.Reasoning.Started", "Analyzing"),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId));
                    break;
                case "fileChange":
                    if (!string.IsNullOrWhiteSpace(itemId))
                    {
                        lock (_syncRoot)
                        {
                            _fileChangeOutputBuffers[itemId] = new StringBuilder();
                        }
                    }

                    _context.RaiseEvent(new AppServerEventArgs(
                        "file_change_progress",
                        SharedLocalization.Text("AppServerClient.FileChange.Summarizing", "Summarizing file changes"),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId));
                    break;
                case "webSearch":
                    _context.RaiseEvent(new AppServerEventArgs(
                        "network_activity_started",
                        AppServerCompletedItemEventMapper.BuildWebSearchStatusText(item, true),
                        threadId: threadId,
                        turnId: turnId,
                        itemId: itemId,
                        details: AppServerCompletedItemEventMapper.ExtractWebSearchDetails(item)));
                    break;
            }
        }

        private void HandleAgentMessageOutputDelta(IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var delta = AppServerJsonValueReader.GetString(parameters, "delta");
            if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrEmpty(delta))
            {
                return;
            }

            lock (_syncRoot)
            {
                StringBuilder builder;
                if (!_agentMessageBuffers.TryGetValue(itemId, out builder))
                {
                    builder = new StringBuilder();
                    _agentMessageBuffers[itemId] = builder;
                }

                builder.Append(delta);
            }
        }

        private void HandlePlanOutputDelta(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var deltaText = AppServerTurnPayloadMapper.ExtractPlanDeltaText(parameters);
            if (string.IsNullOrWhiteSpace(itemId) && string.IsNullOrWhiteSpace(deltaText))
            {
                return;
            }

            var aggregatedText = deltaText;
            if (!string.IsNullOrWhiteSpace(itemId) && !string.IsNullOrEmpty(deltaText))
            {
                lock (_syncRoot)
                {
                    StringBuilder builder;
                    if (!_planItemBuffers.TryGetValue(itemId, out builder))
                    {
                        builder = new StringBuilder();
                        _planItemBuffers[itemId] = builder;
                    }

                    builder.Append(deltaText);
                    aggregatedText = builder.ToString();
                }
            }

            if (string.IsNullOrWhiteSpace(aggregatedText))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "plan_delta",
                SharedLocalization.Text("AppServerClient.Turn.PlanUpdating", "Plan is being updated."),
                threadId: threadId,
                turnId: turnId,
                itemId: itemId,
                planDeltaText: aggregatedText));
        }

        private void HandleCommandOutputDelta(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var delta = AppServerJsonValueReader.GetString(parameters, "delta");
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            if (string.IsNullOrEmpty(delta))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(itemId))
            {
                _context.RaiseEvent(new AppServerEventArgs(
                    "command_output",
                    delta,
                    threadId,
                    turnId,
                    itemId));
                return;
            }

            string aggregatedOutput = null;
            lock (_syncRoot)
            {
                var key = Tuple.Create(threadId, turnId, itemId);
                if (!_commandOutputBuffers.TryGetValue(key, out var buffer))
                    _commandOutputBuffers[key] = buffer = new CommandBuffer();
                var builder = buffer.Pending;
                builder.Append(delta);
                buffer.Result.Append(delta, 0, Math.Min(65537 - buffer.Result.Length, delta.Length));

                if (delta.IndexOf('\n') >= 0 || delta.IndexOf('\r') >= 0 || builder.Length >= 2048)
                {
                    aggregatedOutput = builder.ToString();
                    builder.Length = 0;
                }
            }

            if (!string.IsNullOrEmpty(aggregatedOutput))
            {
                _context.RaiseEvent(new AppServerEventArgs(
                    "command_output",
                    aggregatedOutput,
                    threadId,
                    turnId,
                    itemId));
            }
        }

        private void HandleFileChangeOutputDelta(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var delta = AppServerJsonValueReader.GetString(parameters, "delta");
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            if (string.IsNullOrEmpty(delta))
            {
                return;
            }

            string preview;
            if (string.IsNullOrWhiteSpace(itemId))
            {
                preview = BuildFileChangeProgressPreview(delta);
            }
            else
            {
                lock (_syncRoot)
                {
                    StringBuilder builder;
                    if (!_fileChangeOutputBuffers.TryGetValue(itemId, out builder))
                    {
                        builder = new StringBuilder();
                        _fileChangeOutputBuffers[itemId] = builder;
                    }

                    builder.Append(delta);
                    preview = BuildFileChangeProgressPreview(builder.ToString());
                }
            }

            if (string.IsNullOrWhiteSpace(preview))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "file_change_progress",
                preview,
                threadId: threadId,
                turnId: turnId,
                itemId: itemId));
        }

        private void HandleFileChangePatchUpdated(IDictionary<string, object> parameters)
        {
            var args = AppServerFileChangePatchMapper.BuildEvent(parameters);
            if (args != null)
            {
                _context.RaiseEvent(args);
            }
        }

        private void HandleStandaloneCommandOutputDelta(IDictionary<string, object> parameters)
        {
            var processId = AppServerJsonValueReader.GetString(parameters, "processId");
            var stream = AppServerJsonValueReader.GetString(parameters, "stream");
            var decodedText = AppServerJsonValueReader.GetString(parameters, "delta");
            if (string.IsNullOrEmpty(decodedText))
            {
                decodedText = DecodeCommandExecDelta((processId ?? string.Empty) + "\n" + (stream ?? string.Empty), AppServerJsonValueReader.GetString(parameters, "deltaBase64"));
            }

            if (string.IsNullOrEmpty(decodedText))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "command_exec_output",
                decodedText,
                processId: processId,
                outputStream: stream));
        }

        private void HandleCommandTerminalInteraction(IDictionary<string, object> parameters)
        {
            var item = AppServerJsonValueReader.GetDictionary(parameters, "item");
            var content = AppServerJsonValueReader.GetFirstNonEmptyString(
                parameters,
                "message",
                "text",
                "prompt",
                "reason",
                "status");
            if (string.IsNullOrWhiteSpace(content))
            {
                content = AppServerJsonValueReader.GetFirstNonEmptyString(item, "message", "text", "prompt", "reason", "status");
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                content = SharedLocalization.Text("AppServerClient.Command.TerminalInteraction", "Command requires input.");
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "command_terminal_interaction",
                content,
                threadId: AppServerJsonValueReader.GetString(parameters, "threadId"),
                turnId: AppServerJsonValueReader.GetString(parameters, "turnId"),
                itemId: AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "itemId") ?? AppServerJsonValueReader.GetString(item, "id"),
                commandText: AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "commandText", "command") ?? AppServerJsonValueReader.GetFirstNonEmptyString(item, "commandText", "command"),
                reason: AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "reason") ?? AppServerJsonValueReader.GetString(item, "reason"),
                details: AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "details") ?? AppServerJsonValueReader.GetString(item, "details"),
                processId: AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "processId") ?? AppServerJsonValueReader.GetString(item, "processId")));
        }

        private bool HandleContextCompactionItemCompleted(IDictionary<string, object> parameters)
        {
            var item = AppServerJsonValueReader.GetDictionary(parameters, "item");
            if (!string.Equals(AppServerJsonValueReader.GetString(item, "type"), "contextCompaction", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            RaiseCompletedItemEvent(item, AppServerJsonValueReader.GetString(parameters, "threadId"),
                AppServerJsonValueReader.GetString(parameters, "turnId"), null);
            return true;
        }

        private void HandleMcpToolCallProgress(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var message = AppServerJsonValueReader.GetString(parameters, "message");
            PendingMcpToolCallItem pendingItem = null;

            if (!string.IsNullOrWhiteSpace(itemId))
            {
                lock (_syncRoot)
                {
                    _mcpToolCalls.TryGetValue(itemId, out pendingItem);
                }
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "mcp_tool_progress",
                AppServerProtocolTextComposer.BuildMcpToolStatusText(message, false),
                threadId: threadId,
                turnId: turnId,
                itemId: itemId,
                mcpServerName: pendingItem != null ? pendingItem.ServerName : null,
                mcpToolName: pendingItem != null ? pendingItem.ToolName : null,
                itemStatus: pendingItem != null ? pendingItem.Status : null));
        }

        private void HandleReasoningSummaryTextDelta(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var delta = AppServerJsonValueReader.GetString(parameters, "delta");
            var summaryIndex = AppServerJsonValueReader.GetNullableInt(parameters, "summaryIndex") ?? 0;
            if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrEmpty(delta))
            {
                return;
            }

            string aggregatedSummary;
            lock (_syncRoot)
            {
                var pendingItem = GetOrCreatePendingReasoningItem(itemId);
                EnsureIndexedTextBuffer(pendingItem.SummaryParts, summaryIndex).Append(delta);
                aggregatedSummary = BuildReasoningSummaryText(pendingItem);
            }

            if (string.IsNullOrWhiteSpace(aggregatedSummary))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "reasoning_summary_delta",
                aggregatedSummary,
                threadId: threadId,
                turnId: turnId,
                itemId: itemId));
        }

        private void HandleReasoningSummaryPartAdded(IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var summaryIndex = AppServerJsonValueReader.GetNullableInt(parameters, "summaryIndex") ?? 0;
            if (string.IsNullOrWhiteSpace(itemId))
            {
                return;
            }

            lock (_syncRoot)
            {
                var pendingItem = GetOrCreatePendingReasoningItem(itemId);
                EnsureIndexedTextBuffer(pendingItem.SummaryParts, summaryIndex);
            }
        }

        private void HandleReasoningTextDelta(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var itemId = AppServerJsonValueReader.GetString(parameters, "itemId");
            var delta = AppServerJsonValueReader.GetString(parameters, "delta");
            var contentIndex = AppServerJsonValueReader.GetNullableInt(parameters, "contentIndex") ?? 0;
            if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrEmpty(delta))
            {
                return;
            }

            string preview;
            lock (_syncRoot)
            {
                var pendingItem = GetOrCreatePendingReasoningItem(itemId);
                EnsureIndexedTextBuffer(pendingItem.ContentParts, contentIndex).Append(delta);
                preview = BuildReasoningTextPreview(BuildReasoningContentText(pendingItem));
            }

            if (string.IsNullOrWhiteSpace(preview))
            {
                return;
            }

            _context.RaiseEvent(new AppServerEventArgs(
                "reasoning_text_delta",
                preview,
                threadId: threadId,
                turnId: turnId,
                itemId: itemId));
        }

        private void HandleItemCompleted(string threadId, string turnId, IDictionary<string, object> parameters)
        {
            var item = AppServerJsonValueReader.GetDictionary(parameters, "item");
            var itemType = AppServerJsonValueReader.GetString(item, "type");
            threadId = string.IsNullOrWhiteSpace(threadId) ? AppServerJsonValueReader.GetString(parameters, "threadId") : threadId;
            turnId = string.IsNullOrWhiteSpace(turnId) ? AppServerJsonValueReader.GetString(parameters, "turnId") : turnId;
            var itemId = AppServerJsonValueReader.GetString(item, "id");
            if (NotifyUserMessage(itemType, threadId, turnId, itemId)) return;

            var canonicalActivity = AppServerCanonicalActivityMapper.Map(
                item,
                true,
                threadId,
                turnId,
                _context.MapServerPathToClient);
            if (canonicalActivity != null)
            {
                _context.RaiseEvent(canonicalActivity);
                return;
            }

            string bufferedPlanText = null;
            string bufferedCommandOutput = null;
            string bufferedFileChangeOutput = null;
            string streamedCommandOutput = null;
            PendingMcpToolCallItem pendingMcpToolCall = null;
            PendingReasoningItem pendingReasoningItem = null;

            lock (_syncRoot)
            {
                if (!string.IsNullOrWhiteSpace(itemId))
                {
                    StringBuilder planBuilder;
                    if (_planItemBuffers.TryGetValue(itemId, out planBuilder))
                    {
                        bufferedPlanText = planBuilder.ToString();
                        _planItemBuffers.Remove(itemId);
                    }

                    var commandKey = Tuple.Create(threadId, turnId, itemId);
                    if (_commandOutputBuffers.TryGetValue(commandKey, out var commandBuffer))
                    {
                        bufferedCommandOutput = commandBuffer.Pending.ToString();
                        streamedCommandOutput = commandBuffer.Result.ToString();
                        _commandOutputBuffers.Remove(commandKey);
                    }

                    StringBuilder fileChangeOutputBuilder;
                    if (_fileChangeOutputBuffers.TryGetValue(itemId, out fileChangeOutputBuilder))
                    {
                        bufferedFileChangeOutput = fileChangeOutputBuilder.ToString();
                        _fileChangeOutputBuffers.Remove(itemId);
                    }

                    if (_mcpToolCalls.TryGetValue(itemId, out pendingMcpToolCall))
                    {
                        _mcpToolCalls.Remove(itemId);
                    }

                    if (_reasoningItems.TryGetValue(itemId, out pendingReasoningItem))
                    {
                        _reasoningItems.Remove(itemId);
                    }
                }
            }

            switch (itemType)
            {
                case "agentMessage":
                    var finalText = AppServerJsonValueReader.GetString(item, "text");
                    if (string.IsNullOrWhiteSpace(finalText) && itemId != null)
                    {
                        lock (_syncRoot)
                        {
                            StringBuilder builder;
                            if (_agentMessageBuffers.TryGetValue(itemId, out builder))
                            {
                                finalText = builder.ToString();
                            }
                        }
                    }

                    // A completed message without an item id still carries its text; only its buffer lookup is skipped.
                    if (itemId != null)
                    {
                        lock (_syncRoot)
                        {
                            _agentMessageBuffers.Remove(itemId);
                        }
                    }

                    if (string.Equals(AppServerJsonValueReader.GetString(item, "delivery"), "async", StringComparison.OrdinalIgnoreCase))
                    {
                        var questions = AppServerInteractionRequestMapper.BuildAsyncUserInputQuestions(item);
                        if (questions.Count > 0)
                        {
                            _context.RaiseEvent(new AppServerEventArgs(
                                "async_input_requested",
                                finalText,
                                threadId,
                                turnId,
                                itemId,
                                toolQuestions: questions));
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(finalText))
                    {
                        _context.RaiseEvent(new AppServerEventArgs("assistant", finalText, threadId, turnId, itemId));
                    }
                    break;
                case "plan":
                    var finalPlanText = AppServerJsonValueReader.GetString(item, "text");
                    if (string.IsNullOrWhiteSpace(finalPlanText))
                    {
                        finalPlanText = bufferedPlanText;
                    }

                    if (!string.IsNullOrWhiteSpace(finalPlanText))
                    {
                        _context.RaiseEvent(new AppServerEventArgs("plan", AppServerProtocolTextComposer.BuildPlanMessageText(finalPlanText), threadId, turnId, itemId));
                    }
                    break;
                case "commandExecution":
                    var command = AppServerJsonValueReader.GetString(item, "command");
                    var commandWorkingDirectory = _context.MapServerPathToClient(AppServerJsonValueReader.GetString(item, "cwd"));
                    var aggregatedOutput = AppServerJsonValueReader.GetString(item, "aggregatedOutput");
                    if (!string.IsNullOrWhiteSpace(bufferedCommandOutput))
                    {
                        _context.RaiseEvent(new AppServerEventArgs(
                            "command_output",
                            bufferedCommandOutput,
                            threadId,
                            turnId,
                            itemId,
                            commandText: command,
                            workingDirectory: commandWorkingDirectory));
                    }

                    if (!string.IsNullOrWhiteSpace(aggregatedOutput) && streamedCommandOutput == null)
                    {
                        _context.RaiseEvent(new AppServerEventArgs(
                            "command_output",
                            aggregatedOutput,
                            threadId,
                            turnId,
                            itemId,
                            commandText: command,
                            workingDirectory: commandWorkingDirectory));
                    }

                    RaiseCompletedItemEvent(item, threadId, turnId, new AppServerCompletedItemStreamState { CommandOutput = streamedCommandOutput });
                    break;
                case "reasoning":
                    RaiseCompletedItemEvent(item, threadId, turnId, new AppServerCompletedItemStreamState
                    {
                        ReasoningSummary = BuildReasoningSummaryText(pendingReasoningItem),
                        ReasoningContent = BuildReasoningContentText(pendingReasoningItem)
                    });
                    break;
                case "fileChange":
                    RaiseCompletedItemEvent(item, threadId, turnId, new AppServerCompletedItemStreamState { FileChangeOutput = bufferedFileChangeOutput });
                    break;
                case "mcpToolCall":
                    RaiseCompletedItemEvent(item, threadId, turnId, pendingMcpToolCall == null ? null : new AppServerCompletedItemStreamState
                    {
                        McpServerName = pendingMcpToolCall.ServerName,
                        McpToolName = pendingMcpToolCall.ToolName,
                        McpStatus = pendingMcpToolCall.Status
                    });
                    break;
                case "webSearch":
                    RaiseCompletedItemEvent(item, threadId, turnId, null);
                    break;
            }
        }

        private void RaiseCompletedItemEvent(IDictionary<string, object> item, string threadId, string turnId, AppServerCompletedItemStreamState streamed)
        {
            var eventArgs = AppServerCompletedItemEventMapper.Map(item, threadId, turnId, _context.MapServerPathToClient, streamed);
            if (eventArgs != null)
            {
                _context.RaiseEvent(eventArgs);
            }
        }

        private void HandleTurnCompleted(string threadId, IDictionary<string, object> parameters)
        {
            var turn = AppServerJsonValueReader.GetDictionary(parameters, "turn");
            var turnId = AppServerJsonValueReader.GetString(turn, "id");

            var active = _context.TryForgetActiveTurnId(threadId, turnId);
            if (!active && string.IsNullOrEmpty(turnId)) return;
            // Interrupted commands need not get item/completed. Capture their full prefix before the terminal event.
            var pending = new List<AppServerEventArgs>();
            lock (_syncRoot)
            {
                foreach (var key in new List<Tuple<string, string, string>>(_commandOutputBuffers.Keys))
                {
                    if (key.Item1 != threadId || !string.IsNullOrEmpty(turnId) && key.Item2 != turnId) continue;
                    if (active) pending.Add(new AppServerEventArgs("command_output_snapshot", "", threadId, key.Item2, key.Item3,
                        commandOutput: _commandOutputBuffers[key].Result.ToString()));
                    _commandOutputBuffers.Remove(key);
                }
            }
            if (!active) return;
            foreach (var output in pending) _context.RaiseEvent(output);

            var status = AppServerJsonValueReader.GetString(turn, "status");
            if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
            {
                var error = AppServerJsonValueReader.GetDictionary(turn, "error");
                var errorMessage = AppServerJsonValueReader.GetString(error, "message");
                var reason = AppServerJsonValueReader.GetString(error, "codexErrorInfo");
                HandleTurnFailed(threadId, turnId, errorMessage, reason);
                return;
            }

            if (string.Equals(status, "interrupted", StringComparison.OrdinalIgnoreCase))
            {
                _context.RaiseEvent(AppServerNotificationFactory.CreateTurnInterrupted(threadId, turnId));
                return;
            }

            _context.RaiseEvent(AppServerNotificationFactory.CreateTurnCompleted(threadId, turnId));
        }

        private void HandleTurnFailed(string threadId, string turnId, string errorMessage, string reason = null)
        {
            var eventArgs = AppServerNotificationFactory.CreateTurnFailed(threadId, turnId, errorMessage, reason);
            // Upstream error text can echo request URLs or keys; the log records only its size.
            Trace.TraceWarning(
                "App Server turn failed. ThreadId={0}; TurnId={1}; MessageLength={2}",
                threadId,
                turnId,
                (eventArgs.Content ?? string.Empty).Length);
            _context.RaiseEvent(eventArgs);
        }

        private void HandleError(IDictionary<string, object> parameters)
        {
            var error = AppServerJsonValueReader.GetDictionary(parameters, "error");
            var errorMessage = AppServerJsonValueReader.GetString(error, "message");
            var reason = AppServerJsonValueReader.GetString(error, "codexErrorInfo");
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turnId = AppServerJsonValueReader.GetString(parameters, "turnId");
            var willRetry = AppServerJsonValueReader.GetNullableBool(parameters, "willRetry") == true;
            var eventArgs = AppServerNotificationFactory.CreateError(threadId, turnId, errorMessage, reason, willRetry);
            Trace.TraceWarning(
                "App Server error event. ThreadId={0}; TurnId={1}; MessageLength={2}",
                threadId,
                turnId,
                (eventArgs.Content ?? string.Empty).Length);
            _context.RaiseEvent(eventArgs);
        }

        private void HandleAccountUpdated(IDictionary<string, object> parameters)
        {
            var authMode = AppServerJsonValueReader.GetString(parameters, "authMode");
            var planType = AppServerJsonValueReader.GetString(parameters, "planType");
            _context.RaiseEvent(AppServerNotificationFactory.CreateAuthChanged(authMode, planType));
        }

        private void HandleAccountLoginCompleted(IDictionary<string, object> parameters)
        {
            var success = AppServerJsonValueReader.GetNullableBool(parameters, "success").GetValueOrDefault();
            _context.RaiseEvent(AppServerNotificationFactory.CreateAuthLoginCompleted(
                success,
                AppServerJsonValueReader.GetString(parameters, "error"),
                AppServerJsonValueReader.GetString(parameters, "loginId")));
        }

        private void HandleMcpServerOauthLoginCompleted(IDictionary<string, object> parameters)
        {
            var serverName = AppServerJsonValueReader.GetFirstNonEmptyString(parameters, "name", "serverName");
            var success = AppServerJsonValueReader.GetNullableBool(parameters, "success");
            _context.RaiseEvent(AppServerNotificationFactory.CreateMcpOauthLoginCompleted(
                serverName,
                success,
                AppServerJsonValueReader.GetString(parameters, "error")));
        }

        private void HandleSkillsChanged()
        {
            _context.RaiseEvent(new AppServerEventArgs(
                "skills_changed",
                SharedLocalization.Text("AppServerClient.Skills.Changed", "Detected changes in skill files.")));
        }

        private void HandleRateLimitsUpdated()
        {
            _context.RaiseEvent(AppServerNotificationFactory.CreateRateLimitsChanged());
        }

        private void HandleThreadTokenUsageUpdated(IDictionary<string, object> parameters)
        {
            var threadId = AppServerJsonValueReader.GetString(parameters, "threadId");
            var turnId = AppServerJsonValueReader.GetString(parameters, "turnId");
            var tokenUsage = AppServerJsonValueReader.GetDictionary(parameters, "tokenUsage");
            var total = AppServerJsonValueReader.GetDictionary(tokenUsage, "total");
            var last = AppServerJsonValueReader.GetDictionary(tokenUsage, "last");
            var usage = new AppServerThreadTokenUsageSnapshot
            {
                Total = BuildTokenUsageBreakdown(total),
                Last = BuildTokenUsageBreakdown(last),
                ModelContextWindow = AppServerJsonValueReader.GetNullableLong(tokenUsage, "modelContextWindow")
            };

            _context.RaiseEvent(AppServerNotificationFactory.CreateTokenUsage(
                threadId,
                turnId,
                usage));
        }

        private static AppServerTokenUsageBreakdown BuildTokenUsageBreakdown(IDictionary<string, object> source)
        {
            var count = AppServerJsonValueReader.GetNullableLong(source, "totalTokens");
            if (!count.HasValue || count.Value < 0) return null;
            return new AppServerTokenUsageBreakdown
            {
                TotalTokens = count.Value,
                InputTokens = AppServerJsonValueReader.GetNullableLong(source, "inputTokens").GetValueOrDefault(),
                CachedInputTokens = AppServerJsonValueReader.GetNullableLong(source, "cachedInputTokens").GetValueOrDefault(),
                OutputTokens = AppServerJsonValueReader.GetNullableLong(source, "outputTokens").GetValueOrDefault(),
                ReasoningOutputTokens = AppServerJsonValueReader.GetNullableLong(source, "reasoningOutputTokens").GetValueOrDefault()
            };
        }

        private void HandleServerRequestResolved(IDictionary<string, object> parameters)
        {
            _context.ClearResolvedInteractionRequest(AppServerJsonValueReader.GetString(parameters, "requestId"));
        }

        private PendingReasoningItem GetOrCreatePendingReasoningItem(string itemId)
        {
            PendingReasoningItem pendingItem;
            if (!_reasoningItems.TryGetValue(itemId, out pendingItem))
            {
                pendingItem = new PendingReasoningItem
                {
                    ItemId = itemId
                };
                _reasoningItems[itemId] = pendingItem;
            }

            return pendingItem;
        }

        private static StringBuilder EnsureIndexedTextBuffer(SortedDictionary<int, StringBuilder> parts, int index)
        {
            if (parts == null)
            {
                return new StringBuilder();
            }

            StringBuilder builder;
            if (!parts.TryGetValue(index, out builder))
            {
                builder = new StringBuilder();
                parts[index] = builder;
            }

            return builder;
        }

        private static string BuildReasoningSummaryText(PendingReasoningItem pendingItem)
        {
            return pendingItem == null ? string.Empty : JoinIndexedTextParts(pendingItem.SummaryParts);
        }

        private static string BuildReasoningContentText(PendingReasoningItem pendingItem)
        {
            return pendingItem == null ? string.Empty : JoinIndexedTextParts(pendingItem.ContentParts);
        }

        private static string JoinIndexedTextParts(SortedDictionary<int, StringBuilder> parts)
        {
            if (parts == null || parts.Count == 0)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            foreach (var pair in parts)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                var text = pair.Value.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    lines.Add(text);
                }
            }

            return lines.Count == 0 ? string.Empty : string.Join(Environment.NewLine, lines.ToArray());
        }

        private static string BuildReasoningTextPreview(string text)
        {
            return AppServerProtocolTextComposer.BuildRecentTextPreview(text, 3, 220);
        }

        private static string BuildFileChangeProgressPreview(string text)
        {
            return AppServerProtocolTextComposer.BuildFileChangeProgressPreview(text);
        }

        private string DecodeCommandExecDelta(string streamKey, string deltaBase64)
        {
            if (string.IsNullOrWhiteSpace(deltaBase64))
            {
                return string.Empty;
            }

            byte[] chunk;
            try
            {
                chunk = Convert.FromBase64String(deltaBase64);
            }
            catch (FormatException)
            {
                return string.Empty;
            }

            lock (_syncRoot)
            {
                byte[] pending;
                var bytes = chunk;
                if (_commandOutputPendingBytes.TryGetValue(streamKey, out pending))
                {
                    _commandOutputPendingBytes.Remove(streamKey);
                    bytes = new byte[pending.Length + chunk.Length];
                    Buffer.BlockCopy(pending, 0, bytes, 0, pending.Length);
                    Buffer.BlockCopy(chunk, 0, bytes, pending.Length, chunk.Length);
                }

                var tail = IncompleteUtf8TailLength(bytes);
                try
                {
                    var text = StrictUtf8.GetString(bytes, 0, bytes.Length - tail);
                    if (tail > 0)
                    {
                        var rest = new byte[tail];
                        Buffer.BlockCopy(bytes, bytes.Length - tail, rest, 0, tail);
                        _commandOutputPendingBytes[streamKey] = rest;
                    }

                    return text;
                }
                catch (DecoderFallbackException)
                {
                    // Not UTF-8 (for example a console code page); decode with the system code page.
                    return Encoding.Default.GetString(bytes);
                }
            }
        }

        // Length of a UTF-8 sequence cut off at the end of the buffer (0 when the buffer ends on a character).
        internal static int IncompleteUtf8TailLength(byte[] bytes)
        {
            for (var i = 1; i <= 3 && i <= bytes.Length; i++)
            {
                var value = bytes[bytes.Length - i];
                if ((value & 0xC0) == 0x80)
                {
                    continue;
                }

                var length = (value & 0xE0) == 0xC0 ? 2 : (value & 0xF0) == 0xE0 ? 3 : (value & 0xF8) == 0xF0 ? 4 : 1;
                return length > i ? i : 0;
            }

            return 0;
        }

        private sealed class PendingMcpToolCallItem
        {
            public string ItemId { get; set; }

            public string ServerName { get; set; }

            public string ToolName { get; set; }

            public string Status { get; set; }
        }

        private sealed class PendingReasoningItem
        {
            public PendingReasoningItem()
            {
                SummaryParts = new SortedDictionary<int, StringBuilder>();
                ContentParts = new SortedDictionary<int, StringBuilder>();
            }

            public string ItemId { get; set; }

            public SortedDictionary<int, StringBuilder> SummaryParts { get; private set; }

            public SortedDictionary<int, StringBuilder> ContentParts { get; private set; }
        }
    }
}
