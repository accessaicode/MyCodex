using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MyCodex.WinForms.Forms
{
    internal static class ChatMessageTextSanitizer
    {
        private static readonly MarkdownPipeline Pipeline = MessageMarkdown.CreateReadingBuilder().Build();
        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex TableSeparatorRegex = new Regex(@"^\|? *(?::-+:?|-+:|-{3,}) *(?:\| *(?::-+:?|-+:|-{3,}) *)*\|?$", RegexOptions.Compiled);

        internal static bool ShouldSanitizeSender(string sender)
        {
            return string.Equals(sender, "codex", StringComparison.OrdinalIgnoreCase);
        }

        internal static string SanitizeForDisplay(string text)
        {
            return SanitizeForDisplay(text, out _);
        }

        internal static string SanitizeForDisplay(string text, out string readableText)
        {
            readableText = SanitizeForReadableText(text);
            return CollapseWhitespace(readableText);
        }

        internal static string SanitizeForReadableText(string text)
        {
            return string.Join(Environment.NewLine, SanitizeForReadableLines(text));
        }

        internal static string[] SanitizeForReadableLines(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            var document = MessageMarkdown.Parse(text, Pipeline);
            var result = new List<string>();
            using (var writer = new StringWriter())
            {
                var renderer = new HtmlRenderer(writer) { EnableHtmlForInline = false, EnableHtmlEscape = false };
                string ReadInline(LeafBlock leaf)
                {
                    // Clean prose only. Spaces and symbols inside code can change the command.
                    foreach (var literal in leaf.Inline.Descendants<LiteralInline>())
                        literal.Content = new StringSlice(RemoveEmoji(literal.Content.ToString()));
                    foreach (var auto in leaf.Inline.Descendants<AutolinkInline>().ToArray())
                        auto.ReplaceBy(new LiteralInline(auto.Url));
                    foreach (var link in leaf.Inline.Descendants<LinkInline>())
                    {
                        if (string.IsNullOrWhiteSpace(link.Url)) continue;
                        writer.GetStringBuilder().Clear();
                        renderer.WriteChildren(link);
                        if (string.IsNullOrWhiteSpace(writer.ToString())) link.AppendChild(new LiteralInline(link.Url));
                    }
                    writer.GetStringBuilder().Clear();
                    renderer.WriteChildren(leaf.Inline);
                    return writer.ToString().Trim();
                }

                foreach (var block in document.Descendants<Block>())
                {
                    if (block is CodeBlock code)
                    {
                        var indent = code is FencedCodeBlock ? string.Empty : "    ";
                        foreach (var line in code.Lines.ToString().Split('\n'))
                        {
                            result.Add(indent + line.TrimEnd('\r'));
                        }
                    }
                    else if (block is TableRow row)
                    {
                        result.Add(string.Join("，", row.Descendants<LeafBlock>().Select(ReadInline)));
                    }
                    else if (block is LeafBlock leaf && leaf.Inline != null && !(leaf.Parent is TableCell))
                    {
                        bool hasCode = leaf.Inline.Descendants<CodeInline>().Any();
                        foreach (var line in ReadInline(leaf).Split('\n'))
                        {
                            var value = hasCode ? line.Trim() : CollapseWhitespace(line);
                            if (value.Length == 0) continue;
                            if (!hasCode && value.Contains("|") && TableSeparatorRegex.IsMatch(value)) continue;
                            result.Add(value);
                        }
                    }
                }
            }

            return result.Any(line => !string.IsNullOrWhiteSpace(line))
                ? result.ToArray()
                : text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        private static string CollapseWhitespace(string text)
        {
            return WhitespaceRegex.Replace(text ?? string.Empty, " ").Trim();
        }

        private static string RemoveEmoji(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            for (var index = 0; index < text.Length; index++)
            {
                var current = text[index];
                int codePoint;
                if (char.IsHighSurrogate(current))
                {
                    if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]))
                    {
                        continue;
                    }

                    codePoint = char.ConvertToUtf32(current, text[index + 1]);
                    index++;
                }
                else if (char.IsLowSurrogate(current))
                {
                    continue;
                }
                else
                {
                    codePoint = current;
                }

                if (IsEmojiCodePoint(codePoint))
                {
                    continue;
                }

                builder.Append(char.ConvertFromUtf32(codePoint));
            }

            return builder.ToString();
        }

        private static bool IsEmojiCodePoint(int codePoint)
        {
            return codePoint == 0x200D ||
                   codePoint == 0x20E3 ||
                   (codePoint >= 0xFE00 && codePoint <= 0xFE0F) ||
                   (codePoint >= 0x1F000 && codePoint <= 0x1FAFF) ||
                   (codePoint >= 0x2600 && codePoint <= 0x27BF);
        }
    }
}
