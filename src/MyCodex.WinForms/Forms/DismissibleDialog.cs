using System.Windows.Forms;

namespace MyCodex.WinForms.Forms
{
    public abstract class DismissibleDialog : Form
    {
        protected virtual bool CanCloseOnEscape => true;

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Escape)
                return base.ProcessDialogKey(keyData);

            if (CanCloseOnEscape)
                Close();
            return true;
        }
    }
}
