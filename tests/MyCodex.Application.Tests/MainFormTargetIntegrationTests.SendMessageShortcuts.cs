using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void MessageShortcutsRespectSendModeWithoutSendingAltEnter()
        {
            using (var fixture = new TargetFormFixture())
            using (var chat = new ChatWorkbenchControl(new ChatWorkbenchHostCallbacks
            {
                GetSendMessageShortcutMode = () => SendMessageShortcutMode.CtrlEnterNewLineEnterSend
            }))
            {
                var form = fixture.Form;
                FormTestDriver.SetField(form, "_appConfigSnapshot", new AppConfigSnapshot
                {
                    SendMessageShortcutMode = SendMessageShortcutMode.CtrlEnterNewLineEnterSend
                });
                var input = FormTestDriver.Field<Control>(form, "_inputBox");
                var alt = new KeyEventArgs(Keys.Alt | Keys.Enter);
                FormTestDriver.Invoke(form, "InputBox_KeyDown", input, alt);
                Assert.That(alt.SuppressKeyPress, Is.True);
                var sub = new KeyEventArgs(Keys.Alt | Keys.Enter);
                FormTestDriver.Invoke(chat, "InputTextBox_KeyDown", null, sub);
                Assert.That(sub.SuppressKeyPress, Is.True);
                var newline = new KeyEventArgs(Keys.Control | Keys.Enter);
                FormTestDriver.Invoke(form, "InputBox_KeyDown", input, newline);
                Assert.That(newline.SuppressKeyPress, Is.True);
                Assert.That(input.Text, Does.Contain("\n"));
            }
        }
    }
}
