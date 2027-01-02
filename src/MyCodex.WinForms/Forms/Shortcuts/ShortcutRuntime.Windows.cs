using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal static partial class ShortcutRuntime
    {
        // .NET Framework caches MenuItem.Mnemonic even after Text changes. Merge a fresh
        // copy of its data without cloning over the original submenu and its live state.
        internal static void RefreshMnemonics(params Menu[] menus)
        {
            foreach (var menu in menus)
            {
                if (menu == null) continue;
                foreach (MenuItem item in menu.MenuItems)
                {
                    var old = item.Mnemonic;
                    if (old == '\0' ? item.Text.Contains("&") : !Control.IsMnemonic(old, item.Text))
                    {
                        using (var copy = item.CloneMenu())
                        {
                            while (copy.MenuItems.Count > 0) copy.MenuItems[0].Dispose();
                            item.MergeMenu(copy);
                        }
                        // MergeMenu allocates a new command ID. Rebuild any existing native menu
                        // so WM_COMMAND reaches the same item after the mnemonic changes.
                        if (item.Visible)
                        {
                            item.Visible = false;
                            item.Visible = true;
                        }
                    }
                    if (item.MenuItems.Count > 0) RefreshMnemonics(item);
                }
            }
        }

        internal static string ActivityTitle
        {
            get
            {
                var title = UiLocalization.Text("MainForm.Label.Activity", "Activity");
                var key = Get("Command.Activity", Keys.Alt | Keys.L);
                if (key == Keys.None) return title;
                var code = key & Keys.KeyCode;
                if ((key & Keys.Modifiers) == Keys.Alt &&
                    (code >= Keys.A && code <= Keys.Z || code >= Keys.D0 && code <= Keys.D9))
                    return title + "(&" + (char)code + ")";
                return title + " (" + Format(key) + ")";
            }
        }

        // Other targets may have these windows open when a shared profile changes.
        private static void RefreshOpenWindows(Dictionary<string, int> before, Dictionary<string, int> after)
        {
            if (before.Count + after.Count == 0) return;
            var changed = new Dictionary<string, Dictionary<string, string>>();
            var languages = new[] { UiLocalization.RawResources, UiLocalization.AlternateResources };
            foreach (var id in before.Keys.Union(after.Keys).Concat(new[] { "GitWorkbenchForm.Button.PushSetUpstream" }))
            foreach (var language in languages)
            {
                string raw = language.GetString(id);
                if (raw == null || !raw.Contains("&")) continue;
                string previous = NativeCaption(id, raw, before);
                string current = NativeCaption(id, raw, after);
                if (previous == current) continue;
                string prefix = id.Split('.')[0];
                if (prefix == "AuthenticationCenter") prefix = "AuthenticationCenterForm";
                if (!changed.TryGetValue(prefix, out var updates))
                    changed[prefix] = updates = new Dictionary<string, string>();
                updates[previous] = current;
            }
            foreach (var form in System.Windows.Forms.Application.OpenForms.Cast<Form>().ToArray())
            {
                if (form is MainForm || form.IsDisposed || form.InvokeRequired) continue;
                if (form is AuthenticationCenterForm center) center.RefreshOrderingShortcuts();
                if (form is AuthenticationAccountsForm accounts) accounts.RefreshShortcutHint();
                if (form is MessageSearchForm search) search.RefreshShortcutHint();
                if (form is StructuredMessageViewerForm viewer) viewer.RefreshShortcutHint();
                if (form is MessageNavigationHelpForm help) help.RefreshShortcutHint();
                if (form is ScreenReaderSettingsForm reader) reader.RefreshShortcutHint();
                if (form is SubAgentWorkbenchForm agents) agents.RefreshShortcutHint();
                if (form is SessionWorkbenchForm || form is SubAgentWorkbenchForm)
                    foreach (var title in form.Controls.Find("ActivityTitle", true)) title.Text = ActivityTitle;
                string prefix = form.GetType().Name;
                changed.TryGetValue(prefix, out var own);
                changed.TryGetValue("MainForm", out var main);
                if (own == null && main == null) continue;
                void Update(Control control, bool chat)
                {
                    if (control is ChatWorkbenchControl) chat = true;
                    if ((control is ButtonBase button && button.UseMnemonic) || (control is Label label && label.UseMnemonic))
                    {
                        if (own != null && own.TryGetValue(control.Text, out string next)) control.Text = next;
                        else if ((chat || form is SessionWorkbenchForm) && main != null && main.TryGetValue(control.Text, out next))
                            control.Text = next;
                    }
                    foreach (Control child in control.Controls) Update(child, chat);
                }
                Update(form, false);
            }
        }
    }
}
