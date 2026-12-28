using System;
using System.Linq;
using MyCodex.WinForms.Controls;

namespace MyCodex.WinForms.Forms
{
    internal static class ChatHistorySpeechFormatter
    {
        internal static string BuildSpeechText(ChatHistoryItem item)
        {
            var text = GetReadableSourceText(item);
            return ChatMessageTextSanitizer.ShouldSanitizeSender(item?.Sender)
                ? text
                : text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }

        internal static string[] BuildReadableLines(ChatHistoryItem item)
        {
            return GetReadableSourceText(item)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.TrimEnd())
                .ToArray();
        }

        private static string GetReadableSourceText(ChatHistoryItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            // AccessibleText already has Markdown removed. A second pass can strip literal code.
            if (!string.IsNullOrWhiteSpace(item.AccessibleText))
            {
                return item.AccessibleText;
            }

            var text = string.IsNullOrWhiteSpace(item.FullText) ? item.DisplayText : item.FullText;
            return ChatMessageTextSanitizer.ShouldSanitizeSender(item.Sender)
                ? ChatMessageTextSanitizer.SanitizeForReadableText(text)
                : text ?? string.Empty;
        }
    }
}
