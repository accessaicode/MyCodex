using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Infrastructure.Persistence;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutManagerForm
    {
        private ContextMenu ProfileMenu()
        {
            var menu = new ContextMenu();
            menu.MenuItems.Add(UiLocalization.Text("Shortcuts.New", "&New"), (s, e) => CreateProfile(null));
            menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Duplicate", "&Duplicate"), (s, e) => CreateProfile(Current));
            var rename = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Rename", "Rena&me"), (s, e) => Rename());
            var delete = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.DeleteProfile", "De&lete"), (s, e) => DeleteProfile());
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Import", "&Import"), (s, e) => Import());
            menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Export", "E&xport"), (s, e) => Export());
            menu.Popup += (s, e) => delete.Enabled = rename.Enabled = Profile.Id != "default";
            UiTheme.ApplyContextMenu(menu);
            return menu;
        }

        private void DeleteProfile()
        {
            if (Profile.Id == "default") return;
            if (_profiles.Settings.Targets.Any(t => t.Key != _target && t.Value.Profile == Profile.Id))
            {
                Warn(UiLocalization.Text("Shortcuts.ProfileInUse", "Other targets use this profile. Switch them to another profile first."));
                return;
            }
            var old = Profile;
            if (!Confirm(string.Format(UiLocalization.Text("Shortcuts.ConfirmDelete", "Delete “{0}” and switch to the default profile?"), old.Name))) return;
            _profiles.Select(_target, "default");
            if (!ConfirmOverrides())
            {
                _profiles.Select(_target, old.Id);
                return;
            }
            _profiles.Settings.Profiles.Remove(old);
            RefreshProfiles();
        }

        private ContextMenu ActionMenu()
        {
            var menu = new ContextMenu();
            var edit = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Record", "&Edit"), (s, e) => Record());
            var clear = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Clear", "C&lear"), (s, e) => Change(Keys.None));
            var reset = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Reset", "&Reset"), (s, e) => Change(null));
            var details = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.Details", "&Details"), (s, e) => ShowDetails());
            menu.MenuItems.Add("-");
            var group = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.ResetCategory", "Reset cate&gory"), (s, e) =>
            {
                if (ResetGroup != null && Confirm(string.Format(Shared
                    ? UiLocalization.Text("Shortcuts.ResetSharedGroup", "Reset all shortcuts in “{0}” for this shared profile?")
                    : UiLocalization.Text("Shortcuts.ResetLocalGroup", "Use the profile for all shortcuts in “{0}” on this target?"), ResetGroup.Name))) RestoreCategory();
            });
            var all = menu.MenuItems.Add(UiLocalization.Text("Shortcuts.ResetAll", "Rese&t all"), (s, e) => ResetAll());
            menu.Popup += (s, e) =>
            {
                var entry = Selected;
                edit.Enabled = details.Enabled = entry != null;
                clear.Enabled = entry != null && entry.Read(Current) != Keys.None;
                reset.Enabled = _reset.Enabled;
                group.Enabled = ResetGroup?.Actions.Any(a => Layer.ContainsKey(a.Id)) == true;
                all.Enabled = Layer.Count != 0;
            };
            UiTheme.ApplyContextMenu(menu);
            return menu;
        }

        private void ShowDetails()
        {
            var entry = Selected;
            if (entry == null) return;
            string source = !Shared && Layer.ContainsKey(entry.Id) ? UiLocalization.Text("Shortcuts.Local", "Target")
                : Profile.Keys.ContainsKey(entry.Id) ? UiLocalization.Text("Shortcuts.Shared", "Profile") : UiLocalization.Text("Shortcuts.BuiltIn", "Default");
            MessageBox.Show(this, string.Join(Environment.NewLine, entry.Category.Name,
                UiLocalization.Text("Shortcuts.Standard", "Default shortcut") + " · " + Format(entry.Default),
                UiLocalization.Text("Shortcuts.Where", "Where") + " · " + _catalog.DescribeScope(entry.Scope),
                UiLocalization.Text("Shortcuts.From", "Source") + " · " + source),
                entry.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private ShortcutCategory ResetGroup => _search.TextLength == 0 ? Category : Selected?.Category;

        private void RestoreCategory()
        {
            if (ResetGroup != null) Restore(ResetGroup.Actions);
        }

        private void RefreshProfiles()
        {
            _profile.Items.Clear();
            foreach (var item in _profiles.Settings.Profiles) _profile.Items.Add(item.Id == "default" ? DefaultName : item.Name);
            _profile.SelectedIndex = _profiles.Settings.Profiles.IndexOf(Profile);
            RefreshList();
        }

        private void SelectProfile()
        {
            int index = _profile.SelectedIndex;
            if (index < 0) return;
            string old = Profile.Id;
            _profiles.Select(_target, _profiles.Settings.Profiles[index].Id);
            if (!ConfirmOverrides())
            {
                _profiles.Select(_target, old);
                _profile.SelectedIndex = _profiles.Settings.Profiles.IndexOf(Profile);
                return;
            }
            RefreshList();
        }

        private bool ConfirmOverrides()
        {
            if (_catalog.Valid(_profiles.Effective(_target))) return true;
            if (!Confirm(UiLocalization.Text("Shortcuts.OverrideConflict", "Target overrides conflict with this profile. Clear this target’s overrides and switch?"))) return false;
            _profiles.Overrides(_target).Clear();
            return true;
        }

        private string AskName(string current)
        {
            string title = UiLocalization.Text("Shortcuts.Name", "Profile name");
            string invalid = UiLocalization.Text("Shortcuts.InvalidName", "Enter a unique name up to 64 characters long.");
            using (var prompt = new SessionTitleForm(title, title, invalid, current,
                UiLocalization.Text("Common.OK", "&OK"), UiLocalization.WithoutMnemonic(UiLocalization.Text("Common.OK", "&OK")), invalid))
            {
                while (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    string name = prompt.SessionTitle;
                    if (MyCodex.Application.Services.ShortcutProfiles.IsValidName(name)
                        && !name.Equals(DefaultName, StringComparison.CurrentCultureIgnoreCase)
                        && !_profiles.Settings.Profiles.Any(p => (current == null || p != Profile)
                            && name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) return name;
                    Warn(invalid);
                }
            }
            return null;
        }

        private void CreateProfile(Dictionary<string, int> keys)
        {
            string name = AskName(null);
            if (name == null) return;
            string old = Profile.Id;
            var profile = _profiles.Add(name);
            if (keys != null) profile.Keys = new Dictionary<string, int>(keys);
            _profiles.Select(_target, profile.Id);
            if (!ConfirmOverrides())
            {
                _profiles.Select(_target, old);
                _profiles.Settings.Profiles.Remove(profile);
                return;
            }
            RefreshProfiles();
        }

        private void Rename()
        {
            string name = AskName(Profile.Name);
            if (name == null) return;
            _profiles.Rename(Profile, name);
            RefreshProfiles();
        }

        private void Record()
        {
            var entry = Selected;
            if (entry == null) return;
            using (var capture = new ShortcutCaptureForm(entry))
            {
                if (capture.ShowDialog(this) == DialogResult.OK) Change(capture.Recorded);
            }
            _commands.Focus();
        }

        private void Change(Keys? next)
        {
            var entry = Selected;
            if (entry == null) return;
            var desired = next ?? (Shared ? entry.Default : entry.Read(Profile.Keys));
            var active = Current;
            if (Shared && Profile.Id == "default" && _catalog.TalkConflict(
                new Dictionary<string, int> { [entry.Id] = (int)desired }, MyCodex.Application.Services.VoiceChatPreferences.DefaultTalkVirtualKey) != null)
            {
                Warn(UiLocalization.Text("Shortcuts.DefaultTalkKey", "New targets use F8 to talk. Choose another key or edit just this target."));
                return;
            }
            var reserved = _catalog.ReservedConflict(entry, desired);
            if (reserved != null)
            {
                Warn(string.Format(UiLocalization.Text("Shortcuts.Reserved", "{0} is reserved for “{1}”. Choose a different shortcut."), Format(desired), reserved.Name));
                return;
            }
            var conflicts = _catalog.Conflicts(entry.Id, desired, active);
            var resolution = ShortcutConflict.Cancel;
            if (!next.HasValue && _catalog.TryChange(_profiles, _target, Shared, entry.Id, null, ShortcutConflict.Cancel))
            {
                RefreshAfterChange(entry);
                return;
            }
            if (conflicts.Count > 0)
            {
                string actions = string.Join(", ", conflicts.Select(id => _catalog.Entries[id].Name));
                string prompt = string.Format(UiLocalization.Text("Shortcuts.Conflict", "{0} is assigned to “{1}”."), Format(desired), actions);
                if (conflicts.Count == 1 && entry.Read(active) != Keys.None &&
                    _catalog.CanSwap(entry, desired, conflicts[0], active))
                {
                    prompt += Environment.NewLine + UiLocalization.Text("Shortcuts.Swap", "Yes swaps the keys. No removes the previous binding. Cancel keeps both unchanged.");
                    var answer = MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                    if (answer == DialogResult.Cancel) return;
                    resolution = answer == DialogResult.Yes ? ShortcutConflict.Swap : ShortcutConflict.Replace;
                }
                else
                {
                    if (!Confirm(prompt + Environment.NewLine + UiLocalization.Text("Shortcuts.Replace", "Remove the previous binding and reassign this key?"))) return;
                    resolution = ShortcutConflict.Replace;
                }
            }
            if (!_catalog.TryChange(_profiles, _target, Shared, entry.Id, next, resolution))
            {
                WarnConflict();
                return;
            }
            RefreshAfterChange(entry);
        }

        private void RefreshAfterChange(ShortcutEntry entry)
        {
            RefreshList(entry.Id);
            _commands.Focus();
        }

        private void ResetAll()
        {
            if (!Confirm(Shared
                ? UiLocalization.Text("Shortcuts.ClearProfile", "Reset every shortcut for all targets using this profile?")
                : UiLocalization.Text("Shortcuts.ClearTarget", "Remove all local overrides for this target?"))) return;
            Restore(_catalog.Entries.Values);
        }

        private void Restore(IEnumerable<ShortcutEntry> entries)
        {
            if (!TryRestore(entries))
            {
                Warn(UiLocalization.Text("Shortcuts.PartialConflict", "Resetting these shortcuts would cause a conflict. The original keys were kept. Reset the conflicting actions individually."));
                return;
            }
            RefreshList(Selected?.Id);
            _commands.Focus();
        }

        private bool TryRestore(IEnumerable<ShortcutEntry> entries)
        {
            var layer = Layer;
            var removed = new Dictionary<string, int>();
            foreach (var entry in entries)
            {
                if (!layer.TryGetValue(entry.Id, out int key)) continue;
                removed.Add(entry.Id, key);
                layer.Remove(entry.Id);
            }
            if (_catalog.CanApply(_profiles, _target, Shared)) return true;
            foreach (var pair in removed) layer[pair.Key] = pair.Value;
            return false;
        }

        private string Filter => UiLocalization.Text("Shortcuts.Filter", "Shortcut profile (*.json)|*.json");

        private void Import()
        {
            using (var file = new OpenFileDialog { Filter = Filter, CheckFileExists = true })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Dictionary<string, int> keys;
                    using (var stream = file.OpenFile()) keys = ShortcutExchange.Import(_catalog, stream);
                    CreateProfile(keys);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    Warn(UiLocalization.Text("Shortcuts.ImportFailed", "Cannot import. Check file access, format and shortcut conflicts."));
                }
            }
        }

        private void Export()
        {
            using (var file = new SaveFileDialog { Filter = Filter, DefaultExt = "json", FileName = "MyCodex-shortcuts.json" })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    TargetCatalogStore.ExportShortcuts(file.FileName, ShortcutExchange.Export(_catalog, Current));
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    Warn(UiLocalization.Text("Shortcuts.ExportFailed", "Cannot export. Check the destination and write permissions."));
                }
            }
        }

        private void WarnConflict()
        {
            Warn(UiLocalization.Text("Shortcuts.OtherConflict", "This change conflicts with bindings in a target using this profile. Try a different key or edit just this target."));
        }

        private void Warn(string text)
        {
            MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private bool Confirm(string prompt)
        {
            return MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }
}
