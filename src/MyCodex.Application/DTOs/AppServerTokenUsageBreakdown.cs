namespace MyCodex.Application.DTOs
{
    public sealed class AppServerTokenUsageBreakdown
    {
        public long TotalTokens { get; set; }

        public long InputTokens { get; set; }

        public long CachedInputTokens { get; set; }

        public long OutputTokens { get; set; }

        public long ReasoningOutputTokens { get; set; }
    }

    public sealed class AppServerThreadTokenUsageSnapshot
    {
        // An omitted breakdown is different from an explicit measurement of zero.
        public bool HasContextUsage => Last != null || ModelContextWindow > 0;

        public AppServerTokenUsageBreakdown Total { get; set; }

        public AppServerTokenUsageBreakdown Last { get; set; }

        public long? ModelContextWindow { get; set; }
    }
}
