using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Helpers;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    public class ScreenReaderSettingsForm : Form
    {
        private readonly ComboBox _providerComboBox;
        private readonly CheckBox _manualBrowseMainChannelCheckBox;
        private readonly TextBox _independentChannelNameTextBox;
        private readonly TextBox _descriptionTextBox;
        private readonly Button _okButton;
        private readonly Button _cancelButton;

        public ScreenReaderSettingsForm(
            ScreenReaderProviderKind selectedProvider,
            bool manualBrowseUseReaderMainChannel,
            string independentChannelName)
            : this(selectedProvider, manualBrowseUseReaderMainChannel, independentChannelName, true)
        {
        }

        internal ScreenReaderSettingsForm(
            ScreenReaderProviderKind selectedProvider,
            bool manualBrowseUseReaderMainChannel,
            string independentChannelName,
            bool showDialogButtons)
        {
            Text = UiLocalization.Text("ScreenReaderSettingsForm.Title", "Screen Reader Settings");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(560, 360);
            Size = new Size(620, 420);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            UiTheme.ApplyForm(this);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                BackColor = UiTheme.WindowBackColor,
                Padding = new Padding(UiTheme.OuterPadding),
                TabStop = false
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var providerLabel = new Label
            {
                Text = UiLocalization.Text("ScreenReaderSettingsForm.Label.Provider", "Screen Reader Interface"),
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.Provider", "Screen Reader Interface"),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 8, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                TabStop = false
            };
            UiTheme.ApplyLabel(providerLabel, true);

            var optionLabel = new Label
            {
                Text = UiLocalization.Text("ScreenReaderSettingsForm.Label.ManualBrowse", "Manual Browse"),
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.ManualBrowse", "Manual Browse"),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 8, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                TabStop = false
            };
            UiTheme.ApplyLabel(optionLabel, true);

            var channelNameLabel = new Label
            {
                Text = UiLocalization.Text("ScreenReaderSettingsForm.Label.IndependentChannelName", "Independent Channel Name"),
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.IndependentChannelName", "Independent Channel Name"),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 8, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                TabStop = false
            };
            UiTheme.ApplyLabel(channelNameLabel, true);

            var descriptionLabel = new Label
            {
                Text = UiLocalization.Text("ScreenReaderSettingsForm.Label.Description", "Description"),
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.Description", "Description"),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 8, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                TabStop = false
            };
            UiTheme.ApplyLabel(descriptionLabel, true);

            _providerComboBox = new ThemedComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.Provider", "Screen Reader Interface"),
                TabIndex = 0
            };
            UiTheme.ApplyComboBox(_providerComboBox);
            _providerComboBox.Items.Add(new ProviderItem(ScreenReaderProviderKind.Auto, UiLocalization.Text("ScreenReaderSettingsForm.Provider.Auto", "Auto")));
            _providerComboBox.Items.Add(new ProviderItem(ScreenReaderProviderKind.BaoYiWebApi, UiLocalization.Text("ScreenReaderSettingsForm.Provider.BaoYiWebApi", "BaoYi YueTing")));
            _providerComboBox.Items.Add(new ProviderItem(ScreenReaderProviderKind.Zdsr, UiLocalization.Text("ScreenReaderSettingsForm.Provider.Zdsr", "ZDSR")));
            _providerComboBox.Items.Add(new ProviderItem(ScreenReaderProviderKind.Nvda, UiLocalization.Text("ScreenReaderSettingsForm.Provider.Nvda", "NVDA")));

            _manualBrowseMainChannelCheckBox = new ThemedCheckBox
            {
                AutoSize = true,
                Text = UiLocalization.Text("ScreenReaderSettingsForm.Option.ManualBrowseUseMainChannel", "Manual browse uses screen reader main channel (supported interfaces only)(&M)"),
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.ManualBrowseUseMainChannel", "Manual browse uses screen reader main channel"),
                Margin = new Padding(0, 6, 0, 6),
                TabIndex = 1
            };
            UiTheme.ApplyCheckBox(_manualBrowseMainChannelCheckBox);

            _independentChannelNameTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.IndependentChannelName", "Independent Channel Name"),
                TabIndex = 2
            };
            UiTheme.ApplyTextBox(_independentChannelNameTextBox, false, false);

            _descriptionTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                AccessibleName = UiLocalization.Text("ScreenReaderSettingsForm.Accessible.Description", "Description"),
                TabIndex = 3
            };
            UiTheme.ApplyTextBox(_descriptionTextBox, false, true);

            _okButton = new Button
            {
                Text = UiLocalization.Text("Common.OK", "&OK"),
                AccessibleName = UiLocalization.Text("Common.Accessible.OK", "OK"),
                AutoSize = true,
                TabIndex = 4
            };
            UiTheme.ApplyDialogButton(_okButton, UiGlyph.Ok);
            _okButton.Click += OkButton_Click;

            _cancelButton = new Button
            {
                Text = UiLocalization.Text("Common.Cancel", "&Cancel"),
                AccessibleName = UiLocalization.Text("Common.Accessible.Cancel", "Cancel"),
                AutoSize = true,
                TabIndex = 5,
                DialogResult = DialogResult.Cancel
            };
            UiTheme.ApplyDialogButton(_cancelButton, UiGlyph.Cancel);

            var buttonPanel = UiControlFactory.CreateDialogButtonBar();
            buttonPanel.Controls.Add(_cancelButton);
            buttonPanel.Controls.Add(_okButton);
            buttonPanel.Visible = showDialogButtons;

            root.Controls.Add(providerLabel, 0, 0);
            root.Controls.Add(_providerComboBox, 1, 0);
            root.Controls.Add(optionLabel, 0, 1);
            root.Controls.Add(_manualBrowseMainChannelCheckBox, 1, 1);
            root.Controls.Add(channelNameLabel, 0, 2);
            root.Controls.Add(_independentChannelNameTextBox, 1, 2);
            root.Controls.Add(descriptionLabel, 0, 3);
            root.Controls.Add(_descriptionTextBox, 1, 3);
            root.Controls.Add(buttonPanel, 0, 4);
            root.SetColumnSpan(buttonPanel, 2);

            Controls.Add(root);
            AcceptButton = _okButton;
            CancelButton = _cancelButton;

            SelectProvider(selectedProvider);
            _manualBrowseMainChannelCheckBox.Checked = manualBrowseUseReaderMainChannel;
            _independentChannelNameTextBox.Text = independentChannelName ?? string.Empty;
            _providerComboBox.SelectedIndexChanged += ProviderComboBox_SelectedIndexChanged;
            UpdateDescription();
        }

        public ScreenReaderProviderKind SelectedProvider { get; private set; }

        public bool ManualBrowseUseReaderMainChannel { get; private set; }

        public string ScreenReaderIndependentChannelName { get; private set; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _providerComboBox.Focus();
        }

        private void ProviderComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateDescription();
        }

        private void UpdateDescription()
        {
            var provider = GetSelectedProvider();
            var supportsChannels = provider != ScreenReaderProviderKind.Nvda;
            _manualBrowseMainChannelCheckBox.Enabled = supportsChannels;
            _independentChannelNameTextBox.Enabled = supportsChannels;
            if (!_manualBrowseMainChannelCheckBox.Enabled)
            {
                _manualBrowseMainChannelCheckBox.Checked = false;
            }

            TextBoxCaretHelper.SetTextAndMoveToStart(_descriptionTextBox, BuildDescription(provider));
        }

        internal void RefreshShortcutHint()
        {
            TextBoxCaretHelper.SetTextPreservingSelection(_descriptionTextBox, BuildDescription(GetSelectedProvider()));
        }

        private string BuildDescription(ScreenReaderProviderKind provider)
        {
            var builder = new StringBuilder();
            builder.AppendLine(
                string.Format(
                    UiLocalization.Text("ScreenReaderSettingsForm.Description.CurrentProvider", "Current interface: {0}"),
                    _providerComboBox.SelectedItem));
            builder.AppendLine();
            builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.ProviderGuideTitle", "Interface details:"));
            switch (provider)
            {
                case ScreenReaderProviderKind.BaoYiWebApi:
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.BaoYiWebApi.Line1", "BaoYi YueTing uses its local Web API at 127.0.0.1:26609."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.BaoYiWebApi.Line2", "Automatic reading uses the independent channel."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.BaoYiWebApi.Line3", "Select the main channel option above to use it for manual browsing."));
                    break;
                case ScreenReaderProviderKind.Zdsr:
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Zdsr.Line1", "ZDSR uses the updated API with main and independent channel support."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Zdsr.Line2", "Automatic reading uses the configured independent channel by default."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Zdsr.Line3", "Manual browse can use the main screen reader channel when the option above is checked."));
                    break;
                case ScreenReaderProviderKind.Nvda:
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Nvda.Line1", "NVDA currently works in single-channel mode."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Nvda.Line2", "Automatic reading and manual browse share the same channel."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Nvda.Line3", "Main and independent channel settings do not apply to NVDA."));
                    break;
                default:
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Auto.Line1", "Auto tries BaoYi YueTing, ZDSR, then NVDA. It reuses the last working interface while available."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Auto.Line2", "If a multi-channel interface is selected at runtime, the main channel option and independent channel name are used."));
                    builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Auto.Line3", "If a single-channel interface such as NVDA is selected, it works in single-channel mode."));
                    break;
            }

            builder.AppendLine();
            builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.SharedChannel",
                "Supported interfaces use MyCodex when the channel name is empty. New targets copy This PC's channel name; you can change each target separately afterward. Identical names share reader settings and speech; stopping that channel may affect other targets. Closing a target only releases its connection."));
            builder.AppendLine();
            builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.ScenariosTitle", "Usage scenarios:"));
            builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Scenarios.AutoRead", "The screen reader reads new replies in full and announces important status changes."));
            builder.AppendLine(UiLocalization.Text("ScreenReaderSettingsForm.Description.Scenarios.ManualBrowse", "Manual browse is used with Alt+Arrow keys to read messages and terminal output line by line."));
            return builder.ToString().Trim();
        }

        private void SelectProvider(ScreenReaderProviderKind provider)
        {
            provider = ScreenReaderProviders.Normalize(provider);
            for (var i = 0; i < _providerComboBox.Items.Count; i++)
            {
                var item = _providerComboBox.Items[i] as ProviderItem;
                if (item != null && item.Provider == provider)
                {
                    _providerComboBox.SelectedIndex = i;
                    return;
                }
            }

            _providerComboBox.SelectedIndex = 0;
        }

        private ScreenReaderProviderKind GetSelectedProvider()
        {
            var item = _providerComboBox.SelectedItem as ProviderItem;
            return item != null ? item.Provider : ScreenReaderProviderKind.Auto;
        }

        private void OkButton_Click(object sender, EventArgs e)
        {
            ApplySelection();
            DialogResult = DialogResult.OK;
            Close();
        }

        internal void ApplySelection()
        {
            SelectedProvider = GetSelectedProvider();
            ManualBrowseUseReaderMainChannel =
                _manualBrowseMainChannelCheckBox.Checked &&
                SelectedProvider != ScreenReaderProviderKind.Nvda;
            ScreenReaderIndependentChannelName = TextValueHelper.TrimToNull(_independentChannelNameTextBox.Text);
        }

        private sealed class ProviderItem
        {
            public ProviderItem(ScreenReaderProviderKind provider, string text)
            {
                Provider = provider;
                Text = text;
            }

            public ScreenReaderProviderKind Provider { get; }

            public string Text { get; }

            public override string ToString()
            {
                return Text;
            }
        }
    }
}
