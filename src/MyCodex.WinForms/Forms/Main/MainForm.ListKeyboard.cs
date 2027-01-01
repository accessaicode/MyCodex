using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Domain.Enums;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private async void WorkspaceList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Apps)
            {
                ShowPopupMenuForListViewSelection(_workspaceContextMenu, _workspaceList);
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }

            if (ShortcutRuntime.Matches("Workspace.Delete", e.KeyData, Keys.Delete))
            {
                await DeleteSelectedWorkspaceAsync();
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }

            if (e.KeyCode != Keys.Enter)
            {
                return;
            }

            await OpenSelectedWorkspaceFromListAsync();
            e.Handled = true;
        }

        private async Task DeleteSelectedWorkspaceAsync()
        {
            var selectedItem = GetSelectedWorkspaceListItem();
            if (selectedItem == null)
            {
                return;
            }

            await ExecuteWorkspaceDeletionAsync(selectedItem.Workspace, LocalSessionRemovalMode.LocalOnly);
        }

        private async void SessionList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Apps)
            {
                ShowPopupMenuForListViewSelection(_sessionContextMenu, _sessionList);
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }

            if (ShortcutRuntime.Matches("Session.Delete", e.KeyData, Keys.Delete))
            {
                await DeleteSelectedSessionAsync();
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }

            if (ShortcutRuntime.Matches("Session.Rename", e.KeyData, Keys.F2))
            {
                await RenameSelectedSessionAsync();
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }

            bool separate = ShortcutRuntime.Matches("Session.Open", e.KeyData, Keys.Control | Keys.Enter);
            if (!separate && e.KeyData != Keys.Enter) return;

            e.SuppressKeyPress = true;
            e.Handled = true;
            if (separate) OpenSelectedSessionWorkbench();
            else await OpenSelectedSessionFromListAsync();
        }

        private async Task DeleteSelectedSessionAsync()
        {
            var selectedItem = GetSelectedSessionListItem();
            if (selectedItem == null)
            {
                return;
            }

            await ExecuteSessionDeletionAsync(selectedItem.Session, LocalSessionRemovalMode.LocalOnly);
        }

        private async void OnSessionRenameMenuItemClick(object sender, EventArgs e)
        {
            await RenameSelectedSessionAsync();
        }

        private async Task RenameSelectedSessionAsync()
        {
            var selectedItem = GetSelectedSessionListItem();
            if (selectedItem == null)
            {
                return;
            }

            await ShowRenameSessionDialogAsync(selectedItem.Session);
        }
    }
}
