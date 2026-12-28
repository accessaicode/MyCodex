using System;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;

namespace MyCodex.WinForms.Forms
{
    /// <summary>
    /// What the current App Server connection has reported about subagents: thread summaries, the state each agent
    /// last reported, the latest request sent to it, and per-thread event counters that let a slower thread read
    /// yield to newer events.
    /// </summary>
    internal sealed class SubAgentRuntimeState
    {
        private readonly Dictionary<string, int> _eventVersions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Late notifications and reads started before a permanent deletion can arrive after the batch ends.
        internal HashSet<string> DeletedThreads { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal Dictionary<string, AppServerThreadSummary> Summaries { get; } =
            new Dictionary<string, AppServerThreadSummary>(StringComparer.OrdinalIgnoreCase);

        internal Dictionary<string, string> Statuses { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal Dictionary<string, string> RecentWork { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Parents whose history has been read once to recover earlier agent states and requests.</summary>
        internal HashSet<string> PrimedParents { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The conversation whose agents were last listed while it was idle; an idle conversation is listed once.</summary>
        internal string ListedIdleParentThreadId { get; set; }

        internal AppServerThreadSummary GetSummary(string threadId) => Find(Summaries, threadId);

        internal string GetStatus(string threadId) => Find(Statuses, threadId);

        internal string GetRecentWork(string threadId) => Find(RecentWork, threadId);

        internal int GetEventVersion(string threadId)
        {
            _eventVersions.TryGetValue(threadId ?? string.Empty, out var version);
            return version;
        }

        /// <summary>Counts a live event against every thread it may change.</summary>
        internal void CountEvent(AppServerEventArgs e)
        {
            var affectedThreads = new[] { e.ThreadId, e.SubAgentActivity?.AgentThreadId }
                .Concat(e.Collaboration?.ReceiverThreadIds ?? Array.Empty<string>())
                .Concat(e.Collaboration?.AgentsStates?.Keys ?? Enumerable.Empty<string>());
            foreach (var threadId in affectedThreads.Where(id => !string.IsNullOrWhiteSpace(id) && !DeletedThreads.Contains(id)).Distinct(StringComparer.OrdinalIgnoreCase))
                _eventVersions[threadId] = GetEventVersion(threadId) + 1;
        }

        /// <summary>Keeps a thread read that no newer event overtook.</summary>
        internal void RecordThread(string threadId, AppServerThreadDetails details)
        {
            Summaries[threadId] = details;
            var latestInput = details.Messages.LastOrDefault(message => string.Equals(message.Sender, "user", StringComparison.OrdinalIgnoreCase));
            if (latestInput != null) RecentWork[threadId] = latestInput.Content;
        }

        /// <summary>History never overwrites a state a live event already reported.</summary>
        internal void RecordActivity(AppServerSubAgentActivity activity, bool historical)
        {
            if (historical && Statuses.ContainsKey(activity.AgentThreadId)) return;
            // Interaction may only deliver a message; the refreshed thread decides whether work started.
            if (activity.Kind != "interacted")
                Statuses[activity.AgentThreadId] = activity.Kind == "started" ? "running" : activity.Kind;
        }

        internal void RecordThreadStatus(string threadId, AppServerThreadStatus status)
        {
            if (Summaries.TryGetValue(threadId, out var summary)) summary.ThreadStatus = status;
        }

        internal void RecordCollaboration(AppServerCollaborationActivity collaboration, bool historical)
        {
            if (collaboration == null) return;
            if (collaboration.AgentsStates != null)
            {
                foreach (var pair in collaboration.AgentsStates)
                    if (pair.Value != null && !DeletedThreads.Contains(pair.Key) && (!historical || !Statuses.ContainsKey(pair.Key)))
                        Statuses[pair.Key] = pair.Value.Status;
            }
            if (string.IsNullOrWhiteSpace(collaboration.Prompt)) return;
            foreach (var receiver in collaboration.ReceiverThreadIds)
            {
                if (!string.IsNullOrWhiteSpace(receiver) && !DeletedThreads.Contains(receiver) && (!historical || !RecentWork.ContainsKey(receiver)))
                    RecentWork[receiver] = collaboration.Prompt;
            }
        }

        internal void Forget(string threadId)
        {
            Summaries.Remove(threadId);
            RecentWork.Remove(threadId);
            Statuses.Remove(threadId);
            PrimedParents.Remove(threadId);
        }

        /// <summary>A lost connection invalidates what it reported; the requests sent to agents stay known.</summary>
        internal void ResetConnection()
        {
            _eventVersions.Clear();
            Summaries.Clear();
            Statuses.Clear();
            PrimedParents.Clear();
            ListedIdleParentThreadId = null;
        }

        internal void Reset()
        {
            ResetConnection();
            DeletedThreads.Clear();
            RecentWork.Clear();
        }

        private static T Find<T>(Dictionary<string, T> values, string threadId) where T : class
        {
            return !string.IsNullOrWhiteSpace(threadId) && values.TryGetValue(threadId, out var value) ? value : null;
        }
    }
}
