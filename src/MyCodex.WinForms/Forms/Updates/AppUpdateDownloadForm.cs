using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Infrastructure.Updates;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class AppUpdateDownloadForm : Form
    {
        private readonly AppUpdateService _service;
        private readonly AppUpdateCheckResult _checkResult;
        private readonly Label _statusLabel;
        private readonly ProgressBar _progressBar;
        private readonly Button _installButton;
        private readonly Button _cancelButton;
        private readonly CancellationTokenSource _cancellationTokenSource;
        private bool _isCompleted;

        public AppUpdateDownloadForm(AppUpdateService service, AppUpdateCheckResult checkResult)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _checkResult = checkResult ?? throw new ArgumentNullException(nameof(checkResult));
            _cancellationTokenSource = new CancellationTokenSource();

            Text = UiLocalization.Text("AppUpdateDownloadForm.Title", "Downloading Update");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(480, 220);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Size = new Size(560, 240);
            UiTheme.ApplyForm(this);

            _statusLabel = UiControlFactory.CreateMutedLabel(
                UiLocalization.Text("AppUpdateDownloadForm.Status.Starting", "Preparing download..."));

            _progressBar = new ThemedProgressBar
            {
                AccessibleName = UiLocalization.Text("AppUpdateDownloadForm.Accessible.Progress", "Download progress"),
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous,
                TabStop = false
            };

            _installButton = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("TargetExitAllForm.Button.Update", "Exit all and install update(&X)"),
                UiLocalization.Text("AppUpdateDownloadForm.Accessible.Install", "Exit all and install update"),
                0, UiGlyph.Ok, DialogResult.OK);
            _installButton.Enabled = false;
            _installButton.Visible = false;
            _cancelButton = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("Common.Cancel", "&Cancel"),
                UiLocalization.Text("Common.Accessible.Cancel", "Cancel"), 1, UiGlyph.Cancel);
            _cancelButton.Click += CancelButton_Click;

            var buttonPanel = UiControlFactory.CreateDialogButtonBar();
            buttonPanel.Controls.Add(_cancelButton);
            buttonPanel.Controls.Add(_installButton);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                TabStop = false,
                ColumnCount = 1,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(_statusLabel, 0, 0);
            layout.Controls.Add(_progressBar, 0, 1);
            layout.Controls.Add(buttonPanel, 0, 2);
            Controls.Add(layout);

            CancelButton = _cancelButton;
            _cancelButton.DialogResult = DialogResult.None;
            Shown += AppUpdateDownloadForm_Shown;
            FormClosing += AppUpdateDownloadForm_FormClosing;
        }

        public AppUpdateDownloadResult DownloadResult { get; private set; }

        private async void AppUpdateDownloadForm_Shown(object sender, EventArgs e)
        {
            await DownloadAsync();
        }

        private async Task DownloadAsync()
        {
            var token = _cancellationTokenSource.Token;
            var progress = new Progress<UpdateDownloadProgress>(UpdateProgress);
            try
            {
                var download = await _service.DownloadAsync(_checkResult, progress, token);
                if (IsDisposed) return;
                token.ThrowIfCancellationRequested();
                ShowInstallConfirmation(download);
            }
            catch (Exception ex) when (ex is OperationCanceledException || token.IsCancellationRequested || IsDisposed)
            {
                if (IsDisposed) return;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            catch (Exception ex)
            {
                _isCompleted = true;
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                DialogResult = DialogResult.Abort;
                Close();
            }
        }

        private void ShowInstallConfirmation(AppUpdateDownloadResult download)
        {
            DownloadResult = download;
            _isCompleted = true;
            _progressBar.Value = 100;
            Text = UiLocalization.Text("AppUpdatePromptForm.Title", "MyCodex Update");
            _statusLabel.Text = UiLocalization.Text(
                "AppUpdateDownloadForm.Status.Completed",
                "Download complete. Setup will save and close all MyCodex targets using this installation, including those in the system tray. Running tasks will be interrupted.");
            _installButton.AccessibleDescription = _cancelButton.AccessibleDescription = _statusLabel.Text;
            _installButton.Enabled = true;
            _installButton.Visible = true;
            _cancelButton.DialogResult = DialogResult.Cancel;
            AcceptButton = _installButton;
            ActiveControl = _installButton;
        }

        private void UpdateProgress(UpdateDownloadProgress progress)
        {
            if (progress == null || IsDisposed || _isCompleted || _cancellationTokenSource.IsCancellationRequested)
            {
                return;
            }

            var percent = Math.Max(0, Math.Min(100, progress.Percentage));
            _progressBar.Value = percent;
            _statusLabel.Text = string.Format(
                UiLocalization.Text(
                    "AppUpdateDownloadForm.Status.Downloading.Template",
                    "Downloading update... {0}% ({1} / {2})"),
                percent,
                FormatBytes(progress.BytesReceived),
                progress.TotalBytesToReceive > 0 ? FormatBytes(progress.TotalBytesToReceive) : "?");
        }

        private void CancelButton_Click(object sender, EventArgs e)
        {
            if (_isCompleted) return;
            _cancellationTokenSource.Cancel();
            _cancelButton.Enabled = false;
            _statusLabel.Text = UiLocalization.Text("AppUpdateDownloadForm.Status.Cancelling", "Cancelling download...");
        }

        private void AppUpdateDownloadForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_isCompleted && !_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cancellationTokenSource.Dispose();
            }

            base.Dispose(disposing);
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0)
            {
                bytes = 0;
            }

            string[] units = { "B", "KB", "MB", "GB" };
            double value = bytes;
            var unitIndex = 0;
            while (value >= 1024 && unitIndex < units.Length - 1)
            {
                value /= 1024;
                unitIndex++;
            }

            return unitIndex == 0
                ? string.Format("{0:0} {1}", value, units[unitIndex])
                : string.Format("{0:0.0} {1}", value, units[unitIndex]);
        }
    }
}
