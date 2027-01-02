using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.Services
{
    public static class SessionTokenUsage
    {
        public static bool Apply(ChatSession session, AppServerThreadTokenUsageSnapshot usage, bool sameTurn)
        {
            if (session == null || usage == null) return false;

            var changed = false;
            var total = usage.Total;
            if (total != null)
            {
                changed = session.ThreadTokenUsageTotalTokens != total.TotalTokens ||
                    session.ThreadTokenUsageInputTokens != total.InputTokens ||
                    session.ThreadTokenUsageCachedInputTokens != total.CachedInputTokens ||
                    session.ThreadTokenUsageOutputTokens != total.OutputTokens ||
                    session.ThreadTokenUsageReasoningOutputTokens != total.ReasoningOutputTokens;
                session.ThreadTokenUsageTotalTokens = total.TotalTokens;
                session.ThreadTokenUsageInputTokens = total.InputTokens;
                session.ThreadTokenUsageCachedInputTokens = total.CachedInputTokens;
                session.ThreadTokenUsageOutputTokens = total.OutputTokens;
                session.ThreadTokenUsageReasoningOutputTokens = total.ReasoningOutputTokens;
            }

            // Last usage and the model window can arrive separately. Combine only within one turn.
            if (!usage.HasContextUsage) return changed;
            changed |= session.AwaitingTurnTokenUsage;
            session.AwaitingTurnTokenUsage = false;
            if (!sameTurn || usage.ModelContextWindow > 0)
            {
                changed |= session.ThreadTokenUsageModelContextWindow != usage.ModelContextWindow;
                session.ThreadTokenUsageModelContextWindow = usage.ModelContextWindow;
            }
            var last = usage.Last;
            if (!sameTurn || last != null)
            {
                changed |= session.ThreadTokenUsageLastTotalTokens != last?.TotalTokens ||
                    session.ThreadTokenUsageLastInputTokens != last?.InputTokens ||
                    session.ThreadTokenUsageLastCachedInputTokens != last?.CachedInputTokens ||
                    session.ThreadTokenUsageLastOutputTokens != last?.OutputTokens ||
                    session.ThreadTokenUsageLastReasoningOutputTokens != last?.ReasoningOutputTokens;
                session.ThreadTokenUsageLastTotalTokens = last?.TotalTokens;
                session.ThreadTokenUsageLastInputTokens = last?.InputTokens;
                session.ThreadTokenUsageLastCachedInputTokens = last?.CachedInputTokens;
                session.ThreadTokenUsageLastOutputTokens = last?.OutputTokens;
                session.ThreadTokenUsageLastReasoningOutputTokens = last?.ReasoningOutputTokens;
            }
            return changed;
        }
    }
}
