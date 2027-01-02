using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class MessageMarkdownHtmlRendererTests
    {
        [Test]
        public void RenderDocument_ProducesSemanticHtmlAndEscapesMessageContent()
        {
            var html = RenderDocument(
                "# Heading <script>alert(1)</script>\r\n\r\n" +
                "- First item\r\n" +
                "- [Project](https://example.com/docs)\r\n\r\n" +
                "```csharp\r\n" +
                "if (a < b) return;\r\n" +
                "```\r\n");

            Assert.That(html, Does.Contain("<title>&#8203;</title>"));
            Assert.That(html, Does.Not.Contain("<title>Message content</title>"));
            Assert.That(html, Does.Contain("<div id=\"content\" tabindex=\"-1\">"));
            Assert.That(html, Does.Contain("</div>"));
            Assert.That(html, Does.Not.Contain("<main"));
            Assert.That(html, Does.Not.Contain("</main>"));
            Assert.That(html, Does.Contain("<h1 id=\"md-heading-scriptalert1script\">Heading &lt;script&gt;alert(1)&lt;/script&gt;</h1>"));
            Assert.That(html, Does.Contain("<ul>"));
            Assert.That(html, Does.Contain("<li>First item</li>"));
            Assert.That(html, Does.Contain("<a href=\"https://example.com/docs\">Project</a>"));
            Assert.That(html, Does.Contain("<button type=\"button\" class=\"copy-code-button\" data-code=\"if (a &lt; b) return;\" aria-label=\""));
            Assert.That(html, Does.Contain("</button>"));
            Assert.That(html, Does.Not.Contain("Copy code</button>"));
            Assert.That(html, Does.Not.Contain("复制代码</button>"));
            Assert.That(html, Does.Contain("<pre tabindex=\"-1\"><code tabindex=\"-1\" class=\"language-csharp\">if (a &lt; b) return;</code></pre>"));
            Assert.That(html, Does.Not.Contain("<script>alert(1)</script>"));
        }

        [Test]
        public void RenderDocument_ProducesSemanticTableForMarkdownTable()
        {
            var html = RenderDocument(
                "| Element | Expected |\r\n" +
                "| --- | --- |\r\n" +
                "| Heading | Use heading navigation |\r\n" +
                "| Link | Use link navigation |\r\n");

            Assert.That(html, Does.Contain("<table>"));
            Assert.That(html, Does.Contain("<thead>"));
            Assert.That(html, Does.Contain("<th scope=\"col\">Element</th>"));
            Assert.That(html, Does.Contain("<th scope=\"col\">Expected</th>"));
            Assert.That(html, Does.Contain("</thead>"));
            Assert.That(html, Does.Contain("<tbody>"));
            Assert.That(html, Does.Contain("<td>Heading</td>"));
            Assert.That(html, Does.Contain("<td>Use heading navigation</td>"));
            Assert.That(html, Does.Contain("<td>Link</td>"));
            Assert.That(html, Does.Contain("<td>Use link navigation</td>"));
            Assert.That(html, Does.Contain("</tbody>"));
            Assert.That(html, Does.Contain("</table>"));
        }

        [Test]
        public void RenderDocument_PreservesSoftLineBreaksInPlainMessageParagraphs()
        {
            var html = RenderDocument("line one\r\nline two\nline three");

            Assert.That(html, Does.Contain("<p>line one<br>line two<br>line three</p>"));
            Assert.That(html, Does.Not.Contain("<p>line one line two line three</p>"));
        }

        [Test]
        public void RenderDocument_UsesExplicitLineBreaksInsideCodeBlocks()
        {
            var html = RenderDocument(
                "```text\r\n" +
                "first file\r\n" +
                "second file\r\n" +
                "third file\r\n" +
                "```");

            Assert.That(html, Does.Contain("<pre tabindex=\"-1\"><code tabindex=\"-1\" class=\"language-text\">first file<br>second file<br>third file</code></pre>"));
            Assert.That(html, Does.Not.Contain(">first file\nsecond file\nthird file</code>"));
        }

        [Test]
        public void RenderDocument_KeepsOperatorsAndCodeAlongsideEmphasis()
        {
            var html = RenderDocument("**结果** 2**10 和 2**20，长*宽*高，`echo **x**`\n\n|名称|\n|---|\n|`a\\|b`|");
            Assert.That(html, Does.Contain("<strong>结果</strong> 2**10 和 2**20，长*宽*高，<code>echo **x**</code>"));
            Assert.That(html, Does.Contain("<code>a|b</code>"));
        }

        [Test]
        public void RenderDocument_RendersInlineEmphasisAndStrongText()
        {
            var html = RenderDocument("This is *important* and **critical**. Also _soft_ and __loud__.");

            Assert.That(html, Does.Contain("<em>important</em>"));
            Assert.That(html, Does.Contain("<strong>critical</strong>"));
            Assert.That(html, Does.Contain("<em>soft</em>"));
            Assert.That(html, Does.Contain("<strong>loud</strong>"));
            Assert.That(html, Does.Not.Contain("**critical**"));
            Assert.That(html, Does.Not.Contain("*important*"));
        }

        [Test]
        public void RenderDocument_RendersCommonHeadingAndListVariants()
        {
            var html = RenderDocument(
                "Top Title\r\n" +
                "=========\r\n\r\n" +
                "Section Title\r\n" +
                "-------------\r\n\r\n" +
                "##中文标题\r\n\r\n" +
                "1. First\r\n" +
                "2) Second\r\n\r\n" +
                "---\r\n");

            Assert.That(html, Does.Contain("<h1 id=\"md-top-title\">Top Title</h1>"));
            Assert.That(html, Does.Contain("<h2 id=\"md-section-title\">Section Title</h2>"));
            Assert.That(html, Does.Contain("<h2 id=\"md-中文标题\">中文标题</h2>"));
            Assert.That(html, Does.Contain("<ol>"));
            Assert.That(html, Does.Contain("<li>First</li>"));
            Assert.That(html, Does.Contain("<li>Second</li>"));
            Assert.That(html, Does.Contain("</ol>"));
            Assert.That(html, Does.Contain("<hr>"));
        }

        [Test]
        public void RenderDocument_ContentSecurityPolicyBlocksRemoteResourcesAndUnnoncedScripts()
        {
            var html = RenderDocument("![a](https://example.com/?q=secret)\r\n\r\n[x](javascript:alert(1))");

            var policy = System.Text.RegularExpressions.Regex.Match(
                html,
                "<head>[\\s\\S]*<meta http-equiv=\"Content-Security-Policy\" content=\"(?<policy>[^\"]*)\">[\\s\\S]*</head>");
            Assert.That(policy.Success, Is.True, "The policy must be a meta tag in the document head.");
            var policyText = policy.Groups["policy"].Value;
            Assert.That(policyText, Does.Contain("default-src 'none'"));
            Assert.That(policyText, Does.Contain("img-src data:"));
            Assert.That(policyText, Does.Not.Contain("http"));
            Assert.That(policyText, Does.Not.Contain("script-src 'unsafe-inline'"));

            var nonce = System.Text.RegularExpressions.Regex.Match(policyText, "script-src 'nonce-(?<nonce>[0-9a-f]{32})'");
            Assert.That(nonce.Success, Is.True);
            Assert.That(html, Does.Contain("<script nonce=\"" + nonce.Groups["nonce"].Value + "\">"));
            Assert.That(RenderDocument("text"), Does.Not.Contain(nonce.Groups["nonce"].Value), "Each document needs its own nonce.");
        }

        [Test]
        public void CompactHeadingsRespectQuotesListsAndDifferentFenceLengths()
        {
            var html = RenderDocument("> ###引用标题\n\n- ##列表标题\n\n````sh\n```\n#KeepThis\n````\n\n##结尾\n\n    #KeepIndented\n\n#42");
            Assert.That(html, Does.Contain("<blockquote>\n<h3 id=\"md-引用标题\">引用标题</h3>"));
            Assert.That(html, Does.Contain("<li><h2 id=\"md-列表标题\">列表标题</h2>"));
            Assert.That(html, Does.Contain("```<br>#KeepThis</code>"));
            Assert.That(html, Does.Contain("<h2 id=\"md-结尾\">结尾</h2>"));
            Assert.That(html, Does.Contain(">#KeepIndented</code>"));
            Assert.That(html, Does.Contain("<p>#42</p>"));
        }

        [Test]
        [SetUICulture("zh-CN")]
        public void TasksImagesAndCodeButtonsHaveSeparateReadableNames()
        {
            var html = RenderDocument("- [x] **检查** `a` &amp; b\n  - [ ] 子项\n\n" +
                "![正面](./a.jpg) ![](./b.png) ![](./c.png \"侧面\")\n\n" +
                "~~~cs\none\n~~~\n\n~~~sh\ntwo\n~~~");
            Assert.That(html, Does.Contain("aria-label=\"检查 a &amp; b\" disabled=\"disabled\" type=\"checkbox\" checked=\"checked\""));
            Assert.That(html, Does.Contain("aria-label=\"子项\" disabled=\"disabled\" type=\"checkbox\" />"));
            Assert.That(html, Does.Contain("alt=\"正面\"").And.Contain("alt=\"图片 2\"").And.Contain("alt=\"侧面\""));
            Assert.That(html, Does.Contain("aria-label=\"复制第 1 段代码 (cs)\"").And.Contain("aria-label=\"复制第 2 段代码 (sh)\""));
        }

        [Test]
        [SetUICulture("en-US")]
        public void HeadingAnchorsAndFootnotesStayInsideTheDocument()
        {
            var html = MessageMarkdownHtmlRenderer.RenderDocument(
                "[标题](#content) 注释[^a]\n\n# Content\n\n# Content\n\n词条\n: 定义\n\n[^a]: 脚注内容。", out var files);
            Assert.That(html, Does.Contain("href=\"#md-content\"").And.Contain("id=\"md-content\"").And.Contain("id=\"md-content-1\""));
            Assert.That(html, Does.Contain("href=\"#fn:1\" aria-label=\"Footnote 1\"").And.Contain("id=\"fn:1\""));
            Assert.That(html, Does.Contain("href=\"#fnref:1\" aria-label=\"Return to reference 1\"").And.Contain("id=\"fnref:1\""));
            Assert.That(files, Is.Empty);
        }

        [Test]
        public void FileTargetsAreBoundToTheirOwnLinksAndNeverNestedOrParsedInBlocks()
        {
            const string apk = "file:///E:/talkback/build/outputs/apk/phone/debug/talkback-phone-debug.apk";
            var html = MessageMarkdownHtmlRenderer.RenderDocument(
                apk + "。 E:\\work\\readme.md:2  /home/user/a.txt，\n\n<file:///E:/a%20b.txt>\n\n" +
                "[**说明**](./readme.md#L2) `src/a.cs:3` [`src/main.cs`](https://example.org) " +
                "![图](./a.jpg)\n\n~~~text\n" + apk + "\n~~~", out var files);
            Assert.That(files, Is.EqualTo(new[] { apk, @"E:\work\readme.md:2", "/home/user/a.txt",
                "file:///E:/a%20b.txt", "./readme.md#L2", "src/a.cs:3" }));
            Assert.That(html, Does.Contain("data-file=\"0\">" + apk + "</a>。"));
            Assert.That(html, Does.Contain("data-file=\"4\"><strong>说明</strong></a>"));
            Assert.That(html, Does.Contain("data-file=\"5\"><code>src/a.cs:3</code></a>"));
            Assert.That(html, Does.Contain("<a href=\"https://example.org\"><code>src/main.cs</code></a>"));
            Assert.That(html, Does.Contain(">" + apk + "</code></pre>"));
        }

        [Test]
        public void ChinesePunctuationSeparatesLinksFromSurroundingText()
        {
            var html = MessageMarkdownHtmlRenderer.RenderDocument(
                "例如file:///E:/output/test__name__.apk，都能找到。官网：https://example.org/help，参见文档。", out var files);
            Assert.That(files, Is.EqualTo(new[] { "file:///E:/output/test__name__.apk" }));
            Assert.That(html, Does.Contain("例如<a href=").And.Contain("test__name__.apk</a>，都能找到。"));
            Assert.That(html, Does.Contain("官网：<a href=\"https://example.org/help\">https://example.org/help</a>，参见文档。"));
        }

        [Test]
        public void OnlySupportedTargetsBecomeLinksAndCommandsRemainCode()
        {
            var html = MessageMarkdownHtmlRenderer.RenderDocument(
                "[脚本](javascript:alert(1)) <javascript:alert(2)> [网络](file://host/share/a.txt) " +
                "[共享](//host/share) `/help` `git status` [](https://example.org) ~~删~~ ==标记==", out var files);
            Assert.That(files, Is.Empty);
            Assert.That(html, Does.Not.Contain("href=\"javascript:").And.Not.Contain("href=\"file://host"));
            Assert.That(html, Does.Contain("脚本").And.Contain("<code>/help</code>").And.Contain("<code>git status</code>"));
            Assert.That(html, Does.Contain("<a href=\"https://example.org\">https://example.org</a>"));
            Assert.That(html, Does.Contain("<del>删</del>").And.Contain("<mark>标记</mark>"));
        }

        private static string RenderDocument(string markdown)
        {
            return MessageMarkdownHtmlRenderer.RenderDocument(markdown, out _);
        }
    }
}
