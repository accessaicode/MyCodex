using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    // A target has its own process. Publish a new snapshot only after a successful save.
    internal static partial class ShortcutRuntime
    {
        private sealed class Snapshot
        {
            internal readonly Dictionary<string, int> Values;
            internal readonly Dictionary<string, Dictionary<Keys, Keys>> Mappings =
                new Dictionary<string, Dictionary<Keys, Keys>>();

            internal Snapshot(Dictionary<string, int> keys)
            {
                Values = new Dictionary<string, int>();
                if (keys.Count == 0) return;
                var catalog = new ShortcutCatalog();
                foreach (string id in keys.Keys)
                {
                    if (!catalog.Entries.TryGetValue(id, out var entry)) continue;
                    Values.Add(id, keys[id]);
                    if (!Mappings.TryGetValue(entry.Scope, out var map))
                        Mappings[entry.Scope] = map = new Dictionary<Keys, Keys>();
                    Bind(map, entry.Default, entry.Read(keys));
                    if (entry.Kind == ShortcutKind.Navigation)
                    {
                        Keys next = entry.Read(keys);
                        Bind(map, entry.Default | Keys.Shift, next == Keys.None ? Keys.None : next | Keys.Shift);
                    }
                }
            }

            private static void Bind(Dictionary<Keys, Keys> map, Keys standard, Keys next)
            {
                if (!map.ContainsKey(standard)) map.Add(standard, Keys.None);
                if (next != Keys.None) map[next] = standard;
            }
        }

        private static volatile Snapshot _current = new Snapshot(new Dictionary<string, int>());

        internal static bool IsCurrent(Dictionary<string, int> keys)
        {
            var current = _current.Values;
            if (keys.Count != current.Count) return false;
            foreach (var pair in keys)
                if (!current.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
            return true;
        }

        internal static void Apply(Dictionary<string, int> keys)
        {
            var old = _current.Values;
            _current = new Snapshot(keys);
            RefreshOpenWindows(old, _current.Values);
        }

        internal static Keys Map(string scope, Keys pressed)
        {
            return _current.Mappings.TryGetValue(scope, out var map) && map.TryGetValue(pressed, out var mapped)
                ? mapped : pressed;
        }

        internal static Keys Get(string id, Keys fallback)
        {
            return _current.Values.TryGetValue(id, out int key) ? (Keys)key : fallback;
        }

        internal static bool Matches(string id, Keys pressed, Keys standard)
        {
            return pressed != Keys.None && pressed == Get(id, standard);
        }

        internal static bool IsRefresh(string window, KeyEventArgs e)
        {
            return _current.Values.TryGetValue("Refresh." + window, out int key)
                ? key != 0 && e.KeyData == (Keys)key : e.KeyCode == Keys.F5 && Map(window, e.KeyData) == e.KeyData;
        }

        internal static bool InvokeMenu(MenuItem item, EventHandler refresh)
        {
            refresh(item.Parent, EventArgs.Empty);
            if (!item.Enabled) return false;
            item.PerformClick();
            return true;
        }

        internal static void BindMenu(string id, Shortcut standard, params MenuItem[] items)
        {
            Keys key = Get(id, (Keys)standard);
            var shortcut = MenuKey(id, standard);
            foreach (var item in items)
            {
                item.Shortcut = shortcut;
                string label = item.Text.Split('\t')[0];
                item.Text = key != Keys.None && shortcut == Shortcut.None ? label + "\t" + Format(key) : label;
            }
        }

        internal static Shortcut MenuKey(string id, Shortcut standard)
        {
            var key = (Shortcut)Get(id, (Keys)standard);
            return Enum.IsDefined(typeof(Shortcut), key) ? key : Shortcut.None;
        }

        internal static string Caption(string id, string raw)
        {
            var values = _current.Values;
            if (values.Count == 0) return raw;
            switch (id)
            {
                case "MessageSearchForm.Tip":
                case "MessageSearchForm.InMessageTip":
                case "MessageText.Hint":
                case "MessageText.Help":
                    return values.ContainsKey("Find.Backwards") || _current.Mappings.ContainsKey("StructuredMessageViewerForm")
                        ? ViewerHelp(raw) : raw;
                case "SubAgentWorkbenchForm.Observation":
                case "SubAgentWorkbenchForm.RefreshFailed":
                    var refresh = Get("Refresh." + id.Split('.')[0], Keys.F5);
                    if (refresh != Keys.None) return raw.Replace("F5", Format(refresh));
                    if (id == "SubAgentWorkbenchForm.Observation") return UiLocalization.Text("Shortcuts.Observe", "Updates as agents work. Press Enter for history.");
                    return UiLocalization.Text("Shortcuts.RefreshFailed", "Refresh failed. Status may be outdated.");
                case "AuthenticationSavedAccounts.PickerHint":
                    var accounts = Get("AuthenticationCenter.Button.Accounts", Keys.Alt | Keys.T);
                    return accounts == Keys.None ? UiLocalization.Text("Shortcuts.AccountsTip", "Open Saved accounts in Authentication Center to manage accounts.")
                        : raw.Replace("Alt+T", Format(accounts));
                case "ScreenReaderSettingsForm.Description.Scenarios.ManualBrowse":
                    if (_current.Mappings.ContainsKey("Reading"))
                        return UiLocalization.Text("Shortcuts.ManualHint", "Manual reading reads messages and terminal output line by line. See Keyboard shortcuts for your bindings.");
                    break;
            }
            return NativeCaption(id, raw, values);
        }

        private static string NativeCaption(string id, string raw, Dictionary<string, int> values)
        {
            if (!values.TryGetValue(ShortcutCatalog.Canonical(id), out var value)) return raw;
            string text = Regex.Replace(raw, @"\s*\(&[A-Za-z0-9]\)|(?<!&)&(?=[A-Za-z0-9])", "");
            return value == 0 ? text : text + "(&" + (char)(value & (int)Keys.KeyCode) + ")";
        }

        private static string ViewerHelp(string raw)
        {
            raw = Regex.Replace(raw, @"Shift\+(?:Enter|回车)|(?<!\S)(Ctrl\+Shift\+G|Ctrl\+[FG]|F1|Shift\+comma|Shift 加逗号|Comma|逗号|[HQKGFPCJLIXTS])(?= )",
                match =>
                {
                    switch (match.Value)
                    {
                        case "Shift+Enter":
                        case "Shift+回车":
                            if (!_current.Values.TryGetValue("Find.Backwards", out int backwards)) return match.Value;
                            return Format(backwards == 0 ? Keys.Alt | Keys.P : (Keys)backwards);
                        case "Ctrl+F": return Format(Get("Viewer.Find", Keys.Control | Keys.F));
                        case "Ctrl+G": return Format(Get("Viewer.Next", Keys.Control | Keys.G));
                        case "Ctrl+Shift+G": return Format(Get("Viewer.Previous", Keys.Control | Keys.Shift | Keys.G));
                        case "F1": return Format(Get("Viewer.Help", Keys.F1));
                        case "Comma":
                        case "逗号":
                        case "Shift+comma":
                        case "Shift 加逗号":
                            if (!_current.Values.ContainsKey("Navigate.Block")) return match.Value;
                            var key = Get("Navigate.Block", Keys.Oemcomma);
                            return Format(match.Value.StartsWith("Shift", StringComparison.Ordinal) && key != Keys.None ? key | Keys.Shift : key);
                        default: return Format(Get("Navigate." + match.Value, (Keys)match.Value[0]));
                    }
                });
            var copy = Get("Viewer.Copy", Keys.Control | Keys.C);
            if (copy != (Keys.Control | Keys.C) && raw.Contains("Ctrl+C  "))
            {
                var hint = "Ctrl+C  " + UiLocalization.WithoutMnemonic(UiLocalization.Text(
                    "StructuredMessageViewerForm.Menu.CopySelection", "Copy Selected Text(&Y)"));
                if (copy != Keys.None)
                    hint += Environment.NewLine + Format(copy) + "  " + UiLocalization.Text("Shortcuts.Viewer.Copy", "Copy code or image");
                raw = Regex.Replace(raw, @"(?m)^Ctrl\+C  [^\r\n]*", hint);
            }
            if (_current.Values.Keys.Any(x => Regex.IsMatch(x, @"^Navigate\.[1-6]$")))
            {
                var catalog = new ShortcutCatalog();
                var levels = Enumerable.Range(1, 6).Select(n => catalog.Entries["Navigate." + n]);
                raw = Regex.Replace(raw, @"(?m)^(?:1 to 6|主键盘 1 到 6)  [^\r\n]*",
                    string.Join(Environment.NewLine, levels.Select(e => Format(e.Read(_current.Values)) + "  " + e.Name)));
            }
            return raw;
        }

        internal static string Format(Keys keys)
        {
            if (keys == Keys.None) return UiLocalization.Text("Shortcuts.None", "Unassigned");
            return new KeysConverter().ConvertToInvariantString(keys).Replace("Oemcomma", ",").Replace("Return", "Enter");
        }
    }
}
