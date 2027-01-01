using System;
using System.Drawing;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ShortcutCaptureForm : Form
    {
        private readonly ShortcutEntry _entry;
        private readonly string _prompt;
        internal Keys Recorded { get; private set; }

        internal ShortcutCaptureForm(ShortcutEntry entry)
        {
            _entry = entry;
            switch (entry.Kind)
            {
                case ShortcutKind.Access:
                    _prompt = UiLocalization.Text("Shortcuts.CaptureAccess", "Press Alt and a letter or number.");
                    break;
                case ShortcutKind.Menu:
                    _prompt = UiLocalization.Text("Shortcuts.CaptureMenu", "Press a letter or number to use when the menu is open.");
                    break;
                case ShortcutKind.Navigation:
                    _prompt = UiLocalization.Text("Shortcuts.CaptureNavigation", "Press a letter, number or comma. Shift reverses navigation.");
                    break;
                default:
                    _prompt = UiLocalization.Text("Shortcuts.CaptureCommand", "Press a key combination or function key.");
                    break;
            }
            Text = string.Format(UiLocalization.Text("Shortcuts.Capture", "Change shortcut · {0}"), entry.Name);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            ClientSize = new Size(510, 120);
            Padding = new Padding(UiTheme.OuterPadding);
            UiTheme.ApplyForm(this);
            string prompt = _prompt + " " + UiLocalization.Text("Shortcuts.Escape", "Press Esc to cancel.");
            var field = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
                AccessibleName = prompt, Text = prompt, ShortcutsEnabled = false };
            UiTheme.ApplyTextBox(field, false, true);
            Controls.Add(field);
            var cancel = new Button { Text = UiLocalization.Text("Shortcuts.Cancel", "&Cancel"), Dock = DockStyle.Bottom,
                DialogResult = DialogResult.Cancel, UseMnemonic = false };
            cancel.Text = UiLocalization.WithoutMnemonic(cancel.Text);
            UiTheme.ApplyButton(cancel, UiGlyph.Cancel);
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            if (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.F4))
            {
                DialogResult = DialogResult.Cancel;
                return true;
            }
            if (key == Keys.Tab || CancelButton == ActiveControl)
                return base.ProcessCmdKey(ref msg, keyData);
            if (key == Keys.ControlKey || key == Keys.Menu || key == Keys.ShiftKey || key == Keys.LWin || key == Keys.RWin)
                return true;
            if (!_entry.Accepts(keyData) || MainWindowHotKeyShortcut.IsWindowsKeyPressed())
            {
                MessageBox.Show(this, _prompt, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            Recorded = keyData;
            DialogResult = DialogResult.OK;
            return true;
        }
    }
}
