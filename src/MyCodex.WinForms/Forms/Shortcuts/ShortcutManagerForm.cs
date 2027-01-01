using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal sealed partial class ShortcutManagerForm : Form
    {
        private readonly ShortcutProfiles _profiles;
        private readonly string _target;
        private readonly ShortcutCatalog _catalog = new ShortcutCatalog();
        private readonly ComboBox _profile = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        private readonly ComboBox _scope = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400 };
        private readonly TextBox _search = new TextBox { Width = 345 };
        private readonly CheckBox _changed = new ThemedCheckBox { AutoSize = true };
        private readonly ListView _commands = new ListView
        {
            Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false, View = View.Details,
            HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        private readonly Button _rename;
        private readonly Button _edit;
        private readonly Button _clear;
        private readonly Button _reset;
        private readonly List<ShortcutEntry> _ordered;
        private readonly Dictionary<string, string> _titles;
        private readonly Dictionary<Keys, string> _formatted = new Dictionary<Keys, string>();

        private bool Shared => _scope.SelectedIndex == 1;
        private ShortcutProfile Profile => _profiles.Assigned(_target);
        private Dictionary<string, int> Layer => Shared ? Profile.Keys : _profiles.Overrides(_target);
        private Dictionary<string, int> Current => Shared ? Profile.Keys : _profiles.Effective(_target);
        private ShortcutEntry Selected => _commands.SelectedItems.Count == 0 ? null : (ShortcutEntry)_commands.SelectedItems[0].Tag;
        private string DefaultName => UiLocalization.Text("Shortcuts.Default", "Default profile");

        internal ShortcutManagerForm(ShortcutProfiles profiles, string target, string displayName, Func<bool> save = null)
        {
            _profiles = profiles;
            _target = target;
            _titles = _catalog.Entries.Values.Select(x => x.Scope).Distinct().ToDictionary(x => x, _catalog.DescribeScope);
            _ordered = _catalog.Entries.Values.OrderBy(x => x.Scope == "Main" ? 0 : x.Kind == ShortcutKind.Command ? 1 : 2)
                .ThenBy(x => _titles[x.Scope]).ThenBy(x => x.Name).ToList();
            Text = string.Format(UiLocalization.Text("Shortcuts.Title", "Keyboard shortcuts · {0}"), displayName);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(980, 640);
            MinimumSize = new Size(740, 500);
            ShowInTaskbar = false;
            UiTheme.ApplyForm(this);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
                Padding = new Padding(UiTheme.OuterPadding), AutoScroll = true };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 6; i++)
                layout.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var profilesRow = Row(layout, 0);
            AddField(profilesRow, _profile, UiLocalization.Text("Shortcuts.Profile", "&Profile"));
            UiTheme.ApplyComboBox(_profile);
            _profile.SelectionChangeCommitted += (sender, args) => SelectProfile();
            AddAction(profilesRow, UiLocalization.Text("Shortcuts.New", "&New"), UiGlyph.NewSession, () => CreateProfile(null));
            AddAction(profilesRow, UiLocalization.Text("Shortcuts.Duplicate", "&Duplicate"), UiGlyph.FileChange, () => CreateProfile(Current));
            _rename = AddAction(profilesRow, UiLocalization.Text("Shortcuts.Rename", "Rena&me"), UiGlyph.FileChange, Rename);
            AddAction(profilesRow, UiLocalization.Text("Shortcuts.Import", "&Import"), UiGlyph.Download, Import);
            AddAction(profilesRow, UiLocalization.Text("Shortcuts.Export", "E&xport"), UiGlyph.Workspace, Export);

            var scopeRow = Row(layout, 1);
            AddField(scopeRow, _scope, UiLocalization.Text("Shortcuts.Scope", "&Apply to"));
            UiTheme.ApplyComboBox(_scope);
            _scope.Items.Add(string.Format(UiLocalization.Text("Shortcuts.TargetOnly", "This target only · {0}"), displayName));
            _scope.Items.Add(UiLocalization.Text("Shortcuts.AllUsers", "Shared profile · All targets using this profile"));
            _scope.SelectedIndex = 0;
            _scope.SelectedIndexChanged += (sender, args) => RefreshList();

            var searchRow = Row(layout, 2);
            AddField(searchRow, _search, UiLocalization.Text("Shortcuts.Search", "&Find action, window or key"));
            UiTheme.ApplyTextBox(_search, false, false);
            _search.TextChanged += (sender, args) => RefreshList();
            _search.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter && args.KeyCode != Keys.Down) return;
                args.SuppressKeyPress = true;
                _commands.Focus();
            };
            _changed.Text = UiLocalization.Text("Shortcuts.Modified", "Onl&y changes in this scope");
            _changed.CheckedChanged += (sender, args) => RefreshList();
            searchRow.Controls.Add(_changed);

            _commands.AccessibleName = UiLocalization.Text("Shortcuts.List", "Shortcut list");
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Action", "Action"), 250);
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Current", "Shortcut"), 150);
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Where", "Where"), 240);
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.From", "Source"), 120);
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Standard", "Default"), 134);
            _commands.ItemActivate += (sender, args) => Record();
            _commands.SelectedIndexChanged += (sender, args) => UpdateActions();
            _commands.KeyDown += (sender, e) =>
            {
                if (e.KeyData != Keys.Delete) return;
                e.SuppressKeyPress = true;
                Change(Keys.None);
            };
            UiTheme.ApplyListView(_commands);
            layout.Controls.Add(_commands, 0, 3);

            var keyRow = Row(layout, 4);
            _edit = AddAction(keyRow, UiLocalization.Text("Shortcuts.Record", "&Edit"), UiGlyph.Command, Record);
            _clear = AddAction(keyRow, UiLocalization.Text("Shortcuts.Clear", "C&lear"), UiGlyph.Delete, () => Change(Keys.None));
            _reset = AddAction(keyRow, UiLocalization.Text("Shortcuts.Reset", "&Reset"), UiGlyph.Refresh, () => Change(null));
            AddAction(keyRow, UiLocalization.Text("Shortcuts.ResetAll", "Rese&t all"), UiGlyph.Refresh, ResetAll);
            var footer = Row(layout, 5);
            footer.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false,
                Text = UiLocalization.Text("Shortcuts.OptionsHint", "Set the send mode, talk key and global show/hide shortcut in Settings > Options.") });
            var saveButton = AddAction(footer, UiLocalization.Text("Shortcuts.Save", "&Save"), UiGlyph.Ok, () =>
            {
                if (save == null || save()) DialogResult = DialogResult.OK;
            });
            saveButton.Name = "Save";
            CancelButton = AddAction(footer, UiLocalization.Text("Shortcuts.Cancel", "&Cancel"), UiGlyph.Cancel, () => DialogResult = DialogResult.Cancel);
            RefreshProfiles();
            ActiveControl = _search;
        }

        private static FlowLayoutPanel Row(TableLayoutPanel layout, int row)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            layout.Controls.Add(panel, 0, row);
            return panel;
        }

        private static void AddField(FlowLayoutPanel row, Control field, string label)
        {
            row.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            field.AccessibleName = UiLocalization.WithoutMnemonic(label);
            row.Controls.Add(field);
        }

        private static Button AddAction(FlowLayoutPanel row, string text, UiGlyph glyph, Action action)
        {
            var button = new Button { Text = text, AccessibleName = UiLocalization.WithoutMnemonic(text), AutoSize = true };
            UiTheme.ApplyButton(button, glyph);
            button.Click += (sender, args) => action();
            row.Controls.Add(button);
            return button;
        }

        private string Format(Keys key)
        {
            if (!_formatted.TryGetValue(key, out var text)) _formatted[key] = text = ShortcutRuntime.Format(key);
            return text;
        }

        private void RefreshList(string selected = null)
        {
            string[] terms = _search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var keys = Current;
            var layer = Layer;
            int index = 0;
            _commands.BeginUpdate();
            try
            {
                _commands.Items.Clear();
                var rows = new List<ListViewItem>();
                foreach (var entry in _ordered)
                {
                    if (_changed.Checked && !layer.ContainsKey(entry.Id)) continue;
                    var key = Format(entry.Read(keys));
                    var title = _titles[entry.Scope];
                    if (terms.Length > 0)
                    {
                        string text = (entry.Name + title + key).Replace(" ", "");
                        if (terms.Any(term => text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0)) continue;
                    }
                    string source = !Shared && layer.ContainsKey(entry.Id) ? UiLocalization.Text("Shortcuts.Local", "Target")
                        : Profile.Keys.ContainsKey(entry.Id) ? UiLocalization.Text("Shortcuts.Shared", "Profile") : UiLocalization.Text("Shortcuts.BuiltIn", "Default");
                    if (entry.Id == selected) index = rows.Count;
                    rows.Add(new ListViewItem(new[] { entry.Name, key, title, source, Format(entry.Default) }) { Tag = entry });
                }
                _commands.Items.AddRange(rows.ToArray());
            }
            finally { _commands.EndUpdate(); }
            if (_commands.Items.Count > 0)
            {
                var item = _commands.Items[index];
                item.Selected = item.Focused = true;
                item.EnsureVisible();
            }
            UpdateActions();
        }

        private void UpdateActions()
        {
            var item = Selected;
            _edit.Enabled = item != null;
            _clear.Enabled = item != null && item.Read(Current) != Keys.None;
            _reset.Enabled = item != null && Layer.ContainsKey(item.Id);
            _reset.Text = Shared ? UiLocalization.Text("Shortcuts.ResetDefault", "&Reset to default") : UiLocalization.Text("Shortcuts.Inherit", "Inhe&rit profile");
            _reset.AccessibleName = UiLocalization.WithoutMnemonic(_reset.Text);
        }
    }
}
