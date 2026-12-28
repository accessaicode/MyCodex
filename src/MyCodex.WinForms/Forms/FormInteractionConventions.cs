using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal static class FormInteractionConventions
    {
        internal static bool ConfirmPermanentDeletion(Form owner, string message)
        {
            return !owner.IsDisposed && !owner.Disposing &&
                MessageBox.Show(owner, message, AppConstants.AppName, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal static void RestoreDialogFocus(Form form, Control target)
        {
            if (form.IsDisposed || form.Disposing || !form.IsHandleCreated ||
                form.DialogResult != DialogResult.None || !target.CanSelect)
                return;

            // Disabling all actions can leave ActiveControl set without keyboard focus.
            // Restore focus only within this thread's active window. The desktop may belong to another app.
            if (GetActiveWindow() == form.Handle)
                target.Focus();
            else
                form.ActiveControl = target;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        internal static void ConfigureRefreshButton(Button button, bool keepTabStop = false)
        {
            if (button == null)
            {
                return;
            }

            button.TabStop = keepTabStop;
        }

        internal static void SpeakRefresh(IScreenReaderService screenReaderService)
        {
            if (screenReaderService == null)
            {
                return;
            }

            screenReaderService.Speak(
                UiLocalization.Text("Common.Action.Refresh", "Refresh"),
                true,
                false,
                true);
        }
    }
}
