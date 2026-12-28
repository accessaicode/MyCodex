using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.AppServer;
using MyCodex.WinForms.Dialogs;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed class WorkspaceDirectoriesForm : Form
    {
        private readonly ListBox _directories;

        internal WorkspaceDirectoriesForm(string primary, IEnumerable<string> directories, Func<IWin32Window, string> pick)
        {
            var title = UiLocalization.Text("WorkspaceDirectories.Title", "Additional directories");
            Text = title + " - " + primary;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimumSize = new Size(620, 300);
            Size = new Size(740, 420);
            Padding = new Padding(UiTheme.OuterPadding);
            UiTheme.ApplyForm(this);

            var hint = UiControlFactory.CreateFillAutoSizeLabel(UiLocalization.Text("WorkspaceDirectories.Hint",
                "Starting with the next turn, Codex can use these directories under the session permissions. Removing a directory keeps its files."));
            hint.Dock = DockStyle.Top;
            hint.MaximumSize = new Size(ClientSize.Width - Padding.Horizontal, 0);
            Resize += (sender, args) => hint.MaximumSize = new Size(Math.Max(1, ClientSize.Width - Padding.Horizontal), 0);

            _directories = new ListBox
            {
                AccessibleName = title, TabIndex = 0, Dock = DockStyle.Fill,
                IntegralHeight = false, HorizontalScrollbar = true
            };
            UiTheme.ApplyListBox(_directories);
            if (directories != null) _directories.Items.AddRange(directories.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray());
            var add = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("WorkspaceDirectories.Button.Add", "Add &directory..."),
                UiLocalization.Text("WorkspaceDirectories.Accessible.Add", "Add directory"), 0, UiGlyph.Attach);
            var remove = UiControlFactory.CreateDialogButton(
                UiLocalization.Text("WorkspaceDirectories.Button.Remove", "&Remove directory"),
                UiLocalization.Text("WorkspaceDirectories.Accessible.Remove", "Remove directory"), 1, UiGlyph.Delete);
            var ok = UiControlFactory.CreateDialogButton(UiLocalization.Text("Common.OK", "&OK"),
                UiLocalization.Text("Common.Accessible.OK", "OK"), 2, UiGlyph.Ok, DialogResult.OK);
            var cancel = UiControlFactory.CreateDialogButton(UiLocalization.Text("Common.Cancel", "&Cancel"),
                UiLocalization.Text("Common.Accessible.Cancel", "Cancel"), 3, UiGlyph.Cancel, DialogResult.Cancel);
            var buttons = UiControlFactory.CreateDialogButtonBar();
            buttons.TabIndex = 1;
            buttons.Dock = DockStyle.Bottom;
            buttons.Controls.AddRange(new Control[] { cancel, ok, remove, add });
            Controls.AddRange(new Control[] { _directories, hint, buttons });
            AcceptButton = ok;
            CancelButton = cancel;
            add.Click += (sender, args) => AddDirectory(primary, pick(this));
            remove.Click += (sender, args) =>
            {
                var index = _directories.SelectedIndex;
                if (index < 0) return;
                _directories.Items.RemoveAt(index);
                _directories.SelectedIndex = Math.Min(index, _directories.Items.Count - 1);
                remove.Enabled = _directories.SelectedIndex >= 0;
                if (remove.Enabled) _directories.Focus();
                else add.Focus();
            };
            remove.Enabled = false;
            _directories.SelectedIndexChanged += (sender, args) => remove.Enabled = _directories.SelectedIndex >= 0;
            if (_directories.Items.Count > 0) _directories.SelectedIndex = 0;
        }

        internal List<string> Directories => _directories.Items.Cast<string>().ToList();

        private void AddDirectory(string primary, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (WorkspaceService.SameDirectory(primary, path) || Directories.Any(item => WorkspaceService.SameDirectory(item, path)))
            {
                MessageBox.Show(this, UiLocalization.Text("WorkspaceDirectories.Duplicate", "This directory is already in the workspace."),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _directories.SelectedIndex = _directories.Items.Add(path);
            _directories.Focus();
        }

        internal static bool Edit(IWin32Window owner, WorkspaceInfo workspace, AppServerHostPlatform host,
            Func<string, Task<IReadOnlyList<RuntimeFileSystemEntrySnapshot>>> listDirectory, Func<bool> persist)
        {
            if (workspace == null || workspace.Kind != WorkspaceKind.Coding) return false;
            var primary = workspace.RootPath;
            if (host == AppServerHostPlatform.Wsl && new WindowsMountedDriveWslPathMapper().TryMapToServerPath(primary, out var mounted))
                primary = mounted;

            string Pick(IWin32Window dialog)
            {
                var title = UiLocalization.Text("WorkspaceDirectories.Select", "Select an additional directory");
                if (host == AppServerHostPlatform.Windows)
                    return WindowsFolderPicker.TryPickFolder(dialog, title, primary, out var path) ? path : null;

                using (var browser = new RuntimeFileBrowserForm(title, primary, RuntimeFileBrowserSelectionMode.Directory, listDirectory))
                {
                    string selected = null;
                    browser.PathSelected += (sender, args) => selected = args.Path;
                    browser.ShowDialog(dialog);
                    return selected;
                }
            }

            using (var form = new WorkspaceDirectoriesForm(primary, workspace.AdditionalDirectories, Pick))
            {
                if (form.ShowDialog(owner) != DialogResult.OK) return false;
                return WorkspaceService.SaveDirectories(workspace, form.Directories, persist);
            }
        }
    }
}
