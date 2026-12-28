using System;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Helpers;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal static class SubAgentDisplayPlanner
    {
        internal static string Abbreviate(string value)
        {
            var text = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
            return text.Length > 160 ? text.Substring(0, 157) + "..." : text;
        }

        /// <summary>Lists each agent right after the agent that spawned it, keeping the given order among siblings.</summary>
        internal static List<ChatSession> OrderAsTree(IEnumerable<ChatSession> agents)
        {
            var list = (agents ?? Enumerable.Empty<ChatSession>()).Where(agent => agent != null).ToList();
            var threadIds = new HashSet<string>(list.Select(agent => agent.ThreadId).Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.OrdinalIgnoreCase);
            var children = list.ToLookup(agent => agent.ParentThreadId ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            var ordered = new List<ChatSession>();
            var visited = new HashSet<ChatSession>();
            void Visit(ChatSession agent)
            {
                if (!visited.Add(agent)) return;
                ordered.Add(agent);
                if (!string.IsNullOrWhiteSpace(agent.ThreadId))
                    foreach (var child in children[agent.ThreadId]) Visit(child);
            }
            foreach (var agent in list.Where(agent => string.IsNullOrWhiteSpace(agent.ParentThreadId) || !threadIds.Contains(agent.ParentThreadId))) Visit(agent);
            foreach (var agent in list) Visit(agent); // A parent cycle has no root; its agents still appear.
            return ordered;
        }

        /// <summary>Names an agent's parent: the main agent, another listed subagent, or the raw thread id when neither is known.</summary>
        internal static string BuildParentName(ChatSession agent, IEnumerable<ChatSession> agents, string mainThreadId)
        {
            var parentThreadId = agent?.ParentThreadId;
            if (string.IsNullOrWhiteSpace(parentThreadId)) return string.Empty;
            if (string.Equals(parentThreadId, mainThreadId, StringComparison.OrdinalIgnoreCase))
                return UiLocalization.Text("SubAgentWorkbenchForm.Value.MainAgent", "Main agent");
            var parent = agents?.FirstOrDefault(candidate => candidate != null &&
                string.Equals(candidate.ThreadId, parentThreadId, StringComparison.OrdinalIgnoreCase));
            return BuildRequesterName(parent, null) ?? parentThreadId;
        }

        /// <summary>Names the subagent behind a request, or null when a main thread or an unknown thread asked.</summary>
        internal static string BuildRequesterName(ChatSession session, IDictionary<string, AppServerThreadSummary> knownAgents, string threadId)
        {
            AppServerThreadSummary summary = null;
            knownAgents?.TryGetValue(threadId ?? session?.ThreadId ?? string.Empty, out summary);
            return BuildRequesterName(session, summary);
        }

        internal static string BuildRequesterName(ChatSession session, AppServerThreadSummary summary)
        {
            if (!SessionListProjection.IsSubAgent(session) && string.IsNullOrWhiteSpace(summary?.ParentThreadId)) return null;
            var name = TextValueHelper.FirstNonEmptyTrimmed(session?.SubAgentNickname, summary?.AgentNickname,
                session?.Title, summary?.Title, session?.ThreadId, summary?.ThreadId);
            var role = TextValueHelper.FirstNonEmptyTrimmed(session?.SubAgentRole, summary?.AgentRole);
            return role.Length == 0 ? name : string.Format(
                UiLocalization.Text("SubAgentWorkbenchForm.NameWithRole.Template", "{0} ({1})"), name, role);
        }

        internal static string BuildRequesterLabel(string requesterName)
        {
            return string.Format(UiLocalization.Text("SubAgentWorkbenchForm.Requester.Label.Template", "Subagent {0}"), requesterName);
        }

        /// <summary>Puts "Subagent X asks:" before the text of a subagent's request; any other text is returned unchanged.</summary>
        internal static string WithRequester(string requesterName, string text)
        {
            return string.IsNullOrWhiteSpace(requesterName) ? text : string.Format(
                UiLocalization.Text("SubAgentWorkbenchForm.Requester.Template", "{0} asks: {1}"), BuildRequesterLabel(requesterName), text);
        }

        /// <summary>One status: a live thread state wins, then the agent's last reported state, then the stored thread state.</summary>
        internal static string BuildStatus(AppServerThreadStatus threadStatus, string agentStatus)
        {
            var flags = threadStatus?.ActiveFlags;
            if (flags != null && flags.Contains("waitingOnApproval")) return Translate("waitingOnApproval");
            if (flags != null && flags.Contains("waitingOnUserInput")) return Translate("waitingOnUserInput");
            if (threadStatus?.Type == "active" || threadStatus?.Type == "systemError") return Translate(threadStatus.Type);
            // A reported "running" is stale once the thread itself is known not to be active.
            var reportedIsCurrent = !string.IsNullOrWhiteSpace(agentStatus) && (agentStatus != "running" || threadStatus == null);
            return Translate(reportedIsCurrent ? agentStatus : threadStatus?.Type);
        }

        private static string Translate(string value)
        {
            switch (value)
            {
                case "active": case "running": return UiLocalization.Text("SubAgentWorkbenchForm.State.Running", "Running");
                case "idle": return UiLocalization.Text("SubAgentWorkbenchForm.State.Idle", "Idle");
                case "completed": return UiLocalization.Text("SubAgentWorkbenchForm.State.Completed", "Reported complete");
                case "waitingOnApproval": return UiLocalization.Text("SubAgentWorkbenchForm.State.Approval", "Waiting for approval");
                case "waitingOnUserInput": return UiLocalization.Text("SubAgentWorkbenchForm.State.Input", "Waiting for input");
                case "notLoaded": return UiLocalization.Text("SubAgentWorkbenchForm.State.Unloaded", "Not loaded");
                case "shutdown": return UiLocalization.Text("SubAgentWorkbenchForm.State.Closed", "Agent closed");
                case "interrupted": return UiLocalization.Text("SubAgentWorkbenchForm.State.Interrupted", "Interrupted");
                case "systemError": case "errored": return UiLocalization.Text("SubAgentWorkbenchForm.State.Error", "Error");
                case "pendingInit": return UiLocalization.Text("SubAgentWorkbenchForm.State.Starting", "Starting");
                case "notFound": return UiLocalization.Text("SubAgentWorkbenchForm.State.NotFound", "Agent not found");
                default: return UiLocalization.Text("SubAgentWorkbenchForm.State.Unknown", "Unknown");
            }
        }
    }
}
