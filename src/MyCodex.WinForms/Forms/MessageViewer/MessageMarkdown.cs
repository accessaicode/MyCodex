using System;
using System.Linq;
using System.Text;
using Markdig;
using Markdig.Extensions.AutoLinks;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MyCodex.WinForms.Forms
{
    internal static class MessageMarkdown
    {
        private static readonly char[] LinkEnd = "，。；！？、）】》”’".ToCharArray();

        internal static MarkdownPipelineBuilder CreateReadingBuilder()
        {
            var builder = new MarkdownPipelineBuilder();
            builder.InlineParsers.InsertBefore<EscapeInlineParser>(new ProgrammingSyntaxParser());
            return builder.DisableHtml().UsePipeTables().UseCjkFriendlyEmphasis();
        }

        internal static MarkdownPipelineBuilder CreateBuilder()
        {
            var builder = CreateReadingBuilder();
            builder.BlockParsers.Replace<HeadingBlockParser>(new CompactHeadingParser());
            var links = new AutoLinkOptions();
            links.ValidPreviousCharacters += "：，。；！？、（【《“‘";
            return builder.UseGridTables().UseAutoLinks(links).UseTaskLists().UseEmphasisExtras();
        }

        internal static MarkdownDocument Parse(string text, MarkdownPipeline pipeline)
        {
            MarkdownDocument document;
            try
            {
                document = ParseWithLogEntries(text, pipeline);
            }
            catch (ArgumentException)
            {
                // Markdig rejects excessive nesting. Keep the reply available as literal text.
                var paragraph = new ParagraphBlock { Inline = new ContainerInline() };
                paragraph.Inline.AppendChild(new LiteralInline(text));
                return new MarkdownDocument { paragraph };
            }

            foreach (var table in document.Descendants<Table>())
            {
                foreach (var code in table.Descendants<CodeInline>())
                    code.Content = code.Content.Replace(@"\|", "|");
            }
            foreach (var inline in document.Descendants().OfType<Inline>().ToArray())
            {
                if (inline.Parent == null) continue;
                if (inline is LinkInline link && link.IsAutoLink && link.FirstChild is LiteralInline label)
                {
                    var caption = label.Content.ToString();
                    int end = caption.IndexOfAny(LinkEnd);
                    if (end <= 0 || link.Url == null || !link.Url.EndsWith(caption.Substring(end), StringComparison.Ordinal)) continue;
                    link.InsertAfter(new LiteralInline(caption.Substring(end)));
                    label.Content = new StringSlice(caption.Substring(0, end));
                    link.Url = link.Url.Substring(0, link.Url.Length - caption.Length + end);
                }
                // Unmatched emphasis delimiters can split a filename containing underscores.
                else if (inline is LiteralInline literal && literal.NextSibling is LiteralInline && !inline.ContainsParentOfType<LinkInline>())
                {
                    var merged = new StringBuilder(literal.Content.ToString());
                    while (literal.NextSibling is LiteralInline next)
                    {
                        merged.Append(next.Content.ToString());
                        next.Remove();
                    }
                    literal.Content = new StringSlice(merged.ToString());
                }
            }
            return document;
        }

        // Markdig hides "[error]: message" as a link definition, even if nothing refers to it.
        private static MarkdownDocument ParseWithLogEntries(string text, MarkdownPipeline pipeline)
        {
            var document = Markdown.Parse(text, pipeline);
            var definitions = document.GetLinkReferenceDefinitions(false);
            if (definitions == null || definitions.Count == 0) return document;

            var unused = definitions.OfType<LinkReferenceDefinition>()
                .Where(d => d.GetType() == typeof(LinkReferenceDefinition))
                .Except(document.Descendants<LinkInline>().Select(link => link.Reference));
            var escaped = new StringBuilder();
            int offset = 0;
            foreach (var definition in unused.OrderBy(d => d.Span.Start))
            {
                int start = definition.Span.Start;
                if (start < offset || start >= text.Length || text[start] != '[') continue;
                escaped.Append(text, offset, start - offset).Append(@"\[");
                offset = start + 1;
            }
            if (offset == 0) return document;
            return Markdown.Parse(escaped.Append(text, offset, text.Length - offset).ToString(), pipeline);
        }

        private sealed class ProgrammingSyntaxParser : InlineParser
        {
            public ProgrammingSyntaxParser()
            {
                OpeningCharacters = new[] { '*', '_', '\\' };
            }

            public override bool Match(InlineProcessor processor, ref StringSlice slice)
            {
                char before = slice.PeekCharExtra(-1);
                if (slice.CurrentChar == '\\')
                {
                    // A Windows wildcard such as C:\src\*.cs is not a Markdown escape.
                    if (!IsPathSeparator(slice)) return false;
                    int start = processor.GetSourcePosition(slice.Start);
                    processor.Inline = new LiteralInline(@"\") { Span = new SourceSpan(start, start) };
                    slice.Start++;
                    return true;
                }

                if (!processor.Parsers.Find<EmphasisInlineParser>().Match(processor, ref slice)) return false;
                if (!(processor.Inline is EmphasisDelimiterInline marker)) return true;

                char after = slice.CurrentChar;
                bool single = marker.DelimiterCount == 1;
                bool doubleStar = marker.DelimiterChar == '*' && marker.DelimiterCount == 2;
                bool path = before == '\\' || after == '\\' || (doubleStar
                    ? after == '/' && (before == '/' || (slice.PeekChar() == '*' && slice.PeekChar(2) != '*'))
                    : before == '/' || after == '/' || (after == '.' && char.IsLetterOrDigit(slice.PeekChar())));
                if (path || (single && char.IsLetterOrDigit(before) && char.IsLetterOrDigit(after)) ||
                    (marker.DelimiterCount == 2 && IsCodeToken(doubleStar, before, slice)))
                {
                    processor.Inline = marker.AsLiteralInline();
                }
                else if (doubleStar &&
                    (IsAsciiWord(before) || before == ')' || before == ']') && (IsAsciiWord(after) || after == '('))
                {
                    // Between operands ** cannot start emphasis, but may close it in **Bold**text.
                    if (char.IsLetter(before) && !char.IsDigit(after) && (marker.Type & DelimiterType.Close) != 0)
                        marker.Type = DelimiterType.Close;
                    else
                        processor.Inline = marker.AsLiteralInline();
                }
                return true;
            }

            private static bool IsCodeToken(bool doubleStar, char before, StringSlice rest)
            {
                if (!doubleStar)
                {
                    rest.TrimStart();
                    return "()'\"=".IndexOf(rest.CurrentChar) >= 0;
                }

                // Argument unpacking in f(**kwargs) must not pair up with a later power operator.
                if (before != '(' && before != '{' && before != ',') return false;
                while (char.IsLetterOrDigit(rest.CurrentChar) || rest.CurrentChar == '_') rest.SkipChar();
                return rest.CurrentChar == ')' || rest.CurrentChar == '}' || rest.CurrentChar == ',';
            }

            private static bool IsPathSeparator(StringSlice slice)
            {
                char next = slice.PeekChar();
                if (next == '\\')
                    return char.IsLetterOrDigit(slice.PeekChar(2)) ||
                        ((slice.PeekChar(2) == '?' || slice.PeekChar(2) == '.') && slice.PeekChar(3) == '\\');
                if ((next == '?' || next == '.') && slice.PeekCharExtra(-1) == '\\' && slice.PeekChar(2) == '\\') return true;
                if (!char.IsPunctuation(next) && !char.IsSymbol(next)) return false;
                char before = slice.PeekCharExtra(-1);
                if (before == ':' || before == '.' || before == '~' || before == '%') return true;
                if (char.IsWhiteSpace(before) || slice.Start == 0) return false;
                if (next == '.' && char.IsLetterOrDigit(slice.PeekChar(2))) return true;
                if (next == '*' && (slice.PeekChar(2) == '.' || slice.PeekChar(2) == '*')) return true;
                // The preceding folder can contain spaces, as in C:\Program Files\_internal.
                int index = slice.Start - 1;
                while (index >= 0 && slice.Text[index] != '\\' && slice.Text[index] != '\n') index--;
                if (index < 0 || slice.Text[index] != '\\') return false;
                char first = slice.Text[index + 1];
                return char.IsLetterOrDigit(first) || (index > 0 && !char.IsWhiteSpace(slice.Text[index - 1]) &&
                    (first == '.' || first == '_'));
            }

            private static bool IsAsciiWord(char value)
            {
                return value <= 127 && char.IsLetterOrDigit(value);
            }
        }

        // Let Markdig handle fences, indentation and nested containers before accepting "##标题".
        private sealed class CompactHeadingParser : HeadingBlockParser
        {
            public override BlockState TryOpen(BlockProcessor processor)
            {
                int level = 1;
                while (level <= 6 && processor.Line.PeekChar(level) == '#') level++;
                char first = processor.Line.PeekChar(level);
                if (processor.IsCodeIndent || level > 6 || !(char.IsLetter(first) || first > 127 || first == '(' || first == '['))
                    return base.TryOpen(processor);

                processor.NewBlocks.Push(new HeadingBlock(this)
                {
                    Column = processor.Column, Level = level, HeaderChar = '#',
                    Span = new SourceSpan(processor.Start, processor.Line.End)
                });
                for (int i = 0; i < level; i++) processor.NextChar();
                return BlockState.Break;
            }
        }
    }
}
