using System.Drawing;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    public sealed class MessageSearchForm : DismissibleDialog
    {
        private readonly TextBox _keywordTextBox;
        private readonly bool _inMessage;
        private readonly Label _tip;

        public MessageSearchForm(string initialKeyword) : this(initialKeyword, false) { }

        internal MessageSearchForm(string initialKeyword, bool inMessage)
        {
            _inMessage = inMessage;
            Text = inMessage
                ? UiLocalization.Text("MessageSearchForm.InMessage", "Find")
                : UiLocalization.Text("MessageSearchForm.Title", "Find Messages");
            UiTheme.ApplyForm(this);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Padding = new Padding(UiTheme.OuterPadding);
            MinimumSize = new Size(440, inMessage ? 200 : 270);
            ClientSize = new Size(580, inMessage ? 160 : 230);

            var tip = _tip = UiControlFactory.CreateFillAutoSizeLabel(string.Empty);
            RefreshShortcutHint();
            tip.Margin = new Padding(0, 0, 0, UiTheme.ControlSpacing);
            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 2,
                TabIndex = 0,
                TabStop = false
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            var label = UiControlFactory.CreateFillAutoSizeLabel(UiLocalization.Text("MessageSearchForm.KeywordLabel", "Keyword"));
            label.TextAlign = ContentAlignment.MiddleLeft;
            _keywordTextBox = UiControlFactory.CreateFillTextBox(UiLocalization.Text("MessageSearchForm.Accessible.Keyword", "Keyword"), 0);
            _keywordTextBox.Text = initialKeyword ?? string.Empty;
            fields.Controls.Add(tip, 0, 0);
            fields.SetColumnSpan(tip, 2);
            fields.Controls.Add(label, 0, 1);
            fields.Controls.Add(_keywordTextBox, 1, 1);

            var next = UiControlFactory.CreateDialogButton(UiLocalization.Text("MessageSearchForm.FindNext", "Find &Next"),
                UiLocalization.Text("MessageSearchForm.Accessible.FindNext", "Find Next"), 0, UiGlyph.Search);
            var previous = UiControlFactory.CreateDialogButton(UiLocalization.Text("MessageSearchForm.FindPrevious", "Find &Previous"),
                UiLocalization.Text("MessageSearchForm.Accessible.FindPrevious", "Find Previous"), 1, UiGlyph.Search);
            next.Click += (s, e) => Submit(true);
            previous.Click += (s, e) => Submit(false);
            var bar = UiControlFactory.CreateDialogButtonBar();
            bar.Dock = DockStyle.Bottom;
            bar.TabIndex = 1;
            bar.Controls.AddRange(new Control[] { previous, next });
            Controls.AddRange(new Control[] { fields, bar });
            if (!inMessage)
            {
                var title = UiControlFactory.CreateFillAutoSizeLabel(UiLocalization.Text("MessageSearchForm.Header", "Find in current message list"));
                title.Dock = DockStyle.Top;
                title.Font = UiTheme.CreateUiFont(UiTheme.TitleFontSize, FontStyle.Bold);
                Controls.Add(title);
            }

            AcceptButton = next;
            ActiveControl = _keywordTextBox;
            Load += (s, e) => _keywordTextBox.SelectAll();
        }

        internal void RefreshShortcutHint()
        {
            _tip.Text = _inMessage
                ? UiLocalization.Text("MessageSearchForm.InMessageTip", "Enter finds the next match. Shift+Enter finds the previous match.")
                : UiLocalization.Text("MessageSearchForm.Tip",
                    "Enter a keyword. Press Enter for next match, Shift+Enter for previous match. Search only locates within the current list.");
        }

        public string SearchText => _inMessage ? _keywordTextBox.Text : _keywordTextBox.Text.Trim();

        public bool SearchForward { get; private set; } = true;

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_keywordTextBox.Focused && ShortcutRuntime.Matches("Find.Backwards", keyData, Keys.Shift | Keys.Enter))
            {
                Submit(false);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void Submit(bool forward)
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                MessageBox.Show(
                    this,
                    UiLocalization.Text("MessageSearchForm.EmptyKeyword", "Please enter a keyword to search."),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                _keywordTextBox.Focus();
                _keywordTextBox.SelectAll();
                return;
            }

            SearchForward = forward;
            DialogResult = DialogResult.OK;
        }
    }
}
