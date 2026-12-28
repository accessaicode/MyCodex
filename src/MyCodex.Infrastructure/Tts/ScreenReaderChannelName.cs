namespace MyCodex.Infrastructure.Tts
{
    internal static class ScreenReaderChannelName
    {
        internal static string Normalize(string channelName)
        {
            if (string.IsNullOrWhiteSpace(channelName))
            {
                return null;
            }

            return channelName
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();
        }
    }
}
