using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Helpers;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    public class ToolUserInputForm : Form
    {
        private readonly List<QuestionEditor> _editors;
        private readonly Button _okButton;
        private readonly Button _cancelButton;
        private readonly AccessibleStaticTextControl _promptControl;

        public ToolUserInputForm(IReadOnlyList<AppServerToolUserInputQuestion> questions)
            : this(questions, null, null)
        {
        }

        public ToolUserInputForm(IReadOnlyList<AppServerToolUserInputQuestion> questions, string title, string headerText)
            : this(questions, title, headerText, null)
        {
        }

        /// <param name="requesterName">The subagent that asked; it is named in the title and the prompt.</param>
        internal ToolUserInputForm(IReadOnlyList<AppServerToolUserInputQuestion> questions, string title, string headerText,
            string requesterName)
        {
            if (questions == null)
            {
                throw new ArgumentNullException(nameof(questions));
            }

            _editors = new List<QuestionEditor>();

            Text = string.IsNullOrWhiteSpace(title)
                ? UiLocalization.Text("ToolUserInputForm.Title", "Plan Mode")
                : title;
            if (!string.IsNullOrWhiteSpace(requesterName)) Text += " - " + SubAgentDisplayPlanner.BuildRequesterLabel(requesterName);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(620, 420);
            Size = new Size(760, 560);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(12),
                TabStop = false
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var hasPrompt = !string.IsNullOrWhiteSpace(headerText);
            var prompt = SubAgentDisplayPlanner.WithRequester(requesterName, hasPrompt
                ? headerText
                : UiLocalization.Text("ToolUserInputForm.Header", "The tool needs additional input before it can continue."));
            if (hasPrompt)
            {
                UiTheme.ApplyForm(this);
                _promptControl = CreatePrompt(prompt, 0);
                _promptControl.Dock = DockStyle.Top;
                var viewport = new Panel
                {
                    Dock = DockStyle.Top,
                    AutoScroll = true,
                    TabStop = false,
                    Margin = _promptControl.Margin
                };
                viewport.Controls.Add(_promptControl);
                root.SizeChanged += delegate
                {
                    var width = Math.Max(1, root.DisplayRectangle.Width);
                    var height = _promptControl.GetPreferredSize(new Size(width, 0)).Height;
                    viewport.Height = Math.Min(height, root.ClientSize.Height / 2);
                };
                root.Controls.Add(viewport, 0, 0);
            }
            else
            {
                root.Controls.Add(new Label
                {
                    Text = prompt,
                    AccessibleName = UiLocalization.Text("ToolUserInputForm.Accessible.Header", "Prompt"),
                    AutoSize = true,
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 0, 0, 8),
                    TabStop = false
                }, 0, 0);
            }

            var scrollPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                MinimumSize = new Size(0, 120),
                TabStop = false
            };

            for (var i = 0; i < questions.Count; i++)
            {
                var editor = new QuestionEditor(questions[i], 10 + (i * 100));
                _editors.Add(editor);
                scrollPanel.Controls.Add(editor.Container);
                editor.Container.BringToFront();
            }

            var buttonPanel = UiControlFactory.CreateDialogButtonBar();

            _okButton = new Button
            {
                Text = UiLocalization.Text("ToolUserInputForm.Button.OK", "&OK"),
                AccessibleName = UiLocalization.Text("ToolUserInputForm.Accessible.OK", "OK"),
                AutoSize = true,
                TabIndex = 2000
            };
            _okButton.Click += OkButton_Click;

            _cancelButton = new Button
            {
                Text = UiLocalization.Text("ToolUserInputForm.Button.Cancel", "&Cancel"),
                AccessibleName = UiLocalization.Text("ToolUserInputForm.Accessible.Cancel", "Cancel"),
                AutoSize = true,
                TabIndex = 2001,
                DialogResult = DialogResult.Cancel
            };
            UiTheme.ApplyButtonSurface(_okButton);
            UiTheme.ApplyButtonSurface(_cancelButton);

            buttonPanel.Controls.Add(_cancelButton);
            buttonPanel.Controls.Add(_okButton);

            root.Controls.Add(scrollPanel, 0, 1);
            root.Controls.Add(buttonPanel, 0, 2);

            Controls.Add(root);

            AcceptButton = _okButton;
            CancelButton = _cancelButton;
        }

        public Dictionary<string, string[]> Answers { get; private set; }

        public bool WasExternallyResolved { get; private set; }

        public void CloseAsExternallyResolved()
        {
            WasExternallyResolved = true;
            DialogResult = DialogResult.Abort;
            Close();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_promptControl != null)
            {
                _promptControl.Focus();
                return;
            }
            if (_editors.Count > 0)
            {
                _editors[0].Focus();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var text = ActiveControl as AccessibleStaticTextControl;
            var viewport = text?.Parent as Panel;
            while (viewport != null && !viewport.AutoScroll)
            {
                viewport = viewport.Parent as Panel;
            }

            if (viewport == null || !viewport.VerticalScroll.Visible || text.Height <= viewport.ClientSize.Height)
            {
                return base.ProcessCmdKey(ref msg, keyData);
            }

            var top = -viewport.AutoScrollPosition.Y;
            var first = top + viewport.PointToClient(text.PointToScreen(Point.Empty)).Y;
            var last = first + text.Height - viewport.ClientSize.Height;
            switch (keyData)
            {
                case Keys.Up: top -= text.Font.Height; break;
                case Keys.Down: top += text.Font.Height; break;
                case Keys.PageUp: top -= viewport.ClientSize.Height; break;
                case Keys.PageDown: top += viewport.ClientSize.Height; break;
                case Keys.Home: top = first; break;
                case Keys.End: top = last; break;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }

            viewport.AutoScrollPosition = new Point(0, Math.Max(first, Math.Min(last, top)));
            return true;
        }

        private void OkButton_Click(object sender, EventArgs e)
        {
            var answers = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var editor in _editors)
            {
                string errorMessage;
                string[] values;
                if (!editor.TryGetAnswers(out values, out errorMessage))
                {
                    MessageBox.Show(this, errorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    editor.Focus();
                    return;
                }

                if (values != null)
                {
                    answers[editor.QuestionId] = values;
                }
            }

            Answers = answers;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static AccessibleStaticTextControl CreatePrompt(string text, int tabIndex)
        {
            return new AccessibleStaticTextControl
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Text = text,
                AccessibleName = text,
                BackColor = UiTheme.WindowBackColor,
                ForeColor = UiTheme.TextColor,
                TabIndex = tabIndex,
                Margin = new Padding(0, 0, 0, 8)
            };
        }

        private sealed class QuestionEditor
        {
            private readonly AppServerToolUserInputQuestion _question;
            private readonly AccessibleStaticTextControl _descriptionControl;
            private readonly ComboBox _optionComboBox;
            private readonly TextBox _textBox;

            public QuestionEditor(AppServerToolUserInputQuestion question, int tabIndex)
            {
                _question = question ?? throw new ArgumentNullException(nameof(question));

                Container = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    ColumnCount = 1,
                    RowCount = 5,
                    Padding = new Padding(0, 0, 0, 10),
                    TabIndex = tabIndex,
                    TabStop = false
                };
                Container.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                for (var row = 0; row < Container.RowCount; row++)
                {
                    Container.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }

                var title = string.IsNullOrWhiteSpace(question.Header)
                    ? UiLocalization.Text("ToolUserInputForm.Question.DefaultHeader", "Input")
                    : question.Header;
                var questionText = string.IsNullOrWhiteSpace(question.Question) ? title : question.Question;
                var showHeader = !string.IsNullOrWhiteSpace(question.Header) &&
                    !string.Equals(question.Header.Trim(), questionText.Trim(), StringComparison.Ordinal);

                if (showHeader)
                {
                    var headerLabel = CreateTextLabel(question.Header.Trim(), new Padding(0, 0, 0, 3));
                    Container.Controls.Add(headerLabel, 0, 0);
                }

                var questionLabel = CreateTextLabel(questionText, new Padding(0, 0, 0, 6));
                Container.Controls.Add(questionLabel, 0, 1);

                var description = TextValueHelper.TrimToNull(question.Description);
                if (description != null)
                {
                    _descriptionControl = CreatePrompt(description, tabIndex++);
                    Container.Controls.Add(_descriptionControl, 0, 2);
                }

                var optionItems = BuildOptionItems(question);
                var hasOptionPicker = optionItems.Count > 0;
                if (hasOptionPicker)
                {
                    _optionComboBox = UiControlFactory.CreateDropDownList(questionText, tabIndex++, DockStyle.Top);
                    _optionComboBox.AutoSize = true;
                    _optionComboBox.SelectedIndexChanged += OptionComboBox_SelectedIndexChanged;

                    foreach (var option in optionItems)
                    {
                        _optionComboBox.Items.Add(option);
                    }

                    Container.Controls.Add(_optionComboBox, 0, 3);
                }

                _textBox = new TextBox
                {
                    Dock = DockStyle.Top,
                    AccessibleName = questionText,
                    UseSystemPasswordChar = question.IsSecret,
                    Visible = !hasOptionPicker,
                    Enabled = !hasOptionPicker,
                    TabIndex = tabIndex
                };
                Container.Controls.Add(_textBox, 0, 4);

                if (_optionComboBox != null && _optionComboBox.Items.Count > 0)
                {
                    _optionComboBox.SelectedIndex = 0;
                }
            }

            public TableLayoutPanel Container { get; }

            public string QuestionId
            {
                get { return _question.Id; }
            }

            public void Focus()
            {
                if (_descriptionControl != null)
                {
                    _descriptionControl.Focus();
                    return;
                }

                if (_optionComboBox != null)
                {
                    _optionComboBox.Focus();
                    return;
                }

                _textBox.Focus();
            }

            public bool TryGetAnswers(out string[] answers, out string errorMessage)
            {
                if (_optionComboBox != null)
                {
                    var selected = _optionComboBox.SelectedItem as OptionItem;
                    if (selected != null && selected.IsNotSet)
                    {
                        answers = null;
                        errorMessage = null;
                        return true;
                    }

                    if (selected == null)
                    {
                        answers = null;
                        errorMessage = UiLocalization.Text("ToolUserInputForm.Error.CompleteAll", "Please complete all input items first.");
                        return false;
                    }

                    return TryBuildOptionAnswer(selected, out answers, out errorMessage);
                }

                var value = (_textBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(value) && _question.IsOptional)
                {
                    answers = null;
                    errorMessage = null;
                    return true;
                }

                if (string.IsNullOrWhiteSpace(value))
                {
                    answers = null;
                    errorMessage = UiLocalization.Text("ToolUserInputForm.Error.CompleteAll", "Please complete all input items first.");
                    return false;
                }

                answers = new[] { value };
                errorMessage = null;
                return true;
            }

            private static List<OptionItem> BuildOptionItems(AppServerToolUserInputQuestion question)
            {
                var items = new List<OptionItem>();
                if (question.IsOptional && question.Options != null && question.Options.Count > 0)
                {
                    // Listed first so an optional choice is never submitted on the user's behalf.
                    items.Add(OptionItem.CreateNotSet(UiLocalization.Text("ToolUserInputForm.Option.NotSet", "(Not set)")));
                }

                if (question.Options != null)
                {
                    foreach (var option in question.Options)
                    {
                        if (option == null)
                        {
                            continue;
                        }

                        items.Add(new OptionItem(option.Label, option.Value, option.Description, false));
                    }
                }

                if (question.IsOther)
                {
                    items.Add(new OptionItem(
                        UiLocalization.Text("ToolUserInputForm.Option.Other", "Other"),
                        null,
                        UiLocalization.Text("ToolUserInputForm.Option.OtherDescription", "Manually enter another value."),
                        true));
                }

                return items;
            }

            private bool TryBuildOptionAnswer(OptionItem selected, out string[] answers, out string errorMessage)
            {
                if (selected.IsOther)
                {
                    var customValue = (_textBox.Text ?? string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(customValue))
                    {
                        answers = null;
                        errorMessage = UiLocalization.Text("ToolUserInputForm.Error.OtherRequired", "Please enter a value for Other.");
                        return false;
                    }

                    answers = new[] { customValue };
                    errorMessage = null;
                    return true;
                }

                answers = new[] { string.IsNullOrWhiteSpace(selected.Value) ? selected.Label : selected.Value };
                errorMessage = null;
                return true;
            }

            private void OptionComboBox_SelectedIndexChanged(object sender, EventArgs e)
            {
                UpdateSelectedOption(_optionComboBox.SelectedItem as OptionItem);
            }

            private void UpdateSelectedOption(OptionItem selected)
            {
                if (selected == null)
                {
                    _textBox.Visible = false;
                    _textBox.Enabled = false;
                    return;
                }

                var requiresOther = selected.IsOther;
                _textBox.Visible = requiresOther;
                _textBox.Enabled = requiresOther;
                _textBox.AccessibleName = requiresOther
                    ? UiLocalization.Text("ToolUserInputForm.Accessible.OtherInput", "New idea")
                    : _question.Question;
                if (!requiresOther)
                {
                    _textBox.Text = string.Empty;
                }
            }

            private static Label CreateTextLabel(string text, Padding margin)
            {
                return new Label
                {
                    Text = text,
                    AutoSize = true,
                    Dock = DockStyle.Fill,
                    MaximumSize = new Size(720, 0),
                    Margin = margin,
                    TabStop = false,
                    UseMnemonic = false
                };
            }

            private sealed class OptionItem
            {
                public OptionItem(string label, string value, string description, bool isOther)
                {
                    Label = label ?? string.Empty;
                    Value = value;
                    Description = description ?? string.Empty;
                    IsOther = isOther;
                }

                public string Label { get; }

                public string Value { get; }

                public string Description { get; }

                public bool IsOther { get; }

                public bool IsNotSet { get; private set; }

                public static OptionItem CreateNotSet(string label)
                {
                    return new OptionItem(label, null, null, false) { IsNotSet = true };
                }

                public override string ToString()
                {
                    if (!string.IsNullOrWhiteSpace(Description))
                    {
                        return Label + " - " + Description;
                    }

                    return Label;
                }
            }
        }
    }
}
