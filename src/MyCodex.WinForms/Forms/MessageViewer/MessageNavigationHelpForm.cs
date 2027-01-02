using System.Drawing;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageNavigationHelpForm : DismissibleDialog
    {
        private readonly TextBox _body;

        internal MessageNavigationHelpForm()
        {
            Text = UiLocalization.Text("MessageText.HelpTitle", "Single-key navigation help");
            UiTheme.ApplyForm(this);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(720, 520);
            MinimumSize = new Size(440, 280);
            Padding = new Padding(UiTheme.OuterPadding);

            var body = _body = UiControlFactory.CreateFillTextBox(UiLocalization.Text("MessageText.Shortcuts", "Keyboard shortcuts"), 0);
            body.Multiline = true;
            body.ReadOnly = true;
            body.WordWrap = false;
            body.ScrollBars = ScrollBars.Both;
            body.Text = ShortcutHint;

            var caption = UiLocalization.Text("MessageText.Close", "&Close");
            var close = UiControlFactory.CreateDialogButton(caption, UiLocalization.WithoutMnemonic(caption),
                0, UiGlyph.Cancel, DialogResult.Cancel);
            var bar = UiControlFactory.CreateDialogButtonBar();
            bar.Dock = DockStyle.Bottom;
            bar.TabIndex = 1;
            bar.Controls.Add(close);
            Controls.AddRange(new Control[] { body, bar });
            CancelButton = close;
            // Set an empty selection before first focus so the reader never encounters a selected page.
            Load += (s, e) => TextBoxCaretHelper.MoveToStart(body);
            ActiveControl = body;
        }

        private static string ShortcutHint => UiLocalization.Text("MessageText.Help",
                "In the message, press a key to move forward. Add Shift to go back.\r\n" +
                "H  Heading\r\n" +
                "1 to 6  Heading at that level, using the main keyboard\r\n" +
                "P  Paragraph\r\n" +
                "Q  Quote\r\n" +
                "K  Link\r\n" +
                "F  File or folder\r\n" +
                "G  Image\r\n" +
                "C  Code block\r\n" +
                "J  Command\r\n" +
                "T  Table\r\n" +
                "L  List\r\n" +
                "I  List item\r\n" +
                "X  Task\r\n" +
                "S  Separator\r\n" +
                "Comma  Leave the current list, quote, table or code block\r\n" +
                "Shift+comma  Return to the start of the block\r\n" +
                "Enter  Open a link, locate a file, copy a block or review a command\r\n" +
                "Ctrl+C  Copy selected text, or the current code or image if nothing is selected\r\n" +
                "Ctrl+F  Find. Enter finds the next match, Shift+Enter the previous.\r\n" +
                "Ctrl+G  Find next\r\n" +
                "Ctrl+Shift+G  Find previous\r\n" +
                "Apps or Shift+F10  Open the actions menu\r\n" +
                "F1  Open this help\r\n" +
                "Esc  Close the current window");

        internal void RefreshShortcutHint()
        {
            TextBoxCaretHelper.SetTextPreservingSelection(_body, ShortcutHint);
        }
    }
}
