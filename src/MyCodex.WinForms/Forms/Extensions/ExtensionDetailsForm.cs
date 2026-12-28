using System;
using System.Drawing;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    /// <summary>Read-only details of a Skill or an MCP server, focused on the text so it reads at once.</summary>
    internal sealed class ExtensionDetailsForm : DismissibleDialog
    {
        private readonly TextBox _detailTextBox;

        public ExtensionDetailsForm(string title, string headerText, string detailText, string detailsAccessibleName)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(840, 620);
            Size = new Size(980, 760);
            ShowInTaskbar = false;
            KeyPreview = true;
            UiTheme.ApplyForm(this);

            var headerLabel = new Label
            {
                Text = headerText,
                Dock = DockStyle.Fill,
                Height = 34,
                Font = UiTheme.CreateUiFont(UiTheme.TitleFontSize, FontStyle.Bold),
                ForeColor = UiTheme.TextColor,
                TextAlign = ContentAlignment.MiddleLeft,
                TabStop = false
            };

            _detailTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                AccessibleName = detailsAccessibleName,
                TabIndex = 0,
                Text = detailText ?? string.Empty
            };
            UiTheme.ApplyTextBox(_detailTextBox, true, true);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.WindowBackColor,
                Padding = new Padding(UiTheme.OuterPadding),
                TabStop = false
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.Controls.Add(headerLabel, 0, 0);
            root.Controls.Add(_detailTextBox, 0, 1);

            Controls.Add(root);
            Shown += ExtensionDetailsForm_Shown;
        }

        private void ExtensionDetailsForm_Shown(object sender, EventArgs e)
        {
            _detailTextBox.Focus();
            TextBoxCaretHelper.MoveToStart(_detailTextBox);
        }
    }
}
