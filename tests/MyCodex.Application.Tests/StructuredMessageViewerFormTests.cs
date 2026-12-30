using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using System.Windows.Forms;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class StructuredMessageViewerFormTests
    {
        [Test]
        public void SingleKeysMoveTheRealCaretAndLeaveEditingShortcutsAlone()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem
            {
                MarkdownText = "# same\r\n\r\n> 📂 abc\r\n\r\n## same\r\n\r\n[file](file:///E:/test.apk)\r\n\r\n~~~sh\r\ngit status\r\n~~~"
            }))
            {
                var box = form.Controls.OfType<RichTextBox>().Single();
                Assert.That(form.HandleBodyKey(Keys.H), Is.True);
                Assert.That(box.SelectionStart, Is.Zero);
                form.HandleBodyKey(Keys.H);
                Assert.That(box.SelectionStart, Is.EqualTo(box.Text.LastIndexOf("same", System.StringComparison.Ordinal)));
                form.HandleBodyKey(Keys.Shift | Keys.H);
                Assert.That(box.SelectionStart, Is.Zero);
                form.HandleBodyKey(Keys.D2);
                Assert.That(box.SelectionStart, Is.GreaterThan(0));
                form.HandleBodyKey(Keys.F);
                Assert.That(box.Text.Substring(box.SelectionStart), Does.StartWith("file"));
                form.HandleBodyKey(Keys.C);
                Assert.That(box.Text.Substring(box.SelectionStart), Does.StartWith("git status"));
                Assert.That(box.SelectionLength, Is.Zero);
                box.SelectionLength = 3;
                Assert.That(form.HandleBodyKey(Keys.Control | Keys.C), Is.False);
                Assert.That(form.HandleBodyKey(Keys.Alt | Keys.F), Is.False);
                Assert.That(form.HandleBodyKey(Keys.Left), Is.False);
                Assert.That(form.HandleBodyKey(Keys.Z), Is.True);
            }
        }

        [Test]
        public void RealControlConsumesLettersBeforeCharacterInputAndPreservesMenuCommands()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem
            {
                MarkdownText = "before\n\n> [site](https://example.org)\n\n~~~sh\ngit status\n~~~"
            }))
            {
                form.Show();
                var box = form.Controls.OfType<RichTextBox>().Single();
                box.Focus();
                Assert.That(FormTestDriver.PreprocessPlainKey(box, Keys.Q), Is.EqualTo(PreProcessControlState.MessageProcessed));
                Assert.That(box.SelectionStart, Is.GreaterThan(0));
                var menu = FormTestDriver.Field<ContextMenu>(form, "_menu");
                var quote = VisibleItems(menu);
                Assert.That(quote.Length, Is.EqualTo(2));
                Assert.That(VisibleItems(menu).First(), Is.SameAs(quote.First()));
                Assert.That(FormTestDriver.PreprocessPlainKey(box, Keys.J), Is.EqualTo(PreProcessControlState.MessageProcessed));
                Assert.That(box.Text.Substring(box.SelectionStart), Does.StartWith("git status"));
                var code = VisibleItems(menu);
                Assert.That(code.Length, Is.EqualTo(2));
                Assert.That(code.First().Text, Does.Contain("Ctrl+C"));
                Assert.That(VisibleItems(menu).First(), Is.SameAs(code.First()));
                Assert.That(code.First(), Is.Not.SameAs(quote.First()));
                Assert.That(box.Focused, Is.True);
                Assert.That(FormTestDriver.PreprocessPlainKey(box, Keys.B), Is.EqualTo(PreProcessControlState.MessageProcessed));
                form.Close();
            }
        }

        private static MenuItem[] VisibleItems(ContextMenu menu)
        {
            FormTestDriver.Invoke(menu, "OnPopup", System.EventArgs.Empty);
            return menu.MenuItems.Cast<MenuItem>().Where(m => m.Visible && m.Text != "-").ToArray();
        }

        [Test]
        public void ImageMenuOffersBitmapFirstAndYieldsToTextSelection()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem
            {
                MarkdownText = "![first](https://example.org/one.png)\n\n![second](./two.png)"
            }))
            {
                var box = form.Controls.OfType<RichTextBox>().Single();
                var menu = FormTestDriver.Field<ContextMenu>(form, "_menu");
                Assert.That(form.HandleBodyKey(Keys.G), Is.True);
                var image = VisibleItems(menu);
                Assert.That(image.Length, Is.EqualTo(4));
                Assert.That(image.First().Text, Does.Contain("Ctrl+C"));
                form.HandleBodyKey(Keys.G);
                var local = VisibleItems(menu);
                Assert.That(local.First(), Is.SameAs(image.First()));
                Assert.That(local.Intersect(image).Count(), Is.EqualTo(2));
                box.SelectionLength = 2;
                Assert.That(VisibleItems(menu), Does.Not.Contain(image.First()));
                Assert.That(form.HandleBodyKey(Keys.Control | Keys.C), Is.False);
                Assert.That(form.HandleBodyKey(Keys.G | Keys.Shift), Is.True);
                Assert.That(box.SelectionStart, Is.Zero);
            }
        }

        [Test]
        public void ViewerDoesNotHandleRemovedFunctionKeys()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem { MarkdownText = "# Title" }))
            {
                foreach (var key in new[] { Keys.F2, Keys.F3, Keys.F4, Keys.F7, Keys.F8 })
                    Assert.That(form.HandleBodyKey(key), Is.False, key.ToString());
            }
        }

        [TestCase("zh-CN")]
        [TestCase("en-US")]
        public void HelpStartsOnFirstLineAndTabsBetweenReadOnlyTextAndClose(string language)
        {
            var previous = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
                using (var dialog = new MessageNavigationHelpForm())
                {
                    dialog.Show();
                    var text = dialog.Controls.OfType<TextBox>().Single();
                    Assert.That(text.Focused && text.TabStop && text.ReadOnly && text.Multiline, Is.True);
                    Assert.That(text.AccessibleName, Is.Not.Empty);
                    Assert.That(text.TabIndex, Is.Zero);
                    Assert.That(text.SelectionStart, Is.Zero);
                    Assert.That(text.SelectionLength, Is.Zero);
                    Assert.That(text.WordWrap, Is.False);
                    Assert.That(text.Lines[0], Does.Contain("Shift"));
                    Assert.That(text.Text, Does.Not.Match(@"\bF[23478]\b"));
                    foreach (var key in new[] { "H", "Q", "C", "J", "Ctrl+C", "Ctrl+F", "Ctrl+G", "Ctrl+Shift+G", "F1", "Esc" })
                        Assert.That(text.Lines.Any(line => line.StartsWith(key + " ", System.StringComparison.Ordinal)), Is.True, key);

                    dialog.Size = dialog.MinimumSize;
                    var close = (Button)dialog.CancelButton;
                    Assert.That(close.AccessibleName, Is.Not.Empty);
                    Assert.That(text.Bottom, Is.LessThanOrEqualTo(close.Parent.Top));
                    FormTestDriver.PreprocessPlainKey(text, Keys.Tab);
                    Assert.That(close.Focused, Is.True);
                    FormTestDriver.PreprocessPlainKey(close, Keys.Tab);
                    Assert.That(text.Focused, Is.True);
                    FormTestDriver.PreprocessPlainKey(text, Keys.Escape);
                    Assert.That(dialog.IsDisposed, Is.True);
                }
            }
            finally { Thread.CurrentThread.CurrentUICulture = previous; }
        }

        [SetUICulture("en-US")]
        [TestCase(true)]
        [TestCase(false)]
        public void SearchDialogStartsOnKeywordAndTabsToBothDirections(bool inMessage)
        {
            using (var dialog = new MessageSearchForm("  test  ", inMessage))
            {
                dialog.Show();
                dialog.Size = dialog.MinimumSize;
                dialog.PerformLayout();
                var input = FormTestDriver.Descendants<TextBox>(dialog).Single();
                var next = (Button)dialog.AcceptButton;
                var previous = FormTestDriver.Descendants<Button>(dialog).Single(b => b != next);
                Assert.That(dialog.SearchText, Is.EqualTo(inMessage ? "  test  " : "test"));
                Assert.That(input.Focused && input.TabStop && !input.ReadOnly, Is.True);
                Assert.That(input.SelectedText, Is.EqualTo(input.Text));
                Assert.That(input.AccessibleName, Is.Not.Empty);
                Assert.That(next.AccessibleName, Is.Not.Empty);
                Assert.That(previous.AccessibleName, Is.Not.Empty);
                foreach (var label in FormTestDriver.Descendants<Label>(dialog))
                    Assert.That(label.Right, Is.LessThanOrEqualTo(label.Parent.ClientSize.Width));
                Assert.That(input.Parent.Bottom, Is.LessThanOrEqualTo(next.Parent.Top));
                Assert.That(next.Left, Is.GreaterThanOrEqualTo(0));
                FormTestDriver.PreprocessPlainKey(input, Keys.Tab);
                Assert.That(next.Focused, Is.True);
                FormTestDriver.PreprocessPlainKey(next, Keys.Tab);
                Assert.That(previous.Focused, Is.True);
                FormTestDriver.PreprocessPlainKey(previous, Keys.Tab);
                Assert.That(input.Focused, Is.True);
                FormTestDriver.PreprocessPlainKey(input, Keys.Escape);
                Assert.That(dialog.IsDisposed, Is.True);
            }
        }

        [Test]
        public void FindSelectsRenderedTextInBothDirectionsAndKeepsPositionOnCancelOrMiss()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem
            {
                MarkdownText = "中文**One** 📂\r\n\r\n~~~cs\r\n  中文ONE\r\nend\r\n~~~\r\n\r\n# more"
            }))
            {
                form.Show();
                var box = form.Controls.OfType<RichTextBox>().Single();
                var status = form.Controls.OfType<MessageNavigationStatus>().Single();
                Assert.That(Find(form, "中文one", Keys.Enter), Is.Empty);
                Assert.That(box.Focused, Is.True);
                Assert.That(box.SelectionStart, Is.Zero);
                Assert.That(box.SelectedText, Is.EqualTo("中文One"));
                Assert.That(status.Text, Does.Contain("中文One 📂"));
                Assert.That(form.HandleBodyKey(Keys.Control | Keys.C), Is.False);
                Assert.That(form.HandleBodyKey(Keys.Control | Keys.G), Is.True);
                int second = box.Text.IndexOf("中文ONE", System.StringComparison.Ordinal);
                Assert.That(box.SelectionStart, Is.EqualTo(second));
                Assert.That(box.SelectedText, Is.EqualTo("中文ONE"));
                Assert.That(status.Text, Does.Contain("中文ONE").And.Not.Contain("end"));
                var found = status.Text;
                form.HandleBodyKey(Keys.Control | Keys.G);
                Assert.That(box.SelectionStart, Is.Zero);
                Assert.That(form.HandleBodyKey(Keys.Control | Keys.Shift | Keys.G), Is.True);
                Assert.That(box.SelectionStart, Is.EqualTo(second));
                Assert.That(status.Text, Does.Contain("中文ONE").And.Not.EqualTo(found));
                Assert.That(Find(form, "cancel", Keys.Escape), Is.EqualTo("中文ONE"));
                Assert.That(box.Focused, Is.True);
                Assert.That(box.SelectionStart, Is.EqualTo(second));
                form.HandleBodyKey(Keys.Control | Keys.G);
                Assert.That(box.SelectionStart, Is.Zero);
                Find(form, "中文one", Keys.Shift | Keys.Enter);
                Assert.That(box.SelectionStart, Is.EqualTo(second));
                Find(form, "missing", Keys.Enter);
                Assert.That(box.SelectionStart, Is.EqualTo(second));
                Assert.That(box.SelectedText, Is.EqualTo("中文ONE"));
                Assert.That(status.Text, Does.Not.Contain("中文ONE"));
                Assert.That(form.HandleBodyKey(Keys.H), Is.True);
                Assert.That(box.Text.Substring(box.SelectionStart), Does.StartWith("more"));
                form.Close();
            }
        }

        [Test]
        public void FindReadsNearbyTextWithoutSplittingEmojiOrReadingTheEntireLine()
        {
            string content = new string('a', 250) + "📂" + new string('x', 39) + "key" + new string('y', 76) + "📂" + new string('b', 250);
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem { MarkdownText = content }))
            {
                form.Show();
                Find(form, "key", Keys.Enter);
                var feedback = form.Controls.OfType<MessageNavigationStatus>().Single().Text;
                Assert.That(feedback, Does.EndWith(content.Substring(250, 122)));
                form.Close();
            }
        }

        private static string Find(StructuredMessageViewerForm form, string keyword, Keys key)
        {
            string initial = null;
            form.BeginInvoke(new System.Action(() =>
            {
                var dialog = System.Windows.Forms.Application.OpenForms.OfType<MessageSearchForm>().Single();
                var input = FormTestDriver.Descendants<TextBox>(dialog).Single();
                initial = input.Text;
                input.Text = keyword;
                if (key == (Keys.Shift | Keys.Enter)) FormTestDriver.ProcessCmdKey(dialog, key);
                else FormTestDriver.PreprocessPlainKey(input, key);
                if (dialog.DialogResult == DialogResult.None) dialog.Close();
            }));
            Assert.That(form.HandleBodyKey(Keys.Control | Keys.F), Is.True);
            return initial;
        }

        [TestCase(CodexRuntimeSources.Bundled, @"E:\work", @"E:\work\docs\a.txt")]
        [TestCase(CodexRuntimeSources.Wsl, @"D:\work", @"D:\work\docs\a.txt")]
        [TestCase(CodexRuntimeSources.Wsl, "/home/project", "/home/project/docs/a.txt")]
        [TestCase(CodexRuntimeSources.RemoteMacSsh, "/Users/me", "/Users/me/docs/a.txt")]
        [TestCase(CodexRuntimeSources.RemoteUnixSsh, "/srv/code", "/srv/code/docs/a.txt")]
        public void OnlyExplicitRunSendsReviewedCommandToOriginalWorkspace(string source, string directory, string path)
        {
            var fake = new CommandClient();
            var scope = new AppServerFileWindowRuntimeScope { RuntimeSource = source, RuntimeProfileId = "target", RemoteProfileId = "host" };
            var workspace = new WorkspaceInfo { RootPath = directory };
            var approval = ApprovalMode.ReadOnly;
            var context = new MessageViewerContext((IAppServerClient)fake.GetTransparentProxy(), null, workspace,
                scope, () => scope, () => approval, "target", WindowsShellPreferences.PowerShell7);
            Assert.That(context.Resolve("docs/a.txt"), Is.EqualTo(path));
            using (var dialog = new MessageCommandForm(context, "original"))
            {
                dialog.Show();
                dialog.Size = dialog.MinimumSize;
                var preview = FormTestDriver.Field<TextBox>(dialog, "_preview");
                var output = FormTestDriver.Field<TextBox>(dialog, "_output");
                var run = FormTestDriver.Field<Button>(dialog, "_run");
                Assert.That(dialog.AcceptButton, Is.Null);
                Assert.That(preview.Focused, Is.True);
                Assert.That(output.Text, Does.Contain(directory));
                Assert.That(preview.AccessibleName, Is.Not.Empty);
                Assert.That(run.AccessibleName, Is.Not.Empty);
                Assert.That(preview.Bounds.IntersectsWith(output.Bounds), Is.False);
                Assert.That(fake.Count, Is.Zero);
                preview.Text = "git status";
                run.PerformClick();
                Assert.That(fake.Count, Is.EqualTo(1));
                Assert.That(fake.Args[0], Is.EqualTo(preview.Text));
                Assert.That(fake.Args[1], Is.EqualTo(directory));
                Assert.That(fake.Args[2], Is.EqualTo(ApprovalMode.ReadOnly));
                Assert.That(fake.Args[3], Is.Not.Empty);
                Assert.That(fake.Args[4], Is.EqualTo(120000L));
                Assert.That(output.Text, Does.Contain("fake reply"));
                approval = ApprovalMode.FullAccess;
                run.PerformClick();
                Assert.That(fake.Count, Is.EqualTo(1));
                approval = ApprovalMode.ReadOnly;
                workspace.RootPath += "2";
                Assert.That(context.CanRun, Is.False);
                workspace.RootPath = directory;
                scope = null;
                Assert.That(context.CanRun, Is.False);
                dialog.Close();
            }
        }

        private sealed class CommandClient : RealProxy
        {
            internal object[] Args;
            internal int Count;
            internal CommandClient() : base(typeof(IAppServerClient)) { }

            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                if (call.MethodName != "ExecuteCommandAsync")
                    return new ReturnMessage(new System.NotSupportedException(call.MethodName), call);
                Count++;
                Args = call.Args;
                var result = Task.FromResult(new AppServerCommandExecResult { StdOut = "fake reply" });
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }

        [Test]
        public void CodeLinesAreIndividuallyNavigable()
        {
            using (var form = new StructuredMessageViewerForm(new ChatHistoryItem { MarkdownText = "```cs\r\none\r\n  two\r\n```" }))
            {
                var box = form.Controls.OfType<RichTextBox>().Single();
                var line = System.Array.IndexOf(box.Lines, "one");
                Assert.That(line, Is.GreaterThanOrEqualTo(0));
                Assert.That(box.Lines[line + 1], Is.EqualTo("  two"));
                Assert.That(box.GetFirstCharIndexFromLine(line + 1), Is.GreaterThan(box.GetFirstCharIndexFromLine(line)));
                Assert.That(box.ReadOnly, Is.True);
                Assert.That(box.AccessibleName, Is.Not.Empty);
                Assert.That(box.TabIndex, Is.Zero);
            }
        }
    }
}
