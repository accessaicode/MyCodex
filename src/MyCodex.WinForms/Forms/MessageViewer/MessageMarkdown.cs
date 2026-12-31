using System;
using System.Linq;
using System.Text;
using Markdig;
using Markdig.Extensions.AutoLinks;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MyCodex.WinForms.Forms
{
    internal static class MessageMarkdown
    {
        private static readonly char[] LinkEnd = "，。；！？、）】》”’".ToCharArray();

        internal static MarkdownPipelineBuilder CreateBuilder()
        {
            var builder = new MarkdownPipelineBuilder();
            builder.BlockParsers.Replace<HeadingBlockParser>(new CompactHeadingParser());
            var links = new AutoLinkOptions();
            links.ValidPreviousCharacters += "：，。；！？、（【《“‘";
            return builder.DisableHtml().UsePipeTables().UseGridTables().UseAutoLinks(links)
                .UseTaskLists().UseCjkFriendlyEmphasis().UseEmphasisExtras();
        }

        internal static MarkdownDocument Parse(string text, MarkdownPipeline pipeline)
        {
            var document = Markdown.Parse(text, pipeline);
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
