using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.AutoLinks;
using Markdig.Extensions.TaskLists;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal static class MessageMarkdownHtmlRenderer
    {
        private static readonly MarkdownPipeline MarkdownPipeline = CreatePipeline();
        private static readonly char[] LinkEnd = "，。；！？、）】》”’".ToCharArray();

        private static readonly Regex RenderedCodeBlockRegex = new Regex(
            @"<pre><code(?<attributes>[^>]*)>(?<code>[\s\S]*?)</code></pre>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LanguageClassRegex = new Regex(
            @"\bclass\s*=\s*""[^""]*\blanguage-(?<language>[^""\s]+)[^""]*""",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex TableHeaderCellRegex = new Regex(
            @"<th(?=\s|>)(?<attributes>[^>]*)>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string RenderDocument(string markdown, out IReadOnlyList<string> files)
        {
            var targets = new List<string>();
            files = targets;
            var scriptNonce = Guid.NewGuid().ToString("N");
            var builder = new StringBuilder();
            builder.AppendLine("<!doctype html>");
            builder.AppendLine("<html lang=\"\">");
            builder.AppendLine("<head>");
            builder.AppendLine("<meta charset=\"utf-8\">");
            // Message text is untrusted: a remote image would leak data in its URL as soon as the viewer opens,
            // and Markdig keeps javascript: links. Only the viewer's own script may run.
            builder.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:; script-src 'nonce-");
            builder.Append(scriptNonce);
            builder.AppendLine("'; base-uri 'none'; form-action 'none'\">");
            builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            builder.AppendLine("<title>&#8203;</title>");
            builder.AppendLine("<style>");
            builder.Append(BuildStyle());
            builder.AppendLine("</style>");
            builder.AppendLine("</head>");
            builder.AppendLine("<body>");
            builder.AppendLine("<div id=\"content\" tabindex=\"-1\">");
            builder.Append(RenderBody(markdown, targets));
            builder.AppendLine("</div>");
            builder.Append("<script nonce=\"");
            builder.Append(scriptNonce);
            builder.AppendLine("\">");
            builder.Append(BuildScript());
            builder.AppendLine("</script>");
            builder.AppendLine("</body>");
            builder.AppendLine("</html>");
            return builder.ToString();
        }

        private static MarkdownPipeline CreatePipeline()
        {
            var builder = new MarkdownPipelineBuilder();
            builder.BlockParsers.Replace<HeadingBlockParser>(new CompactHeadingParser());
            var links = new AutoLinkOptions();
            links.ValidPreviousCharacters += "：，。；！？、（【《“‘";
            return builder.DisableHtml()
                .UsePipeTables().UseGridTables().UseAutoLinks(links).UseTaskLists()
                .UseCjkFriendlyEmphasis().UseEmphasisExtras().UseFootnotes()
                .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
                .UseSoftlineBreakAsHardlineBreak().Build();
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

        private static string RenderBody(string markdown, List<string> files)
        {
            if (string.IsNullOrWhiteSpace(markdown))
                return "<p>" + HtmlEncode(UiLocalization.Text("StructuredMessageViewerForm.Text.NoDisplayContent",
                    "No displayable content in the current message.")) + "</p>" + Environment.NewLine;

            var document = Markdown.Parse(Normalize(markdown), MarkdownPipeline);
            // Keep heading IDs distinct from the viewer's focus target and generated footnotes.
            foreach (var heading in document.Descendants<HeadingBlock>())
                heading.GetAttributes().Id = "md-" + heading.GetAttributes().Id;

            int image = 0;
            // Path recognition can split a literal or wrap an inline code span in a link.
            foreach (var inline in document.Descendants().OfType<Inline>().ToArray())
            {
                if (inline.Parent == null) continue;
                if (inline is TaskList task)
                {
                    var name = PlainText(task.Parent);
                    if (name.Length > 0) task.GetAttributes().AddProperty("aria-label", name);
                }
                else if (inline is LinkInline link && link.IsImage)
                {
                    image++;
                    if (PlainText(link).Length == 0)
                        link.AppendChild(new LiteralInline(string.IsNullOrWhiteSpace(link.Title)
                            ? UiLocalization.Text("MessageText.Image", "Image") + " " + image : link.Title));
                }
                else if (inline is LinkInline anchor)
                    PrepareLink(anchor, files);
                else if (inline.ContainsParentOfType<LinkInline>())
                    continue;
                else if (inline is AutolinkInline auto && !auto.IsEmail)
                {
                    if (IsFileLink(auto.Url, false))
                        auto.ReplaceBy(FileLink(auto.Url, files));
                    else if (!IsExternalLink(auto.Url))
                        auto.ReplaceBy(new LiteralInline(auto.Url));
                }
                else if (inline is CodeInline code && IsFileLink(code.Content, false))
                    code.ReplaceBy(FileLink(code.Content, files, true));
                else if (inline is LiteralInline literal)
                    LinkPaths(literal, files);
            }
            return NormalizeRenderedHtml(document.ToHtml(MarkdownPipeline));
        }

        private static string PlainText(ContainerInline parent)
        {
            using (var writer = new StringWriter())
            {
                var renderer = new HtmlRenderer(writer) { EnableHtmlForInline = false, EnableHtmlEscape = false };
                renderer.WriteChildren(parent);
                return writer.ToString().Trim();
            }
        }

        private static bool IsExternalLink(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && ExternalUrlLauncher.IsMessageLink(uri);
        }

        private static bool IsFileLink(string url, bool explicitLink)
        {
            if (!MessageReference.IsFile(url, explicitLink) || url.StartsWith("//", StringComparison.Ordinal) ||
                url.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                return MessageReference.ParseLocalFileUri(url) != null;
            // A bare slash command such as /help is not a file reference.
            return explicitLink || url[0] != '/' || url.IndexOf('/', 1) >= 0 || url.Contains(".");
        }

        private static void PrepareLink(LinkInline link, List<string> files)
        {
            var url = link.Url ?? string.Empty;
            if (link.IsAutoLink && link.FirstChild is LiteralInline label)
            {
                var text = label.Content.ToString();
                int end = text.IndexOfAny(LinkEnd);
                if (end > 0 && url.EndsWith(text.Substring(end), StringComparison.Ordinal))
                {
                    link.InsertAfter(new LiteralInline(text.Substring(end)));
                    label.Content = new StringSlice(text.Substring(0, end));
                    link.Url = url = url.Substring(0, url.Length - text.Length + end);
                }
            }
            if (url.StartsWith("#", StringComparison.Ordinal))
                link.Url = "#md-" + url.Substring(1);
            else if (IsFileLink(url, true))
                RegisterFile(link, files);
            else if (!IsExternalLink(url))
            {
                link.ReplaceBy(new ContainerInline(), true);
                return;
            }

            if (link.FirstChild == null || (link.FirstChild is LiteralInline only && only.NextSibling == null &&
                string.IsNullOrWhiteSpace(only.ToString())))
                link.AppendChild(new LiteralInline(string.IsNullOrWhiteSpace(link.Title) ? url : link.Title));
        }

        private static void LinkPaths(LiteralInline literal, List<string> files)
        {
            // Unmatched emphasis delimiters can split a filename containing underscores.
            if (literal.NextSibling is LiteralInline)
            {
                var merged = new StringBuilder(literal.Content.ToString());
                while (literal.NextSibling is LiteralInline next)
                {
                    merged.Append(next.Content.ToString());
                    next.Remove();
                }
                literal.Content = new StringSlice(merged.ToString());
            }
            string text = literal.Content.ToString();
            int offset = 0;
            foreach (var (start, path) in MessageReference.FindPaths(text))
            {
                if (!IsFileLink(path, false)) continue;
                if (start > offset) literal.InsertBefore(new LiteralInline(text.Substring(offset, start - offset)));
                literal.InsertBefore(FileLink(path, files));
                offset = start + path.Length;
            }
            if (offset > 0)
            {
                if (offset < text.Length) literal.InsertBefore(new LiteralInline(text.Substring(offset)));
                literal.Remove();
            }
        }

        private static LinkInline FileLink(string path, List<string> files, bool code = false)
        {
            var link = new LinkInline { Url = path };
            link.AppendChild(code ? new CodeInline(path) : new LiteralInline(path));
            RegisterFile(link, files);
            return link;
        }

        private static void RegisterFile(LinkInline link, List<string> files)
        {
            link.GetAttributes().AddProperty("data-file", files.Count.ToString(CultureInfo.InvariantCulture));
            files.Add(link.Url);
        }

        private static void AppendCodeBlockLines(StringBuilder builder, string codeText)
        {
            var lines = Normalize(codeText).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append("<br>");
                }

                builder.Append(HtmlEncode(lines[i] ?? string.Empty));
            }
        }

        private static string NormalizeRenderedHtml(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            var normalized = html
                .Replace("<br />\r\n", "<br>")
                .Replace("<br />\n", "<br>")
                .Replace("<br />", "<br>")
                .Replace("<hr />", "<hr>");
            normalized = Regex.Replace(normalized, @"href=""#(?<kind>fn|fnref):(?<number>\d+)""", match =>
            {
                var label = match.Groups["kind"].Value == "fn"
                    ? UiLocalization.Text("WebMessageViewerForm.Footnote", "Footnote {0}")
                    : UiLocalization.Text("WebMessageViewerForm.FootnoteBack", "Return to reference {0}");
                return match.Value + " aria-label=\"" + HtmlAttributeEncode(string.Format(label, match.Groups["number"].Value)) + "\"";
            });
            normalized = AddTableHeaderScopes(normalized);
            normalized = AddCodeCopyButtons(normalized);
            return normalized;
        }

        private static string AddTableHeaderScopes(string html)
        {
            return TableHeaderCellRegex.Replace(html, match =>
            {
                var attributes = match.Groups["attributes"].Value ?? string.Empty;
                return attributes.IndexOf("scope=", StringComparison.OrdinalIgnoreCase) >= 0
                    ? match.Value
                    : "<th scope=\"col\"" + attributes + ">";
            });
        }

        private static string AddCodeCopyButtons(string html)
        {
            int number = 0;
            return RenderedCodeBlockRegex.Replace(html, match =>
            {
                var attributes = match.Groups["attributes"].Value ?? string.Empty;
                var codeHtml = match.Groups["code"].Value ?? string.Empty;
                var codeText = WebUtility.HtmlDecode(codeHtml).TrimEnd('\r', '\n');
                var language = ExtractLanguage(attributes);
                var builder = new StringBuilder();
                builder.Append("<button type=\"button\" class=\"copy-code-button\" data-code=\"");
                var label = string.Format(UiLocalization.Text("StructuredMessageViewerForm.Text.CopyCodeBlockTemplate",
                    "Copy Code Block {0}"), ++number);
                if (!string.IsNullOrEmpty(language)) label += " (" + language + ")";
                builder.Append(HtmlAttributeEncode(codeText));
                builder.Append("\" aria-label=\"");
                builder.Append(HtmlAttributeEncode(label));
                builder.Append("\">");
                builder.Append(HtmlEncode(UiLocalization.Text("WebMessageViewerForm.Button.CopyCode", "Copy")));
                builder.AppendLine("</button>");

                builder.Append("<pre tabindex=\"-1\"><code tabindex=\"-1\"");
                if (!string.IsNullOrWhiteSpace(language))
                {
                    builder.Append(" class=\"language-");
                    builder.Append(HtmlAttributeEncode(language));
                    builder.Append("\"");
                }

                builder.Append(">");
                AppendCodeBlockLines(builder, codeText);
                builder.AppendLine("</code></pre>");
                return builder.ToString();
            });
        }

        private static string ExtractLanguage(string attributes)
        {
            var match = LanguageClassRegex.Match(attributes ?? string.Empty);
            if (!match.Success)
            {
                return string.Empty;
            }

            return SanitizeCssClassSuffix(WebUtility.HtmlDecode(match.Groups["language"].Value));
        }

        private static string BuildStyle()
        {
            var bodyBack = ToCssColor(UiTheme.CardBackColor);
            var text = ToCssColor(UiTheme.TextColor);
            var muted = ToCssColor(UiTheme.MutedTextColor);
            var codeBack = ToCssColor(UiTheme.CurrentMode == UiThemeMode.Dark ? UiTheme.SubtleBackColor : Color.FromArgb(243, 245, 248));
            var link = UiTheme.CurrentMode == UiThemeMode.Dark ? "#93c5fd" : "#0b63ce";

            return string.Format(
                CultureInfo.InvariantCulture,
                "html,body{{margin:0;padding:0;background:{0};color:{1};font:14px/1.65 \"Microsoft YaHei UI\",\"Segoe UI\",sans-serif;}}" +
                "body{{padding:20px;box-sizing:border-box;}}" +
                "#content{{outline:none;max-width:none;}}" +
                "h1,h2,h3,h4,h5,h6{{margin:0 0 0.65em;font-weight:700;line-height:1.3;}}" +
                "h1{{font-size:1.55rem;}}h2{{font-size:1.35rem;}}h3{{font-size:1.18rem;}}h4,h5,h6{{font-size:1rem;}}" +
                "p{{margin:0 0 0.8em;}}" +
                "ul,ol{{margin:0 0 0.9em 1.4em;padding:0;}}" +
                "li{{margin:0.2em 0;}}" +
                "blockquote{{margin:0 0 0.9em;padding:0.2em 0 0.2em 1em;border-left:4px solid {2};color:{2};}}" +
                "hr{{border:0;border-top:1px solid {2};margin:1em 0;}}" +
                "table{{border-collapse:collapse;margin:0 0 1em;width:100%;}}" +
                "th,td{{border:1px solid {2};padding:6px 8px;text-align:left;vertical-align:top;}}" +
                "th{{font-weight:700;background:{3};}}" +
                ".copy-code-button{{display:inline-block;margin:0 0 0.45em;padding:4px 10px;border:1px solid {2};border-radius:4px;background:{0};color:{1};font:13px \"Microsoft YaHei UI\",\"Segoe UI\",sans-serif;cursor:pointer;}}" +
                ".copy-code-button:focus{{outline:2px solid {4};outline-offset:2px;}}" +
                "pre{{margin:0 0 1em;padding:12px;overflow:auto;background:{3};border-radius:6px;}}" +
                "code{{font-family:Consolas,\"Cascadia Mono\",monospace;background:{3};padding:0.08em 0.25em;border-radius:4px;}}" +
                "pre code{{display:block;padding:0;background:transparent;white-space:pre;}}" +
                "a{{color:{4};}}",
                bodyBack,
                text,
                muted,
                codeBack,
                link);
        }

        private static string BuildScript()
        {
            return "document.addEventListener('click',function(event){" +
                   "var target=event.target;" +
                   "if(!window.chrome||!window.chrome.webview){return;}" +
                   "const file=target.closest('a[data-file]');" +
                   "if(file){" +
                   "event.preventDefault();" +
                   "if(event.isTrusted){window.chrome.webview.postMessage(JSON.stringify({kind:'reveal',index:Number(file.dataset.file)}));}" +
                   "return;}" +
                   "if(!target.classList.contains('copy-code-button')){return;}" +
                   "window.chrome.webview.postMessage(JSON.stringify({kind:'copyCode',text:target.getAttribute('data-code')||''}));" +
                   "});" +
                   "document.addEventListener('keydown',function(event){" +
                   "if(event.key!=='Escape'){return;}" +
                   "if(!window.chrome||!window.chrome.webview){return;}" +
                   "event.preventDefault();" +
                   "window.chrome.webview.postMessage(JSON.stringify({kind:'close'}));" +
                   "});";
        }

        private static string Normalize(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
        }

        private static string SanitizeCssClassSuffix(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            foreach (var ch in value.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '+')
                {
                    builder.Append(ch);
                }
            }

            return builder.ToString();
        }

        private static string ToCssColor(Color color)
        {
            return ColorTranslator.ToHtml(color);
        }

        private static string HtmlEncode(string text)
        {
            return WebUtility.HtmlEncode(text ?? string.Empty);
        }

        private static string HtmlAttributeEncode(string text)
        {
            return WebUtility.HtmlEncode(text ?? string.Empty);
        }
    }
}
