using System.Linq;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ChatMessageTextSanitizerTests
    {
        [TestCase("2**10 = 1024，2**20 = 1048576")]
        [TestCase("(x1-x2)**2 + (y1-y2)**2")]
        [TestCase("(a+b)**2 = a**2 + 2ab")]
        [TestCase("f(**kwargs) 改成 g(**kwargs)")]
        [TestCase("f(**opts) 和 {**a, 'x': 1}")]
        [TestCase("src/**/*.ts、**/*.js 和 lib/**/*.js")]
        [TestCase(@"C:\src\**\*.cs 和 D:\项目\*.txt，C:\tmp\__init__.py")]
        [TestCase(@"C:\Windows\* 和 \\server\share\*.cs")]
        [TestCase(@"C:\src\.git\* 和 C:\repo\.github\_config.yml")]
        [TestCase(@"\\?\C:\foo 和 \\.\pipe\_local 以及 \\server\_build\*")]
        [TestCase(@"C:\Users\a\.codex\config.toml 和 .\node_modules\.bin\vite")]
        [TestCase(@"~\.codex\config.toml 和 %USERPROFILE%\.codex\config.toml")]
        [TestCase(@"$env:USERPROFILE\.codex\config.toml 和 C:\Program Files\_internal\test.cs")]
        [TestCase(@"C:\foo\[bar]\a.txt、C:\Users\my-name\* 和 ..\.gitignore")]
        [TestCase("f(**x) 或 a**b")]
        [TestCase("if __name__ == '__main__': print(__file__)")]
        [TestCase("__init__() + __len__()")]
        [TestCase("*.swift、*.m，/tmp/*/a 和 /var/*/b")]
        [TestCase("__dirname、__filename，__init__.py 在 __pycache__/")]
        [TestCase("2*3*4，a * b，snake_case_name")]
        [TestCase("长*宽*高，变量_名_称")]
        public void ProgrammingSyntaxRemainsLiteralInMessagesAndDetails(string text)
        {
            Assert.Multiple(() =>
            {
                Assert.That(ChatMessageTextSanitizer.SanitizeForDisplay(text), Is.EqualTo(text), "preview");
                Assert.That(new MessageTextDocument(text, false).Text, Is.EqualTo(text), "details");
            });
        }

        [TestCase("```npm install```\n再**重启**", "npm install\n再重启")]
        [TestCase("```js\nlet a = `x`\necho **x** | cat\n```\n**好**", "let a = `x`\necho **x** | cat\n好")]
        [TestCase("````\n```\n# 注释\n````\n**好**", "```\n# 注释\n好")]
        [TestCase("示例\n\n    # 注释\n    print(__name__)", "示例\n    # 注释\n    print(__name__)")]
        [TestCase("价格 ~~100~~ 80 元", "价格 ~~100~~ 80 元")]
        [TestCase(@"\*literal\* 和 *斜体*", "*literal* 和 斜体")]
        [TestCase("**Python**(3.10+) 和 **A**/**B**", "Python(3.10+) 和 A/B")]
        [TestCase("网址 [](https://example.org) 完成", "网址 https://example.org 完成")]
        [TestCase("打开 <https://example.org/?a=1&b=2>", "打开 https://example.org/?a=1&b=2")]
        [TestCase("打开 [🔗](https://example.org) 查看", "打开 https://example.org 查看")]
        [TestCase("打开 [`git`](https://example.org) 查看", "打开 git 查看")]
        [TestCase("[错误]: 连接失败\n**请重试**", "[错误]: 连接失败\n请重试")]
        [TestCase("[文档]: https://example.org", "[文档]: https://example.org")]
        [TestCase("[查看][doc]\r\n\r\n[doc]: https://example.org\r\n[错误]: 失败\r\n**请重试**", "查看\n[错误]: 失败\n请重试")]
        [TestCase("```npm install", "```npm install")]
        [TestCase("`|---|---|` 和 `echo  **ok**`", "|---|---| 和 echo  **ok**")]
        [TestCase("\u2705 请运行 `echo  **ok**`", "请运行 echo  **ok**")]
        [TestCase("**请算 2**10 的值**，执行 **/help**，**git**.exe", "请算 2**10 的值，执行 /help，git.exe")]
        [TestCase("- **`**kwargs`** 和 **见 `src/**/*.ts`**：***重要***，**[文档](https://example.org/a(b))**，``a`b``", "**kwargs 和 见 src/**/*.ts：重要，文档，a`b")]
        [TestCase("**注意：**用 iOS**必须**，**Bold**text，**使用 `2**10` 计算**", "注意：用 iOS必须，Boldtext，使用 2**10 计算")]
        [TestCase("**2026 年** 改了**3**个文件，**1. 标题**", "2026 年 改了3个文件，1. 标题")]
        [TestCase("| # | 耗时 |\n|:-:|-:|\n| > 100 ms | 慢 |\n| - | 无 |", "#，耗时\n> 100 ms，慢\n-，无")]
        [TestCase("| 名称 |\n|---|\n| a\\|b |\n| `c\\|d` |", "名称\na|b\nc|d")]
        [TestCase("| 名称 |\n|---|\n| a\\|b | `c\\|d` |", "名称\na|b，c|d")]
        [TestCase("|第一个|第二个|\n|---|---|\n|A|\n|B|C|\n\n下一段", "第一个，第二个\nA\nB，C\n下一段")]
        public void ReadableReplyPreservesContent(string source, string expected)
        {
            Assert.That(ChatMessageTextSanitizer.SanitizeForReadableText(source).Replace("\r\n", "\n"), Is.EqualTo(expected));
        }

        [Test]
        public void LargeRepliesRemainReadableWhenMarkupIsIncomplete()
        {
            var repeated = string.Concat(Enumerable.Repeat("**a ", 16000)).TrimEnd();
            Assert.That(ChatMessageTextSanitizer.SanitizeForDisplay(repeated), Is.EqualTo(repeated));
            Assert.That(new MessageTextDocument(repeated, false).Text, Is.EqualTo(repeated));
            var separator = string.Concat(Enumerable.Repeat("|---", 4000)) + "|";
            Assert.That(ChatMessageTextSanitizer.SanitizeForDisplay(separator + "\n第二行"), Is.EqualTo("第二行"));
        }

        [Test]
        public void ReplyIsReadOnceAndCopyKeepsMarkdown()
        {
            const string source = "# **标题**\r\n```sh\r\necho **x** | cat\r\n```\r\n```npm install```";
            var item = ChatHistoryItemFactory.Create("codex", source);
            Assert.That(item.DisplayText, Does.EndWith("标题 echo **x** | cat npm install"));
            Assert.That(ChatHistorySpeechFormatter.BuildSpeechText(item), Does.EndWith("标题\r\necho **x** | cat\r\nnpm install"));
            Assert.That(item.MarkdownText, Is.EqualTo(source));
            Assert.That(item.FullText, Does.EndWith(source));
            Assert.That(ChatHistoryItemFactory.Create("Me", source).AccessibleText, Does.EndWith(source));
        }

        [Test]
        public void SanitizeForDisplay_RemovesEmojiAndMarkdownNoiseButKeepsText()
        {
            var tick = char.ConvertFromUtf32(96);
            var input = string.Join(System.Environment.NewLine, new[]
            {
                "# Title " + char.ConvertFromUtf32(0x2705),
                "**Bold**:",
                "- Update " + tick + "config.toml" + tick,
                "- Restart " + char.ConvertFromUtf32(0x1F680),
                "[Docs](https://example.com)"
            });

            var sanitized = ChatMessageTextSanitizer.SanitizeForDisplay(input);

            Assert.That(sanitized, Is.EqualTo("Title Bold: Update config.toml Restart Docs"));
        }

        [Test]
        public void SanitizeForDisplay_PreservesCommandFlagsPathsAndCodeText()
        {
            var tick = char.ConvertFromUtf32(96);
            var input = "Run " + tick + "dotnet test -c Debug src\\MyCodex.csproj /p:Platform=x64" + tick;

            var sanitized = ChatMessageTextSanitizer.SanitizeForDisplay(input);
            Assert.That(sanitized, Is.EqualTo("Run dotnet test -c Debug src\\MyCodex.csproj /p:Platform=x64"));
        }

        [Test]
        public void SanitizeForReadableLines_RemovesEmptyMarkdownLines()
        {
            var input = string.Join(System.Environment.NewLine, new[]
            {
                "> # Step " + char.ConvertFromUtf32(0x2705),
                string.Empty,
                "- **Open** settings",
                "---",
                "Done " + char.ConvertFromUtf32(0x1F389)
            });

            var lines = ChatMessageTextSanitizer.SanitizeForReadableLines(input);

            Assert.That(lines, Is.EqualTo(new[] { "Step", "Open settings", "Done" }));
        }

        [Test]
        public void SanitizeForDisplay_HandlesInvalidSurrogateText()
        {
            var input = "Reply " + '\uD83D' + " text";

            var sanitized = ChatMessageTextSanitizer.SanitizeForDisplay(input);

            Assert.That(sanitized, Is.EqualTo("Reply text"));
        }
    }
}
