using System.Drawing;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ProjectTrustForm : Form
    {
        internal static string OpenFolderText => UiLocalization.Text("ProjectTrust.OpenFolder", "Open and trust workspace");
        internal static string TitleText => UiLocalization.Text("ProjectTrust.Title", "Trust project");
        internal static string Question(string path) =>
            string.Format(UiLocalization.Text("ProjectTrust.Question", "Trust project {0}?"), path);
        internal static string Explanation => UiLocalization.Text("ProjectTrust.Explanation",
            "Trust allows Codex to load this project's configuration, hooks and execution policies. New or changed hooks are reviewed separately.");

        internal ProjectTrustForm(string path)
        {
            Text = TitleText;
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(500, 240);
            Size = new Size(640, 280);
            ShowInTaskbar = false;
            UiTheme.ApplyForm(this);
            var details = UiControlFactory.CreateFillTextBox(TitleText, 0);
            details.Multiline = details.ReadOnly = true;
            details.ScrollBars = ScrollBars.Vertical;
            details.Text = Question(path) + System.Environment.NewLine + Explanation;
            var trust = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("ProjectTrust.Button.Trust", "&Trust project"), TitleText, 0, UiGlyph.Ok, DialogResult.OK);
            var laterText = UiLocalization.Text("ProjectTrust.Later", "Not now");
            var later = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("ProjectTrust.Button.Later", "&Not now"), laterText, 1, UiGlyph.Cancel, DialogResult.Cancel);
            var buttons = UiControlFactory.CreateDialogButtonBar();
            buttons.Dock = DockStyle.Bottom;
            buttons.TabIndex = 1;
            buttons.Controls.Add(later);
            buttons.Controls.Add(trust);
            Padding = new Padding(UiTheme.OuterPadding);
            Controls.Add(details);
            Controls.Add(buttons);
            CancelButton = later;
            AcceptButton = later;
            Shown += (sender, args) => details.Focus();
        }
    }
}
