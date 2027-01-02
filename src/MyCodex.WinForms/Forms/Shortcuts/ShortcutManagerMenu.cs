using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ShortcutManagerMenu : MenuItem
    {
        private readonly MainForm _owner;
        private readonly TargetCatalogStore _store;
        private readonly TargetProfileSnapshot _target;
        private readonly Action _refresh;
        private readonly Action<string> _report;
        private DateTime _loaded;

        private static string Caption => UiLocalization.Text("Shortcuts.Manager", "&Keyboard shortcuts...");

        internal ShortcutManagerMenu(MainForm owner, TargetCatalogStore store, TargetProfileSnapshot target, Action refresh, Action<string> report)
            : base(Caption)
        {
            Name = "Shortcuts.Manager";
            _owner = owner;
            _store = store;
            _target = target;
            _refresh = refresh;
            _report = report;
            Click += (sender, args) => Edit();
            owner.Activated += (sender, args) => Reload();
        }

        private static ShortcutProfiles ReadProfiles(ShortcutSettings settings)
        {
            var profiles = new ShortcutProfiles(settings);
            if (settings.Profiles.All(p => p.Keys.Count == 0) &&
                settings.Targets.Values.All(t => t.Overrides.Count == 0)) return profiles;
            var catalog = new ShortcutCatalog();
            foreach (var profile in settings.Profiles) catalog.KeepSupported(profile.Keys);
            foreach (var target in settings.Targets)
                catalog.KeepSupported(target.Value.Overrides, profiles.Assigned(target.Key).Keys);
            return profiles;
        }

        internal void Reload()
        {
            var stamp = DateTime.MinValue;
            try
            {
                if (Text != Caption) Text = Caption;
                stamp = File.GetLastWriteTimeUtc(_store.ShortcutFilePath);
                if (stamp == _loaded) return;
                var settings = ReadProfiles(_store.LoadShortcuts());
                var keys = settings.Effective(_target.Id);
                if (keys.Count > 0)
                {
                    var catalog = new ShortcutCatalog();
                    if (!catalog.Valid(keys)) throw new InvalidDataException();
                    _store.ValidateShortcutKeys(ReservedKeyCheck(settings, catalog, _target.Id));
                }
                if (!ShortcutRuntime.IsCurrent(keys))
                {
                    ShortcutRuntime.Apply(keys);
                    Text = Caption;
                    _refresh();
                }
                Text = Caption;
                _loaded = stamp;
            }
            catch (ShortcutInUseException ex)
            {
                _loaded = stamp;
                _report(ex.Message);
            }
            catch (Exception ex)
            {
                // A damaged optional profile must never prevent the target window from starting.
                Trace.TraceWarning("Cannot apply keyboard shortcuts: " + ex.GetType().Name);
            }
        }

        private void Edit()
        {
            ShortcutProfiles profiles;
            try { profiles = ReadProfiles(_store.LoadShortcuts()); }
            catch (Exception)
            {
                MessageBox.Show(_owner, UiLocalization.Text("Shortcuts.ReadFailed", "Could not read the shortcut settings. The original file was preserved."),
                    UiLocalization.WithoutMnemonic(Caption), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var editor = new ShortcutManagerForm(profiles, _target.Id, TargetManagerForm.DisplayName(_target),
                () => Save(profiles), _store.ExportShortcuts))
            {
                if (editor.ShowDialog(_owner) != DialogResult.OK) return;
            }
            _loaded = DateTime.MinValue;
            Reload();
        }

        private static Action<string, int, int, int> ReservedKeyCheck(ShortcutProfiles profiles, ShortcutCatalog catalog,
            string loadingTarget = null)
        {
            return (id, modifiers, key, talk) =>
            {
                if (modifiers != 0) CheckGlobalKey(profiles, catalog, modifiers, key, false, loadingTarget);
                if (loadingTarget == null || id == loadingTarget) CheckTalk(profiles, catalog, id, talk);
            };
        }

        private bool Save(ShortcutProfiles profiles)
        {
            string error;
            try
            {
                var catalog = new ShortcutCatalog();
                if (!profiles.Settings.Profiles.All(catalog.ValidProfile) ||
                    !profiles.Settings.Targets.Keys.All(id => catalog.Valid(profiles.Effective(id))))
                    error = UiLocalization.Text("Shortcuts.InvalidSettings", "Some shortcuts conflict or are invalid. Review them before saving.");
                else if (_store.TrySaveShortcuts(profiles.Settings, ReservedKeyCheck(profiles, catalog))) return true;
                else error = UiLocalization.Text("Shortcuts.Stale", "Another window changed these settings. Reopen the shortcut manager and try again.");
            }
            catch (ShortcutInUseException ex) { error = ex.Message; }
            catch (Exception)
            {
                error = UiLocalization.Text("Shortcuts.SaveError", "Cannot save shortcuts. Check the configuration folder and target settings.");
            }
            MessageBox.Show(Form.ActiveForm ?? _owner, error, UiLocalization.WithoutMnemonic(Caption),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        internal static void SaveOptions(TargetCatalogStore store, string id, AppConfigSnapshot before,
            AppConfigSnapshot after, bool hotKeyChanged, Func<bool> save)
        {
            void Persist()
            {
                if (!save()) throw new InvalidOperationException(UiLocalization.Text(
                    "MainForm.Status.SaveConfigFailedPrefix", "Save config failed: "));
            }

            int talk = VoiceChatPreferences.NormalizeTalkVirtualKey(after.VoiceChat.TalkVirtualKey);
            bool talkChanged = VoiceChatPreferences.NormalizeTalkVirtualKey(before?.VoiceChat.TalkVirtualKey ?? 0) != talk;
            if (store == null || ((!hotKeyChanged || after.MainWindowHotKeyEnabled == false) && !talkChanged))
            {
                Persist();
                return;
            }
            store.WithShortcuts(settings =>
            {
                var profiles = ReadProfiles(settings);
                var catalog = new ShortcutCatalog();
                if (hotKeyChanged && after.MainWindowHotKeyEnabled != false)
                    CheckGlobalKey(profiles, catalog, after.MainWindowHotKeyModifiers, after.MainWindowHotKeyVirtualKey, true);
                if (talkChanged) CheckTalk(profiles, catalog, id, talk);
                Persist();
            });
        }

        internal static void CheckTalk(ShortcutProfiles profiles, ShortcutCatalog catalog, string target, int talk)
        {
            var action = catalog.TalkConflict(profiles.Effective(target), talk);
            if (action != null)
                throw new ShortcutInUseException(string.Format(UiLocalization.Text("Shortcuts.TalkReserved", "“{0}” conflicts with the talk key {1}. Choose a different key."),
                    action.Name, ShortcutRuntime.Format((Keys)talk)));
        }

        internal static void CheckGlobalKey(ShortcutProfiles profiles, ShortcutCatalog catalog, int modifiers, int code, bool defaults,
            string loadingTarget = null)
        {
            if ((modifiers & MainWindowHotKeyConfig.ModifierWindows) != 0) return;
            Keys key = (Keys)code;
            if ((modifiers & MainWindowHotKeyConfig.ModifierAlt) != 0) key |= Keys.Alt;
            if ((modifiers & MainWindowHotKeyConfig.ModifierControl) != 0) key |= Keys.Control;
            if ((modifiers & MainWindowHotKeyConfig.ModifierShift) != 0) key |= Keys.Shift;
            if (key == (Keys.Alt | Keys.NumPad1)) key = Keys.Alt | Keys.D1;
            if (key == (Keys.Alt | Keys.NumPad2)) key = Keys.Alt | Keys.D2;
            var layers = loadingTarget == null
                ? profiles.Settings.Profiles.Select(p => p.Keys).Concat(profiles.Settings.Targets.Values.Select(t => t.Overrides))
                : new[] { profiles.Effective(loadingTarget) };
            var match = layers.SelectMany(layer => layer).FirstOrDefault(pair => (Keys)pair.Value == key ||
                (pair.Value != 0 && ((Keys)pair.Value | Keys.Shift) == key && pair.Key.StartsWith("Navigate.", StringComparison.Ordinal)));
            ShortcutEntry action = null;
            if (match.Key != null) catalog.Entries.TryGetValue(match.Key, out action);
            if (action == null && defaults)
                action = catalog.AllDefaults.FirstOrDefault(e => e.Default == key || e.Alternate == key ||
                    (e.Kind == ShortcutKind.Navigation && (e.Default | Keys.Shift) == key));
            if (action != null)
                throw new ShortcutInUseException(string.Format(UiLocalization.Text("Shortcuts.GlobalInUse", "{0} conflicts with the global show/hide shortcut and “{1}”. Choose another key or change the global shortcut in Settings > Options."),
                    ShortcutRuntime.Format(key), action.Name));
        }

        private sealed class ShortcutInUseException : InvalidOperationException
        {
            internal ShortcutInUseException(string message) : base(message) { }
        }
    }
}
