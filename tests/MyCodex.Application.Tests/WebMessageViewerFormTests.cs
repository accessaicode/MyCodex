using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class WebMessageViewerFormTests
    {
        [Test]
        public void Constructor_KeepsWebViewOutOfTabOrderUntilContentLoads()
        {
            using (var form = new WebMessageViewerForm(new ChatHistoryItem { MarkdownText = "# Title" }))
            {
                var webView = FormTestDriver.Field<Control>(form, "_webView");

                Assert.That(webView.TabStop, Is.False);
            }
        }

        [Test]
        public void Escape_AfterLoadLetsWebViewDismissItsContextMenuFirst()
        {
            using (var form = new WebMessageViewerForm(new ChatHistoryItem()))
            {
                FormTestDriver.SetField(form, "_documentLoaded", true);
                var webView = FormTestDriver.Field<Control>(form, "_webView");
                var escape = new KeyEventArgs(Keys.Escape);

                FormTestDriver.Invoke(webView, "OnKeyDown", escape);

                Assert.That(escape.Handled, Is.False);
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.Escape), Is.False);
                Assert.That(form.IsDisposed, Is.False);
            }
        }

        [Test]
        public void Escape_BeforeLoadStillClosesViewer()
        {
            using (var form = new WebMessageViewerForm(new ChatHistoryItem()))
            {
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.Escape), Is.True);
                Assert.That(form.IsDisposed, Is.True);
            }
        }

        [Test]
        public void BuildInitialContentFocusScript_ResetsDocumentPositionBeforeFocusingContent()
        {
            var script = FormTestDriver.InvokeStatic<string>(typeof(WebMessageViewerForm), "BuildInitialContentFocusScript");

            Assert.That(script, Does.Contain("window.scrollTo(0,0);"));
            Assert.That(script, Does.Contain("selection.removeAllRanges();"));
            Assert.That(script, Does.Contain("content.focus"));
        }
    }
}
