using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerAgentActivityMapper
    {
        internal static AppServerThreadStatus MapThreadStatus(IDictionary<string, object> status)
        {
            var type = AppServerJsonValueReader.GetString(status, "type");
            return string.IsNullOrWhiteSpace(type) ? null : new AppServerThreadStatus
            {
                Type = type,
                ActiveFlags = ReadStrings(status, "activeFlags")
            };
        }

        internal static AppServerEventArgs Map(IDictionary<string, object> item, string threadId, string turnId, bool historical = false)
        {
            var type = AppServerJsonValueReader.GetString(item, "type");
            if (type == "subAgentActivity")
            {
                var activity = new AppServerSubAgentActivity
                {
                    AgentThreadId = AppServerJsonValueReader.GetString(item, "agentThreadId"),
                    AgentPath = AppServerJsonValueReader.GetString(item, "agentPath"),
                    Kind = AppServerJsonValueReader.GetString(item, "kind")
                };
                var agent = string.IsNullOrWhiteSpace(activity.AgentPath) ? activity.AgentThreadId : activity.AgentPath;
                return new AppServerEventArgs("subagent_activity", BuildSubAgentActivityText(item, activity),
                    threadId: threadId, turnId: turnId, itemId: AppServerJsonValueReader.GetString(item, "id"),
                    reason: activity.Kind, details: agent, itemStatus: activity.Kind,
                    subAgentActivity: activity, isHistorical: historical);
            }
            if (type != "collabAgentToolCall") return null;

            var states = new Dictionary<string, AppServerCollabAgentState>(StringComparer.Ordinal);
            foreach (var pair in AppServerJsonValueReader.GetDictionary(item, "agentsStates"))
            {
                var state = pair.Value as IDictionary<string, object>;
                if (state == null) continue;
                states[pair.Key] = new AppServerCollabAgentState
                {
                    Status = AppServerJsonValueReader.GetString(state, "status"),
                    Message = AppServerJsonValueReader.GetString(state, "message")
                };
            }
            var collaboration = new AppServerCollaborationActivity
            {
                SenderThreadId = AppServerJsonValueReader.GetString(item, "senderThreadId"),
                ReceiverThreadIds = ReadStrings(item, "receiverThreadIds"),
                Tool = AppServerJsonValueReader.GetString(item, "tool"),
                Status = AppServerJsonValueReader.GetString(item, "status"),
                AgentsStates = states,
                Prompt = AppServerJsonValueReader.GetString(item, "prompt"),
                RequestedModel = AppServerJsonValueReader.GetString(item, "model"),
                RequestedReasoningEffort = AppServerJsonValueReader.GetString(item, "reasoningEffort")
            };
            return new AppServerEventArgs("collab_agent_tool_call", BuildCollaborationText(collaboration),
                threadId: threadId, turnId: turnId, itemId: AppServerJsonValueReader.GetString(item, "id"),
                itemStatus: collaboration.Status, collaboration: collaboration, isHistorical: historical);
        }

        private static string BuildSubAgentActivityText(IDictionary<string, object> item, AppServerSubAgentActivity activity)
        {
            // "/root/network_audit" reads as "network_audit"; the full path stays in the event details.
            var path = (activity.AgentPath ?? string.Empty).Trim().TrimEnd('/');
            var name = path.Length == 0 ? activity.AgentThreadId : path.Substring(path.LastIndexOf('/') + 1);
            var settings = string.Join(", ", new[] { AppServerJsonValueReader.GetString(item, "model"), AppServerJsonValueReader.GetString(item, "reasoningEffort") }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            if (settings.Length > 0)
                name = string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Settings.Template", "{0} ({1})"), name, settings);
            name = Abbreviate(name);
            switch (activity.Kind)
            {
                case "started": return string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Started.Template", "Subagent started: {0}"), name);
                case "interacted": return string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Interacted.Template", "Subagent received input: {0}"), name);
                case "completed": return string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Completed.Template", "Subagent completed: {0}"), name);
                case "interrupted": return string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Interrupted.Template", "Subagent interrupted: {0}"), name);
                default:
                    return string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Activity.Template", "Subagent activity ({0}): {1}"),
                        Abbreviate(activity.Kind), name);
            }
        }

        private static string BuildCollaborationText(AppServerCollaborationActivity call)
        {
            var count = call.ReceiverThreadIds.Concat(call.AgentsStates.Keys).Distinct(StringComparer.Ordinal).Count();
            string text;
            string detail = Abbreviate(call.Prompt);
            switch (call.Tool)
            {
                case "spawnAgent":
                    text = SharedLocalization.Text("AppServerClient.Collab.Spawn", "Spawn a subagent");
                    var settings = string.Join(", ", new[] { call.RequestedModel, call.RequestedReasoningEffort }.Where(value => !string.IsNullOrWhiteSpace(value)));
                    if (settings.Length > 0)
                        text = string.Format(SharedLocalization.Text("AppServerClient.SubAgent.Settings.Template", "{0} ({1})"), text, settings);
                    break;
                case "sendInput":
                case "sendMessage":
                case "followupTask":
                    text = Format("AppServerClient.Collab.SendInput.Template", "Message subagents ({0})", count);
                    break;
                case "resumeAgent":
                    text = Format("AppServerClient.Collab.Resume.Template", "Resume subagents ({0})", count);
                    break;
                case "wait":
                    text = Format("AppServerClient.Collab.Wait.Template", "Wait for subagents ({0})", count);
                    detail = BuildAgentStatesText(call.AgentsStates);
                    break;
                case "closeAgent":
                    text = Format("AppServerClient.Collab.Close.Template", "Close subagents ({0})", count);
                    break;
                case "interruptAgent":
                    text = Format("AppServerClient.Collab.Interrupt.Template", "Interrupt subagents ({0})", count);
                    break;
                case "listAgents":
                    text = SharedLocalization.Text("AppServerClient.Collab.List", "List subagents");
                    break;
                default:
                    text = Format("AppServerClient.Collab.Other.Template", "Subagent tool {0}", Abbreviate(call.Tool));
                    break;
            }
            if (detail.Length > 0)
                text = string.Format(SharedLocalization.Text("AppServerClient.Collab.Detail.Template", "{0}: {1}"), text, detail);
            string status;
            switch (call.Status)
            {
                case "inProgress": status = SharedLocalization.Text("AppServerClient.Collab.Status.InProgress", "in progress"); break;
                case "failed": status = SharedLocalization.Text("AppServerClient.Collab.Status.Failed", "failed"); break;
                case "interrupted": status = SharedLocalization.Text("AppServerClient.Collab.Status.Interrupted", "interrupted"); break;
                default: return text;
            }
            return string.Format(SharedLocalization.Text("AppServerClient.Collab.Status.Template", "{0} ({1})"), text, status);
        }

        /// <summary>"2 completed, 1 running", each state in the order it first appears.</summary>
        private static string BuildAgentStatesText(IReadOnlyDictionary<string, AppServerCollabAgentState> states)
        {
            var parts = states.Values.Where(state => state != null && !string.IsNullOrWhiteSpace(state.Status))
                .GroupBy(state => state.Status, StringComparer.Ordinal)
                .Select(group => string.Format(SharedLocalization.Text("AppServerClient.Collab.StateCount.Template", "{1} {0}"),
                    AgentStateLabel(group.Key), group.Count()));
            return string.Join(SharedLocalization.Text("AppServerClient.Collab.StateSeparator", ", "), parts);
        }

        private static string AgentStateLabel(string status)
        {
            switch (status)
            {
                case "pendingInit": return SharedLocalization.Text("AppServerClient.Collab.State.PendingInit", "starting");
                case "running": return SharedLocalization.Text("AppServerClient.Collab.State.Running", "running");
                case "interrupted": return SharedLocalization.Text("AppServerClient.Collab.State.Interrupted", "interrupted");
                case "completed": return SharedLocalization.Text("AppServerClient.Collab.State.Completed", "completed");
                case "errored": return SharedLocalization.Text("AppServerClient.Collab.State.Errored", "failed");
                case "shutdown": return SharedLocalization.Text("AppServerClient.Collab.State.Shutdown", "closed");
                case "notFound": return SharedLocalization.Text("AppServerClient.Collab.State.NotFound", "not found");
                default: return Abbreviate(status);
            }
        }

        private static string Format(string key, string fallback, object value)
        {
            return string.Format(SharedLocalization.Text(key, fallback), value);
        }

        private static string Abbreviate(string value)
        {
            var normalized = (value ?? string.Empty).Trim();
            return normalized.Length <= 240 ? normalized : normalized.Substring(0, 237) + "...";
        }

        private static IReadOnlyList<string> ReadStrings(IDictionary<string, object> source, string key)
        {
            var result = new List<string>();
            object value;
            if (source == null || !source.TryGetValue(key, out value) || value is string) return result;
            var values = value as IEnumerable;
            if (values == null) return result;
            foreach (var entry in values)
            {
                var text = entry as string;
                if (!string.IsNullOrWhiteSpace(text)) result.Add(text);
            }
            return result;
        }
    }
}
