using System.Collections.Generic;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    /// <summary>
    /// Rebuilds a conversation's activity list from the history events read with it. Nothing is stored:
    /// the list is filled at most once per run, with the history placed before any activity already shown.
    /// </summary>
    internal static class ActivityHistoryRestorer
    {
        internal const string RestoredNoticeKey = "history|restored";

        /// <summary>Restores the history's thread into its per-thread timeline, creating the timeline when absent.</summary>
        internal static bool TryRestore(IDictionary<string, ActivityTimelineState> timelines, AppServerThreadDetails details, AppConfigSnapshot config)
        {
            if (timelines == null || details == null || string.IsNullOrWhiteSpace(details.ThreadId))
            {
                return false;
            }

            ActivityTimelineState timeline;
            if (!timelines.TryGetValue(details.ThreadId, out timeline))
            {
                timeline = new ActivityTimelineState();
                timelines[details.ThreadId] = timeline;
            }

            return TryRestore(timeline, details.ActivityEvents, config);
        }

        internal static bool TryRestore(ActivityTimelineState timeline, IReadOnlyList<AppServerEventArgs> events, AppConfigSnapshot config)
        {
            if (timeline == null || timeline.HistoryRestoreAttempted)
            {
                return false;
            }

            timeline.HistoryRestoreAttempted = true;
            if (events == null || events.Count == 0)
            {
                return false;
            }

            // Replays the live path: timeline items first, then the finalized turn summary replaces the raw turn-end text.
            var restored = new ActivityTimelineState();
            var turnSummary = new TurnProgressSummaryState();
            foreach (var e in events)
            {
                restored.ApplyEvent(e, config);
                if (TurnProgressSummaryReducer.ApplyEvent(turnSummary, e) && turnSummary.IsFinalized)
                {
                    restored.UpsertTurnSummary(turnSummary.TurnId, TurnProgressSummaryReducer.BuildCurrentStepText(turnSummary));
                }
            }

            // Notices the server pushed while the history was read (thread status, protocol warnings) stay after it.
            timeline.PrependItems(restored);
            return restored.HasItems && timeline.PrependNotice(
                RestoredNoticeKey,
                UiLocalization.Text("MainForm.ActivityTimeline.RestoredFromHistory", "The activity below was restored from the conversation record"));
        }
    }
}
