using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class SessionDeletionBatch
    {
        private readonly IAppServerClient _appServerClient;
        internal HashSet<string> Pending { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal SessionDeletionBatch(IAppServerClient client, bool isSubAgentDeletion)
        {
            _appServerClient = client;
            IsSubAgentDeletion = isSubAgentDeletion;
        }

        internal bool IsSubAgentDeletion { get; }
        internal bool NeedsRefresh { get; set; }
        internal AppServerProtocolCapabilities Capabilities { get; set; }
        internal HashSet<string> Confirmed { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal static bool Confirm(Form owner, SessionPermanentDeletionPlan plan, IReadOnlyList<ChatSession> files)
        {
            var names = plan.Threads.Select(thread => (thread.Title ?? thread.AgentNickname ?? thread.ThreadId) + " [" + thread.ThreadId + "]")
                .Concat(files.Select(session => session.Title + " [" + session.SessionPath + "]"));
            var confirmation = string.Format(UiLocalization.Text("PermanentDeletion.Confirm.Template",
                "Permanently delete these {0} threads/files, including all spawned descendants? This cannot be undone.{1}{1}{2}"),
                plan.Threads.Count + files.Count, Environment.NewLine, string.Join(Environment.NewLine, names));
            return FormInteractionConventions.ConfirmPermanentDeletion(owner, confirmation);
        }

        internal async Task<SessionPermanentDeletionPlan> ResolveAsync(List<ChatSession> sessions, Func<bool> isCurrent, bool verifying)
        {
            var watch = Stopwatch.StartNew();
            var client = _appServerClient as IAppServerSubAgentClient;
            var summaries = new List<AppServerThreadSummary>();
            var missing = new HashSet<string>(StringComparer.Ordinal);
            var catalog = _appServerClient as IAppServerLocalThreadCatalogClient;
            var targets = sessions.Where(session => !string.IsNullOrWhiteSpace(session.ThreadId)).ToList();
            foreach (var session in targets)
            {
                if (!isCurrent()) throw new OperationCanceledException();
                if (client == null || Capabilities?.SupportsSubagentThreadFilters != true)
                    throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The complete deletion scope is unavailable. Nothing was deleted."));
                var descendants = await client.ListSubAgentThreadsAsync(session.ThreadId, CancellationToken.None, true);
                if (!isCurrent()) throw new OperationCanceledException();
                var root = await SessionPermanentDeletionPlanner.ReadDeletionRootAsync(session, descendants,
                    IsSubAgentDeletion ? client.ReadSubAgentForDeletionAsync : _appServerClient.ReadThreadAsync,
                    catalog == null ? (Func<string, string, Task<bool>>)null : catalog.ConfirmThreadMissingAsync);
                if (!isCurrent()) throw new OperationCanceledException();
                if (root == null)
                {
                    missing.Add(session.ThreadId);
                    root = new AppServerThreadDetails { ThreadId = session.ThreadId, Title = session.Title,
                        ThreadStatus = new AppServerThreadStatus { Type = "notLoaded" } };
                }
                else if (IsSubAgentDeletion && (string.IsNullOrWhiteSpace(root.ParentThreadId) ||
                    !string.Equals(root.ParentThreadId, session.ParentThreadId, StringComparison.Ordinal)))
                    throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeChanged", "The deletion scope changed. Review it again before deleting."));
                if (!string.Equals(root.ThreadId, session.ThreadId, StringComparison.Ordinal))
                    throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The complete deletion scope is unavailable. Nothing was deleted."));
                try { SessionPermanentDeletionPlanner.EnsureCompleteDescendants(root, descendants); }
                catch (InvalidOperationException)
                {
                    throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The complete deletion scope is unavailable. Nothing was deleted."));
                }
                summaries.AddRange(descendants);
                summaries.Add(root);
            }
            try
            {
                var plan = SessionPermanentDeletionPlanner.Build(targets, summaries);
                plan.MissingThreadIds.UnionWith(missing);
                Trace.TraceInformation("[SessionDeletionTiming] Phase={0}; Count={1}; ElapsedMs={2}",
                    verifying ? "verify" : "prepare", plan.Threads.Count, watch.ElapsedMilliseconds);
                return plan;
            }
            catch (InvalidOperationException)
            {
                throw new InvalidOperationException(UiLocalization.Text("PermanentDeletion.ScopeUnavailable", "The complete deletion scope is unavailable or contains active/unknown threads. Nothing was deleted."));
            }
        }

        internal async Task DeleteThreadAsync(string threadId)
        {
            var watch = Stopwatch.StartNew();
            try { await _appServerClient.DeleteThreadAsync(threadId).ConfigureAwait(false); }
            finally
            {
                Trace.TraceInformation("[SessionDeletionTiming] Phase=thread-delete; ElapsedMs={0}", watch.ElapsedMilliseconds);
            }
        }
    }
}
