using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Controls
{
    internal static class MessageClipboard
    {
        private const int ClipboardCannotOpen = unchecked((int)0x800401D0);

        internal static bool Copy(IWin32Window owner, string text)
        {
            return Copy(() => Clipboard.SetText(text, TextDataFormat.UnicodeText),
                () => MessageBox.Show(owner,
                    UiLocalization.Text("MessageClipboard.Busy", "The clipboard is in use. Retry copying?"),
                    "MyCodex", MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) == DialogResult.Retry);
        }

        internal static bool Copy(Action writeText, Func<bool> askToRetry)
        {
            while (true)
            {
                try
                {
                    writeText();
                    return true;
                }
                catch (ExternalException ex) when (ex.ErrorCode == ClipboardCannotOpen)
                {
                    if (!askToRetry())
                    {
                        return false;
                    }
                }
            }
        }
    }
}
