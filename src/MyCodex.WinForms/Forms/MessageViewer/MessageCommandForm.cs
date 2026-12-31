using System;
using System.Drawing;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageCommandForm : Form
    {
        private readonly MessageViewerContext _context;
        private readonly TextBox _preview;
        private readonly TextBox _output;
        private readonly Button _run;
        private readonly Button _stop;
        private string _process;

        internal MessageCommandForm(MessageViewerContext context, string command)
        {
            _context = context;
            Text = UiLocalization.Text("MessageText.CommandTitle", "Review a command from the message");
            UiTheme.ApplyForm(this);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(760, 540);
            MinimumSize = new Size(490, 350);
            Padding = new Padding(12);
            var details = string.Format(UiLocalization.Text("MessageText.CommandInfo", "Target {0}   Shell {1}   Permissions {2}"),
                context.Target, context.Shell, ApprovalModeDisplayText.Name(context.Approval)) + Environment.NewLine + context.Directory;
            var info = UiControlFactory.CreateFillAutoSizeLabel(details);
            info.UseMnemonic = false;
            _preview = UiControlFactory.CreateFillTextBox(UiLocalization.Text("MessageText.CommandText", "Command to review"), 0);
            _preview.Multiline = true;
            _preview.ScrollBars = ScrollBars.Both;
            _preview.WordWrap = false;
            _preview.MaxLength = int.MaxValue;
            _preview.Text = command;
            _output = UiControlFactory.CreateFillTextBox(UiLocalization.Text("MessageText.Output", "Command output"), 1);
            _output.Multiline = true;
            _output.ReadOnly = true;
            _output.ScrollBars = ScrollBars.Both;
            _output.Text = details + Environment.NewLine + UiLocalization.Text("MessageText.Review", "Review the whole command and the target before running. Non-interactive, 120 second timeout.");
            string run = UiLocalization.Text("MessageText.Run", "&Run command");
            string stop = UiLocalization.Text("MessageText.Stop", "&Stop");
            string close = UiLocalization.Text("MessageText.Close", "&Close");
            _run = UiControlFactory.CreateDialogButton(run, UiLocalization.WithoutMnemonic(run), 0, UiGlyph.Command);
            _stop = UiControlFactory.CreateDialogButton(stop, UiLocalization.WithoutMnemonic(stop), 1, UiGlyph.Stop);
            _stop.Enabled = false;
            var back = UiControlFactory.CreateDialogButton(close, UiLocalization.WithoutMnemonic(close), 2, UiGlyph.Cancel, DialogResult.Cancel);
            var bar = UiControlFactory.CreateDialogButtonBar();
            bar.TabIndex = 2;
            bar.Controls.AddRange(new Control[] { back, _stop, _run });
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, TabStop = false };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.AddRange(new Control[] { info, _preview, _output, bar });
            Controls.Add(layout);
            CancelButton = back;
            _run.Click += Run;
            _stop.Click += Stop;
            FormClosing += (s, e) =>
            {
                if (_process == null) return;
                e.Cancel = true;
                DialogResult = DialogResult.None;
                _stop.Focus();
            };
            Shown += (s, e) => { _preview.Focus(); _preview.Select(0, 0); };
        }

        private async void Run(object sender, EventArgs e)
        {
            var command = _preview.Text;
            if (_process != null || string.IsNullOrWhiteSpace(command)) return;
            if (!_context.CanRun || !MessageReference.CanReviewCommand(command))
            {
                _output.Text = UiLocalization.Text("MessageText.TargetChanged", "The command or target is no longer available.");
                _output.Focus();
                return;
            }
            if (_context.IsUnix)
                command = command.Replace("\r\n", "\n").Replace('\r', '\n');
            else if (_context.Shell == "cmd.exe")
            {
                // cmd /c can report success after running only the first line.
                command = command.TrimEnd('\r', '\n');
                if (command.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                {
                    _output.Text = UiLocalization.Text("MessageText.CmdSingleLine", "cmd.exe can run only one line here. Review and run one line at a time.");
                    _output.Focus();
                    return;
                }
            }
            _process = Guid.NewGuid().ToString("N");
            _preview.ReadOnly = true;
            _run.Enabled = false;
            _stop.Enabled = true;
            _output.Text = UiLocalization.Text("MessageText.Running", "Running…");
            _output.Focus();
            try
            {
                var result = await _context.Commands.ExecuteCommandAsync(command, _context.Directory,
                    _context.Approval, _process, 120000);
                _output.Text = string.Format(UiLocalization.Text("MessageText.ExitCode", "Exit code {0}"), result.ExitCode)
                    + Environment.NewLine + result.StdOut + Environment.NewLine + result.StdErr;
            }
            catch (Exception ex) { _output.Text = ex.Message; }
            finally
            {
                _process = null;
                _stop.Enabled = false;
                _preview.ReadOnly = false;
                _run.Enabled = true;
                _output.Select(0, 0);
                _output.Focus();
            }
        }

        private async void Stop(object sender, EventArgs e)
        {
            var process = _process;
            if (process == null) return;
            _stop.Enabled = false;
            try { await _context.Commands.TerminateCommandAsync(process); }
            catch (Exception ex)
            {
                if (process == _process)
                {
                    _output.Text = ex.Message;
                    _stop.Enabled = true;
                }
            }
        }
    }
}
