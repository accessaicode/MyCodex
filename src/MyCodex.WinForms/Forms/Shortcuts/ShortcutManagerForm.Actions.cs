using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutManagerForm
    {
        private void RefreshProfiles()
        {
            _profile.Items.Clear();
            foreach (var item in _profiles.Settings.Profiles) _profile.Items.Add(item.Id == "default" ? DefaultName : item.Name);
            _profile.SelectedIndex = _profiles.Settings.Profiles.IndexOf(Profile);
            _rename.Enabled = Profile.Id != "default";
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
            _rename.Enabled = Profile.Id != "default";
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
            if (_changed.Checked && !Layer.ContainsKey(entry.Id)) _changed.Checked = false;
            if (_search.TextLength > 0) _search.Clear();
            RefreshList(entry.Id);
            _commands.Focus();
        }

        private void ResetAll()
        {
            if (!Confirm(Shared
                ? UiLocalization.Text("Shortcuts.ClearProfile", "Reset every shortcut for all targets using this profile?")
                : UiLocalization.Text("Shortcuts.ClearTarget", "Remove all local overrides for this target?"))) return;
            var layer = Layer;
            var before = new Dictionary<string, int>(layer);
            layer.Clear();
            if (!_catalog.CanApply(_profiles, _target, Shared))
            {
                foreach (var pair in before) layer.Add(pair.Key, pair.Value);
                WarnConflict();
            }
            RefreshList();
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
                    File.WriteAllBytes(file.FileName, ShortcutExchange.Export(_catalog, Current));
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
