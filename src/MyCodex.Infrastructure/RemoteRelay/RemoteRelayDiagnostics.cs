namespace MyCodex.Infrastructure.RemoteRelay
{
    internal static class RemoteRelayDiagnostics
    {
        internal static string ShortId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "-";
            }

            var normalized = value.Trim();
            return normalized.Length <= 10 ? normalized : normalized.Substring(0, 10);
        }
    }
}
