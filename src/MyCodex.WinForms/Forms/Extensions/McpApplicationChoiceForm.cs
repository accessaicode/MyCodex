using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class McpApplicationChoice
    {
        internal McpApplicationChoice(string id, string label, bool selected)
        {
            Id = id;
            Label = label;
            Selected = selected;
        }

        internal string Id { get; }
        internal string Label { get; }
        internal bool Selected { get; }
    }

    /// <summary>
    /// One check box per application, and optionally a second group under its own prompt; the caller decides what
    /// checking one means.
    /// </summary>
    internal sealed class McpApplicationChoiceForm : Form
    {
        private readonly List<KeyValuePair<string, CheckBox>> _checkBoxes = new List<KeyValuePair<string, CheckBox>>();
        private readonly List<KeyValuePair<string, CheckBox>> _secondaryCheckBoxes = new List<KeyValuePair<string, CheckBox>>();

        internal McpApplicationChoiceForm(string title, string prompt, IEnumerable<McpApplicationChoice> choices,
            string secondaryPrompt = null, IEnumerable<McpApplicationChoice> secondaryChoices = null)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            MinimumSize = new Size(460, 300);
            Size = new Size(560, 380);
            UiTheme.ApplyForm(this);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.WindowBackColor,
                Padding = new Padding(UiTheme.OuterPadding),
                TabStop = false
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var promptLabel = UiControlFactory.CreateFillAutoSizeLabel(prompt);
            promptLabel.Margin = new Padding(0, 0, 0, 8);

            var list = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = UiTheme.WindowBackColor,
                TabStop = false,
                TabIndex = 0
            };
            var tabIndex = 0;
            AddCheckBoxes(list, choices, _checkBoxes, ref tabIndex);
            var secondary = (secondaryChoices ?? Enumerable.Empty<McpApplicationChoice>()).ToList();
            if (secondary.Count > 0)
            {
                var secondaryLabel = UiControlFactory.CreateFillAutoSizeLabel(secondaryPrompt);
                secondaryLabel.Margin = new Padding(0, 16, 0, 4);
                list.Controls.Add(secondaryLabel);
                AddCheckBoxes(list, secondary, _secondaryCheckBoxes, ref tabIndex);
            }

            var okButton = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("McpApplicationChoiceForm.Button.Ok", "&OK"),
                UiLocalization.Text("McpApplicationChoiceForm.Accessible.Ok", "OK"),
                1, UiGlyph.Ok, DialogResult.OK);
            var cancelButton = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("McpApplicationChoiceForm.Button.Cancel", "&Cancel"),
                UiLocalization.Text("McpApplicationChoiceForm.Accessible.Cancel", "Cancel"),
                2, UiGlyph.Cancel, DialogResult.Cancel);
            var footer = UiControlFactory.CreateDialogButtonBar(UiTheme.WindowBackColor);
            footer.TabIndex = 1;
            footer.Controls.Add(cancelButton);
            footer.Controls.Add(okButton);

            root.Controls.Add(promptLabel, 0, 0);
            root.Controls.Add(list, 0, 1);
            root.Controls.Add(footer, 0, 2);
            Controls.Add(root);
            AcceptButton = okButton;
            CancelButton = cancelButton;
            Shown += (sender, e) => _checkBoxes.FirstOrDefault().Value?.Focus();
        }

        /// <summary>Application id to whether its box is checked.</summary>
        internal Dictionary<string, bool> Choices => ToChoices(_checkBoxes);

        /// <summary>The second group, application id to whether its box is checked.</summary>
        internal Dictionary<string, bool> SecondaryChoices => ToChoices(_secondaryCheckBoxes);

        private static Dictionary<string, bool> ToChoices(IEnumerable<KeyValuePair<string, CheckBox>> boxes)
        {
            return boxes.ToDictionary(item => item.Key, item => item.Value.Checked, StringComparer.Ordinal);
        }

        private static void AddCheckBoxes(Control parent, IEnumerable<McpApplicationChoice> choices,
            List<KeyValuePair<string, CheckBox>> boxes, ref int tabIndex)
        {
            foreach (var choice in choices ?? Enumerable.Empty<McpApplicationChoice>())
            {
                var checkBox = new ThemedCheckBox
                {
                    Text = choice.Label,
                    AccessibleName = choice.Label,
                    Checked = choice.Selected,
                    AutoSize = true,
                    UseMnemonic = false,
                    TabIndex = tabIndex++
                };
                UiTheme.ApplyCheckBox(checkBox);
                parent.Controls.Add(checkBox);
                boxes.Add(new KeyValuePair<string, CheckBox>(choice.Id, checkBox));
            }
        }
    }
}
