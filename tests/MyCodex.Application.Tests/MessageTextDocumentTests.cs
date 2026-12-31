using System.Linq;
using MyCodex.Application.Services;
using MyCodex.WinForms.Forms;
using NUnit.Framework;
using Kind = MyCodex.Application.Services.MessageElementKind;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class MessageTextDocumentTests
    {
        [Test]
        public void ChinesePunctuationAndSplitFileNamesKeepTheirFullTargetsAndVisibleText()
        {
            const string url = "https://example.org/docs";
            const string path = "file:///E:/output/test__name__.apk";
            const string source = "官网：" + url + "，查看说明。\n下载：" + path;
            var doc = new MessageTextDocument(source, true);
            Assert.That(doc.Elements.Where(e => e.Kind == Kind.Link).Select(e => e.Value), Is.EqualTo(new[] { url }));
            Assert.That(doc.Elements.Single(e => e.Kind == Kind.File).Value, Is.EqualTo(path));
            Assert.That(doc.Text, Is.EqualTo(source));
        }

        [Test]
        public void QuoteCopiesContentWithoutViewerLabelsAndKeepsNestedActions()
        {
            var doc = new MessageTextDocument("> **Hello** [world](https://example.org)\r\n> next\r\n>\r\n> > nested", true);
            var quote = doc.Elements.First(e => e.Kind == Kind.Quote);
            Assert.That(quote.Value, Is.EqualTo("Hello world\nnext\n\nnested"));
            Assert.That(doc.Elements.Count(e => e.Kind == Kind.Quote), Is.EqualTo(2));
            var link = doc.Elements.Single(e => e.Kind == Kind.Link);
            var nav = new MessageElementNavigator(doc.Elements);
            Assert.That(nav.At(link.Start, null), Is.SameAs(link));
            Assert.That(nav.At(quote.Start, quote), Is.SameAs(quote));
            Assert.That(doc.Text.Substring(link.Start), Does.StartWith("world"));
            Assert.That(doc.Styles, Is.Not.Empty);
        }

        [Test]
        public void ListsTasksTablesImagesAndDividersHaveDistinctNavigation()
        {
            var doc = new MessageTextDocument("- [x] done\n- [ ] pending\n\n---\n\n| A | B |\n|---|---|\n| a | b |\n\n![pic](./image.png)", true);
            var nav = new MessageElementNavigator(doc.Elements);
            var task = nav.Find('X', false, 0, 0, null);
            Assert.That(task, Is.Not.Null, doc.Text);
            Assert.That(task.IsChecked, Is.True);
            Assert.That(nav.Find('I', false, task.Start, 0, task).IsChecked, Is.False);
            Assert.That(nav.Find(',', false, task.Start, 0, task).Kind, Is.EqualTo(Kind.Separator));
            Assert.That(nav.Find('T', false, 0, 0, null).Value, Is.EqualTo("A\tB\na\tb"));
            Assert.That(nav.Find('G', false, 0, 0, null).Caption, Is.EqualTo("pic"));
            var image = nav.Find('G', false, 0, 0, null);
            Assert.That(nav.Find('F', false, 0, 0, null), Is.SameAs(image));
            Assert.That(nav.At(image.Start, null), Is.SameAs(image));
            Assert.That(doc.Elements.Count(e => e.Value == "./image.png"), Is.EqualTo(1));
        }

        [Test]
        public void FileUrisLinksAndPathsKeepTargetAndRenderedOffsets()
        {
            const string apk = "file:///E:/talkback/build/outputs/apk/phone/debug/talkback-phone-debug.apk";
            var doc = new MessageTextDocument("📂 " + apk + "。\n\n[说明](docs/a%20b.md#L7) 和 ©E:\\data\\test.cs:3\n\nhttps://example.org/path", true);
            var files = doc.Elements.Where(e => e.Kind == Kind.File).ToArray();
            Assert.That(files.Select(e => e.Value), Is.EqualTo(new[] { apk, "docs/a%20b.md#L7", @"E:\data\test.cs:3" }), doc.Text);
            Assert.That(doc.Text.Substring(files[0].Start, files[0].End - files[0].Start), Is.EqualTo(apk));
            Assert.That(doc.Text.Substring(files[1].Start), Does.StartWith("说明"));
            Assert.That(doc.Elements.Single(e => e.Kind == Kind.Link).Value, Is.EqualTo("https://example.org/path"));
        }

        [Test]
        public void CodeCopiesIndependentlyOfCommandReviewAndDoesNotRunLogText()
        {
            const string text = "~~~bash\r\ngit status\r\n  echo next\r\n~~~\r\n\r\n~~~cs\r\ngit status\r\n~~~\r\n\r\n`git status`";
            var doc = new MessageTextDocument(text, true);
            var nav = new MessageElementNavigator(doc.Elements);
            var code = nav.Find('C', false, 0, 0, null);
            var cmd = nav.Find('J', false, 0, 0, null);
            Assert.That(code.Value, Is.EqualTo("git status\n  echo next"));
            Assert.That(cmd.Value, Is.EqualTo(code.Value));
            Assert.That(nav.At(cmd.Start, cmd), Is.SameAs(cmd));
            Assert.That(nav.At(cmd.Start, null), Is.SameAs(code));
            Assert.That(doc.Elements.Count(e => e.Kind == Kind.Command), Is.EqualTo(2));
            Assert.That(new MessageTextDocument(text, false).Elements.Any(e => e.Kind == Kind.Command), Is.False);
        }

        [Test]
        public void BareCommandsAndRelativeCodePathsRetainTheirIntent()
        {
            var doc = new MessageTextDocument("git status\n\n`src/Program.cs:9`\n\n[`src/readme.md`](https://example.org)", true);
            Assert.That(doc.Elements.Single(e => e.Kind == Kind.Command).Value, Is.EqualTo("git status"));
            var file = doc.Elements.Single(e => e.Kind == Kind.File);
            Assert.That(MessageReference.Resolve(file.Value, @"D:\work", false), Is.EqualTo(@"D:\work\src\Program.cs"));
            Assert.That(doc.Elements.Single(e => e.Kind == Kind.Link).Value, Is.EqualTo("https://example.org"));
        }

        [TestCase("git status\u202e")]
        [TestCase("git status\0echo")]
        [TestCase("git status\u200b")]
        public void HiddenControlCharactersCannotBecomeCommands(string command)
        {
            Assert.That(MessageReference.CanReviewCommand(command), Is.False);
            Assert.That(MessageReference.IsCommand(command, "bash"), Is.False);
        }

        [TestCase("file:///E:/%E5%BC%80%E5%8F%91/a%20b.apk", false, @"E:\开发\a b.apk")]
        [TestCase("file:///home/me/a%20b.txt", true, "/home/me/a b.txt")]
        [TestCase("docs/a%20b.md#L2C3", false, @"D:\repo\docs\a b.md")]
        [TestCase(@"E:\repo\main.cs:12:7", false, @"E:\repo\main.cs")]
        [TestCase("src/a.cs#L1-L9", true, "/repo/src/a.cs")]
        [TestCase("https://example.org", false, null)]
        [TestCase("javascript:alert(1)", false, null)]
        [TestCase("echo \"sample\"", false, null)]
        [TestCase("List<string>", false, null)]
        [TestCase("file:///C:/data/item.txt", true, null)]
        [TestCase("file://server/share/file", false, null)]
        [TestCase(@"\\server\share\file", false, null)]
        [TestCase("file:///E:/test%00.apk", false, null)]
        [TestCase(@"E:\app.exe:stream", false, null)]
        [TestCase(@"E:\app.exe", true, null)]
        [TestCase("/home/user/doc", false, null)]
        public void ResolveRespectsCurrentHost(string path, bool unix, string expected)
        {
            Assert.That(MessageReference.Resolve(path, unix ? "/repo" : @"D:\repo", unix), Is.EqualTo(expected));
        }
    }
}
