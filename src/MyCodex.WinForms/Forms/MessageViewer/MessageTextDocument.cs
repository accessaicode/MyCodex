using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;
using Kind = MyCodex.Application.Services.MessageElementKind;

namespace MyCodex.WinForms.Forms
{
    // Offsets belong to the rendered LF text. Markdown source offsets don't survive prefixes or links.
    internal sealed class MessageTextDocument
    {
        private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
            .DisableHtml().UsePipeTables().UseGridTables().UseAutoLinks().UseTaskLists().UseEmphasisExtras().Build();

        private static readonly Regex Paths = new Regex(
            @"(?<![\w:/\\])(?:file:///|[a-z]:[\\/]|\.{1,2}[\\/]|/(?!/))[^\s<>""'“”‘’，。；！？、（）]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly StringBuilder _text = new StringBuilder();
        private readonly StringBuilder _plain = new StringBuilder();
        private readonly bool _commands;
        private int _codeCount;
        private int _listDepth;
        private int _inTable;
        private int _inLink;
        internal readonly List<MessageElement> Elements = new List<MessageElement>();
        internal readonly List<(int Start, int Length, FontStyle Style)> Styles =
            new List<(int, int, FontStyle)>();
        internal string Text { get; }
        internal string Source { get; }

        internal MessageTextDocument(string source, bool commands)
        {
            Source = source ?? string.Empty;
            _commands = commands && Source.IndexOf('\0') < 0;
            if (string.IsNullOrWhiteSpace(Source))
                Append(UiLocalization.Text("StructuredMessageViewerForm.Text.NoDisplayContent", "No displayable content in the current message."));
            else
                Children(Markdown.Parse(Source.Replace('\0', '\uFFFD'), Pipeline));
            Text = _text.ToString().TrimEnd('\n');
            Elements.RemoveAll(e => e.End <= e.Start || e.Start >= Text.Length);
        }

        private void Append(string text)
        {
            _text.Append(text);
            _plain.Append(text);
        }

        private void NewLine()
        {
            if (_text.Length > 0 && _text[_text.Length - 1] != '\n') Append("\n");
        }

        private MessageElement Mark(Kind kind, Action render, string value = null)
        {
            var e = new MessageElement { Kind = kind, Start = _text.Length };
            Elements.Add(e);
            int start = _plain.Length;
            render();
            e.End = _text.Length;
            while (e.End > e.Start && _text[e.End - 1] == '\n') --e.End;
            int count = _plain.Length - start;
            e.Value = value ?? _plain.ToString(start, count).TrimEnd('\n');
            var caption = _plain.ToString(start, Math.Min(count, 120));
            e.Caption = caption.Split('\n')[0].Trim();
            if (count > 120 && caption.IndexOf('\n') < 0) e.Caption += "…";
            return e;
        }

        private void Children(ContainerBlock parent)
        {
            bool first = true;
            foreach (var block in parent)
            {
                if (block is LinkReferenceDefinitionGroup) continue;
                if (!first)
                {
                    NewLine();
                    if (parent is MarkdownDocument || parent is QuoteBlock) Append("\n");
                }
                first = false;
                RenderBlock(block);
            }
        }

        private void RenderBlock(Block block)
        {
            if (block is HeadingBlock heading)
                Mark(Kind.Heading, () => Inlines(heading.Inline)).Level = heading.Level;
            else if (block is QuoteBlock quote)
            {
                Mark(Kind.Quote, () =>
                {
                    _text.Append(UiLocalization.Text("StructuredMessageViewerForm.Text.QuotePrefix", "Quote: "));
                    Children(quote);
                });
            }
            else if (block is CodeBlock code)
                Code(code);
            else if (block is ListBlock list)
                Mark(Kind.List, () => List(list));
            else if (block is Table table)
                Mark(Kind.Table, () => TableRows(table));
            else if (block is ThematicBreakBlock)
                Mark(Kind.Separator, () => Append("────────"), "---");
            else if (block is ContainerBlock group)
                Children(group);
            else if (block is LeafBlock leaf)
            {
                if (_inTable > 0) Inlines(leaf.Inline);
                else
                {
                    var paragraph = Mark(Kind.Paragraph, () => Inlines(leaf.Inline));
                    if (leaf.Inline?.FirstChild is LiteralInline literal && literal.NextSibling == null)
                        Command(paragraph);
                }
            }
        }

        private void List(ListBlock list)
        {
            _listDepth++;
            int.TryParse(list.OrderedStart, out int number);
            bool first = true;
            foreach (var child in list.OfType<ListItemBlock>())
            {
                if (!first) NewLine();
                first = false;
                var task = (child.FirstOrDefault() as ParagraphBlock)?.Inline?.FirstChild as TaskList;
                var item = Mark(task == null ? Kind.Item : Kind.Task, () =>
                {
                    Append(new string(' ', (_listDepth - 1) * 2));
                    if (task == null) Append(list.IsOrdered ? number + ". " : "• ");
                    Children(child);
                });
                item.IsChecked = task?.Checked == true;
                number++;
            }
            _listDepth--;
        }

        private void TableRows(Table table)
        {
            _inTable++;
            bool firstRow = true;
            foreach (var row in table.OfType<TableRow>())
            {
                if (!firstRow) NewLine();
                firstRow = false;
                bool firstCell = true;
                foreach (var cell in row.OfType<TableCell>())
                {
                    if (!firstCell) Append("\t");
                    firstCell = false;
                    Children(cell);
                }
            }
            _inTable--;
        }

        private void Code(CodeBlock code)
        {
            string language = (code as FencedCodeBlock)?.Info ?? string.Empty;
            string value = code.Lines.ToString().Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
            int number = ++_codeCount;
            var marker = Mark(Kind.InlineCode, () =>
            {
                _text.AppendFormat(UiLocalization.Text("StructuredMessageViewerForm.Text.CopyCodeBlockTemplate", "Copy Code Block {0}"), number).Append('\n');
                _text.Append(string.IsNullOrEmpty(language)
                    ? string.Format(UiLocalization.Text("StructuredMessageViewerForm.Text.CodeBlockTemplate", "Code Block {0}"), number)
                    : string.Format(UiLocalization.Text("StructuredMessageViewerForm.Text.CodeBlockLanguageTemplate", "Code Block {0} ({1})"), number, language));
            }, value);
            marker.Caption = null;
            _text.Append('\n');
            var element = Mark(Kind.Code, () => Append(value), value);
            element.Language = language;
            Command(element);
        }

        private void Command(MessageElement source)
        {
            if (_commands && MessageReference.IsCommand(source.Value, source.Language))
            {
                Elements.Add(new MessageElement
                {
                    Kind = Kind.Command, Start = source.Start, End = source.End,
                    Caption = source.Caption, Language = source.Language, Value = source.Value
                });
            }
        }

        private void Inlines(ContainerInline parent)
        {
            if (parent == null) return;
            foreach (var inline in parent)
            {
                if (inline is LinkInline link)
                    Link(link);
                else if (inline is AutolinkInline auto)
                {
                    var url = auto.IsEmail ? "mailto:" + auto.Url : auto.Url;
                    Mark(MessageReference.IsFile(url) ? Kind.File : Kind.Link, () => Append(auto.Url), url).IsLink = true;
                }
                else if (inline is LiteralInline literal)
                    Literal(literal.Content.ToString());
                else if (inline is TaskList task)
                    Append(task.Checked ? "[x] " : "[ ] ");
                else if (inline is CodeInline code)
                {
                    if (_inLink != 0)
                    {
                        Append(code.Content);
                        continue;
                    }
                    var kind = MessageReference.IsFile(code.Content) ? Kind.File : Kind.InlineCode;
                    var e = Mark(kind, () => Append(code.Content));
                    if (kind == Kind.InlineCode) Command(e);
                }
                else if (inline is LineBreakInline)
                    Append("\n");
                else if (inline is HtmlEntityInline entity)
                    Append(entity.Transcoded.ToString());
                else if (inline is EmphasisInline emphasis)
                {
                    int start = _text.Length;
                    Inlines(emphasis);
                    var style = emphasis.DelimiterChar == '~' ? FontStyle.Strikeout :
                        emphasis.DelimiterCount == 2 ? FontStyle.Bold : FontStyle.Italic;
                    Styles.Add((start, _text.Length - start, style));
                }
                else if (inline is ContainerInline nested)
                    Inlines(nested);
                else
                    Append(inline.ToString());
            }
        }

        private void Link(LinkInline link)
        {
            string url = link.Url ?? string.Empty;
            var kind = link.IsImage ? Kind.Image : MessageReference.IsFile(url, true) ? Kind.File : Kind.Link;
            var element = Mark(kind, () =>
            {
                int start = _text.Length;
                _inLink++;
                Inlines(link);
                _inLink--;
                if (_text.Length == start) Append(link.IsImage ? UiLocalization.Text("MessageText.Image", "Image") : url);
                if (!link.IsImage && !link.IsAutoLink)
                {
                    var suffix = string.Format(UiLocalization.Text("StructuredMessageViewerForm.Text.LinkSuffixTemplate", "{0} (Link)"), "");
                    _text.Append(suffix);
                }
            }, url);
            element.IsLink = !link.IsImage;
        }

        private void Literal(string value)
        {
            if (_inLink != 0)
            {
                Append(value);
                return;
            }
            int offset = 0;
            foreach (Match match in Paths.Matches(value))
            {
                Append(value.Substring(offset, match.Index - offset));
                string path = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ']', '}');
                if (path.EndsWith(")", StringComparison.Ordinal) && path.Count(c => c == ')') > path.Count(c => c == '('))
                    path = path.Substring(0, path.Length - 1);
                Mark(Kind.File, () => Append(path)).IsLink = path.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
                offset = match.Index + path.Length;
            }
            Append(value.Substring(offset));
        }
    }
}
