using System;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.Services
{
    public static class LocalSubAgentThreadSyncPlanner
    {
        public static List<AppServerThreadSummary> FilterCurrentParentSubAgents(
            IEnumerable<AppServerThreadSummary> threads,
            string parentThreadId,
            ISet<string> ignoredThreadIds)
        {
            if (threads == null || string.IsNullOrWhiteSpace(parentThreadId)) return new List<AppServerThreadSummary>();
            var indexed = threads.Where(thread => IsUserSubAgent(thread) && !string.IsNullOrWhiteSpace(thread.ThreadId) &&
                    (ignoredThreadIds == null || !ignoredThreadIds.Contains(thread.ThreadId)))
                .GroupBy(thread => thread.ThreadId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(thread => thread.UpdatedAt).First(), StringComparer.OrdinalIgnoreCase);
            return SessionDescendantCollector.Collect(new ChatSession { ThreadId = parentThreadId },
                    indexed.Values.Select(thread => new ChatSession { ThreadId = thread.ThreadId, ParentThreadId = thread.ParentThreadId }))
                .Skip(1).Select(session => indexed[session.ThreadId]).ToList();
        }

        /// <summary>
        /// Only agents a thread spawned count. Review, compaction, memory consolidation and guardian reviewers
        /// ("other" kinds, thread source guardian_review) are internal; a thread with no recorded kind is an older spawn.
        /// </summary>
        public static bool IsUserSubAgent(AppServerThreadSummary thread)
        {
            return thread != null &&
                (string.IsNullOrWhiteSpace(thread.SubAgentSourceKind) ||
                 string.Equals(thread.SubAgentSourceKind, "thread_spawn", StringComparison.OrdinalIgnoreCase)) &&
                !string.Equals(thread.ThreadSource, "guardian_review", StringComparison.OrdinalIgnoreCase);
        }
    }
}
