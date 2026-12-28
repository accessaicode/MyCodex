using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    public sealed partial class OptionsForm
    {
        private CheckBox _mainWindowHotKeyEnabledCheckBox;
        private Label _mainWindowHotKeyStateLabel;
        private CheckBox _automaticChatReadingCheckBox;
        private CheckBox _rememberLastTargetCheckBox;
        private bool? _initialRememberLastTarget;

        private void InitializeTargetPreferenceControls(AppConfigSnapshot config)
        {
            _mainWindowHotKeyEnabledCheckBox = new ThemedCheckBox
            {
                Text = UiLocalization.Text("OptionsForm.Check.MainWindowHotKeyEnabled", "Enable this target's show/hide shortcut"),
                AccessibleName = UiLocalization.Text("OptionsForm.Accessible.MainWindowHotKeyEnabled", "Enable target shortcut"),
                Checked = config.MainWindowHotKeyEnabled != false,
                AutoSize = true,
                Dock = DockStyle.Fill,
                TabIndex = 0
            };
            UiTheme.ApplyCheckBox(_mainWindowHotKeyEnabledCheckBox);
            _mainWindowHotKeyTextBox.TabIndex = 1;
            _mainWindowHotKeyTextBox.Enabled = _mainWindowHotKeyEnabledCheckBox.Checked;
            _mainWindowHotKeyEnabledCheckBox.CheckedChanged += delegate
            {
                _mainWindowHotKeyTextBox.Enabled = _mainWindowHotKeyEnabledCheckBox.Checked;
            };
            _mainWindowHotKeyStateLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                UseMnemonic = false,
                TabStop = false
            };
            _automaticChatReadingCheckBox = new ThemedCheckBox
            {
                Text = UiLocalization.Text("OptionsForm.Check.AutomaticChatReading", "Automatically read new replies"),
                AccessibleName = UiLocalization.Text("OptionsForm.Accessible.AutomaticChatReading", "Automatically read new replies"),
                Checked = config.EnableAutomaticChatReading,
                AutoSize = true,
                Dock = DockStyle.Fill,
                TabIndex = 0
            };
            UiTheme.ApplyCheckBox(_automaticChatReadingCheckBox);
            var caption = UiLocalization.Text("OptionsForm.Check.RememberLastTarget",
                "Reopen the last target at startup");
            _rememberLastTargetCheckBox = new ThemedCheckBox
            {
                Text = caption,
                AccessibleName = caption,
                Enabled = false,
                AutoSize = true,
                Dock = DockStyle.Fill,
                TabIndex = 2
            };
            UiTheme.ApplyCheckBox(_rememberLastTargetCheckBox);
        }

        internal async Task LoadStartupTargetAsync(Func<bool> read, CancellationToken token)
        {
            try
            {
                var enabled = await Task.Run(read, token);
                if (token.IsCancellationRequested) return;
                _initialRememberLastTarget = enabled;
                _rememberLastTargetCheckBox.Checked = enabled;
                _rememberLastTargetCheckBox.Enabled = true;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                System.Diagnostics.Trace.TraceWarning("Startup target preference unavailable: {0}", ex.GetType().Name);
                _rememberLastTargetCheckBox.Text = _rememberLastTargetCheckBox.AccessibleName =
                    UiLocalization.Text("OptionsForm.RememberLastTarget.Unavailable", "Could not read the startup target setting");
            }
        }

        // Closing before the read finishes or editing another option must not overwrite another window's choice.
        internal bool? RememberLastTargetChange =>
            _initialRememberLastTarget.HasValue && _rememberLastTargetCheckBox.Checked != _initialRememberLastTarget.Value
                ? _rememberLastTargetCheckBox.Checked : (bool?)null;

        internal void SetMainWindowHotKeyStateText(string text)
        {
            _mainWindowHotKeyStateLabel.Text = text ?? string.Empty;
        }

        internal static string BaseTitle => UiLocalization.Text("OptionsForm.Title", "Options");

        internal void SetTargetDisplayName(string name)
        {
            Text = string.IsNullOrWhiteSpace(name) ? BaseTitle : BaseTitle + " - " + name.Trim();
        }

        private Control CreateTargetPreferencesPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 4,
                TabIndex = 5,
                TabStop = false,
                Margin = Padding.Empty
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (var row = 0; row < panel.RowCount; row++)
                panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(_mainWindowHotKeyEnabledCheckBox, 0, 0);
            panel.Controls.Add(_mainWindowHotKeyTextBox, 0, 1);
            panel.Controls.Add(_mainWindowHotKeyStateLabel, 0, 2);
            panel.Controls.Add(_rememberLastTargetCheckBox, 0, 3);
            return panel;
        }

        private Control CreateTargetScreenReaderPage()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                TabStop = false,
                Padding = new Padding(UiTheme.OuterPadding)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            panel.Controls.Add(_automaticChatReadingCheckBox, 0, 0);
            panel.Controls.Add(new Label
            {
                Text = UiLocalization.Text("OptionsForm.AutomaticChatReading.BackgroundHint", "When enabled, new replies are also read while this target is in the background or hidden in the tray."),
                AutoSize = true,
                Dock = DockStyle.Fill,
                MaximumSize = new Size(650, 0),
                TabStop = false
            }, 0, 1);
            var settings = PrepareEmbeddedForm(_screenReaderSettingsForm);
            settings.TabIndex = 1;
            panel.Controls.Add(settings, 0, 2);
            return panel;
        }
    }
}
