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
        private readonly ComboBox _profile = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _scope = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _search = new TextBox();
        private readonly TreeView _categories = new TreeView
        {
            Dock = DockStyle.Fill, HideSelection = false, TabIndex = 2, ShowLines = false
        };
        private readonly ListView _commands = new ListView
        {
            Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false, View = View.Details,
            TabIndex = 3, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        private readonly Button _edit;
        private readonly Button _reset;
        private readonly Dictionary<Keys, string> _formatted = new Dictionary<Keys, string>();

        private bool Shared => _scope.SelectedIndex == 1;
        private ShortcutProfile Profile => _profiles.Assigned(_target);
        private Dictionary<string, int> Layer => Shared ? Profile.Keys : _profiles.Overrides(_target);
        private Dictionary<string, int> Current => Shared ? Profile.Keys : _profiles.Effective(_target);
        private ShortcutEntry Selected => _commands.SelectedItems.Count == 0 ? null : (ShortcutEntry)_commands.SelectedItems[0].Tag;
        private ShortcutCategory Category => (ShortcutCategory)_categories.SelectedNode?.Tag;
        private string DefaultName => UiLocalization.Text("Shortcuts.Default", "Default profile");
        private static string ListName => UiLocalization.Text("Shortcuts.List", "Shortcut list");

        internal ShortcutManagerForm(ShortcutProfiles profiles, string target, string displayName, Func<bool> save = null)
        {
            _profiles = profiles;
            _target = target;
            Text = string.Format(UiLocalization.Text("Shortcuts.Title", "Keyboard shortcuts · {0}"), displayName);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(910, 560);
            MinimumSize = new Size(740, 460);
            ShowInTaskbar = false;
            UiTheme.ApplyForm(this);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4,
                Padding = new Padding(UiTheme.OuterPadding), TabStop = false };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 74));
            for (int i = 0; i < 4; i++)
                layout.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            var header = BuildHeader(displayName);
            layout.Controls.Add(header, 0, 0);
            layout.SetColumnSpan(header, 2);
            var searchRow = BuildSearch();
            layout.Controls.Add(searchRow, 0, 1);
            layout.SetColumnSpan(searchRow, 2);

            _categories.AccessibleName = UiLocalization.Text("Shortcuts.Categories", "Categories");
            UiTheme.ApplyTreeView(_categories);
            foreach (var group in _catalog.Categories)
            {
                var node = _categories.Nodes.Add(group.Name);
                node.Tag = group;
                foreach (var child in group.Children) node.Nodes.Add(child.Name).Tag = child;
            }
            _categories.SelectedNode = _categories.Nodes[0];
            _categories.AfterSelect += (sender, args) =>
            {
                if (_search.TextLength > 0) _search.Clear();
                else RefreshList();
            };
            _categories.Enter += (sender, args) => _search.Clear();
            layout.Controls.Add(_categories, 0, 2);
            BuildList();
            layout.Controls.Add(_commands, 1, 2);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                TabStop = false, TabIndex = 4, FlowDirection = FlowDirection.RightToLeft };
            _edit = ButtonFor(UiLocalization.Text("Shortcuts.Record", "&Edit"), 0, UiGlyph.Command, Record);
            _reset = ButtonFor(UiLocalization.Text("Shortcuts.ResetDefault", "&Reset to default"), 1, UiGlyph.Refresh, () => Change(null));
            var ok = ButtonFor(UiLocalization.Text("Common.OK", "&OK"), 2, UiGlyph.Ok, () =>
            {
                if (save == null || save()) DialogResult = DialogResult.OK;
            });
            ok.Name = "Save";
            var cancel = ButtonFor(UiLocalization.Text("Common.Cancel", "&Cancel"), 3, UiGlyph.Cancel, () => DialogResult = DialogResult.Cancel);
            CancelButton = cancel;
            footer.Controls.AddRange(new Control[] { cancel, ok, _reset, _edit });
            layout.Controls.Add(footer, 0, 3);
            layout.SetColumnSpan(footer, 2);
            RefreshProfiles();
            ActiveControl = _categories;
        }

        private Control BuildHeader(string displayName)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 5,
                RowCount = 1, TabIndex = 0, TabStop = false };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            UiTheme.ApplyComboBox(_profile);
            UiTheme.ApplyComboBox(_scope);
            AddField(row, _profile, UiLocalization.Text("Shortcuts.Profile", "&Profile"));
            _profile.SelectionChangeCommitted += (sender, args) => SelectProfile();
            AddField(row, _scope, UiLocalization.Text("Shortcuts.Scope", "&Apply to"));
            _scope.Items.Add(string.Format(UiLocalization.Text("Shortcuts.TargetOnly", "This target only · {0}"), displayName));
            _scope.Items.Add(UiLocalization.Text("Shortcuts.AllUsers", "Shared profile · All linked targets"));
            _scope.SelectedIndex = 0;
            _scope.SelectedIndexChanged += (sender, args) => RefreshList();
            var menu = ProfileMenu();
            var manage = ButtonFor(UiLocalization.Text("Shortcuts.Manage", "&Manage profiles"), 4, UiGlyph.Command, null);
            manage.Name = "ManageProfiles";
            manage.ContextMenu = menu;
            manage.Click += (s, e) => menu.Show(manage, new Point(0, manage.Height));
            manage.Disposed += (s, e) => menu.Dispose();
            row.Controls.Add(manage);
            return row;
        }

        private Control BuildSearch()
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2,
                RowCount = 1, TabIndex = 1, TabStop = false };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            UiTheme.ApplyTextBox(_search, false, false);
            AddField(row, _search, UiLocalization.Text("Shortcuts.Search", "&Find"));
            _search.TextChanged += (sender, args) => RefreshList();
            _search.KeyDown += (sender, args) =>
            {
                if (args.KeyData != Keys.Enter && args.KeyData != Keys.Down) return;
                args.SuppressKeyPress = true;
                _commands.Focus();
            };
            return row;
        }

        private void BuildList()
        {
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Action", "Action"));
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Current", "Shortcut"));
            _commands.Columns.Add(UiLocalization.Text("Shortcuts.Standard", "Default"));
            _commands.ItemActivate += (sender, args) => Record();
            _commands.SelectedIndexChanged += (sender, args) => UpdateActions();
            _commands.KeyDown += (sender, args) =>
            {
                if (args.KeyData != Keys.Delete) return;
                args.SuppressKeyPress = true;
                if (Selected != null && Selected.Read(Current) != Keys.None) Change(Keys.None);
            };
            _commands.ClientSizeChanged += (sender, args) =>
            {
                int width = _commands.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
                if (width < 100) return;
                int keyWidth = Math.Max(110, width / 4);
                _commands.Columns[0].Width = Math.Max(150, width - keyWidth * 2);
                _commands.Columns[1].Width = _commands.Columns[2].Width = keyWidth;
            };
            UiTheme.ApplyListView(_commands);
            var menu = ActionMenu();
            _commands.ContextMenu = menu;
            _commands.Disposed += (sender, args) => menu.Dispose();
        }

        private static void AddField(TableLayoutPanel row, Control field, string label)
        {
            row.Controls.Add(new Label { Text = label, AutoSize = true, TabIndex = row.Controls.Count,
                Anchor = AnchorStyles.Left, TabStop = false });
            field.AccessibleName = UiLocalization.WithoutMnemonic(label);
            field.TabIndex = row.Controls.Count;
            field.Dock = DockStyle.Fill;
            row.Controls.Add(field);
        }

        private static Button ButtonFor(string text, int tabIndex, UiGlyph glyph, Action action)
        {
            var button = UiControlFactory.CreateDialogButton(text, UiLocalization.WithoutMnemonic(text), tabIndex, glyph);
            if (action != null) button.Click += (sender, args) => action();
            return button;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                _search.Focus();
                _search.SelectAll();
                return true;
            }
            if (_search.TextLength > 0 && keyData == Keys.Tab && _search.Focused)
            {
                _commands.Focus();
                return true;
            }
            if (_search.TextLength > 0 && keyData == (Keys.Shift | Keys.Tab) && _commands.Focused)
            {
                _search.Focus();
                return true;
            }
            if (keyData == Keys.Escape && _search.TextLength > 0 && !_profile.DroppedDown && !_scope.DroppedDown)
            {
                _search.Clear();
                _categories.Focus();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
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
            var entries = terms.Length == 0 ? Category.Actions : _catalog.Categories.SelectMany(group => group.Actions);
            int index = 0;
            _commands.BeginUpdate();
            try
            {
                _commands.Items.Clear();
                foreach (var entry in entries)
                {
                    var key = Format(entry.Read(keys));
                    var name = entry.Name;
                    if (terms.Length > 0)
                    {
                        var group = entry.Category.Name;
                        var text = (name + " " + group + " " + _catalog.DescribeScope(entry.Scope) + " " + key).Replace(" ", "");
                        if (terms.Any(term => text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0)) continue;
                        name += " · " + group;
                    }
                    if (entry.Id == selected) index = _commands.Items.Count;
                    _commands.Items.Add(new ListViewItem(new[] { name, key, Format(entry.Default) }) { Tag = entry });
                }
                _commands.AccessibleName = _commands.Items.Count == 0 ? UiLocalization.Text("Shortcuts.NoResults", "No matching shortcuts") : ListName;
            }
            finally { _commands.EndUpdate(); }
            // A search by the old key stops matching after a rebind. Keep the edited command under the cursor.
            if (selected != null && terms.Length > 0 && (_commands.Items.Count == 0 ||
                ((ShortcutEntry)_commands.Items[index].Tag).Id != selected))
            {
                var category = _catalog.Entries[selected].Category;
                _categories.SelectedNode = _categories.Nodes.Cast<TreeNode>()
                    .SelectMany(n => n.Nodes.Cast<TreeNode>().Prepend(n)).Single(n => n.Tag == category);
                _search.Clear();
                RefreshList(selected);
                return;
            }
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
            _reset.Enabled = item != null && Layer.ContainsKey(item.Id);
            _reset.Text = Shared ? UiLocalization.Text("Shortcuts.ResetDefault", "&Reset to default") : UiLocalization.Text("Shortcuts.Inherit", "Inhe&rit profile");
            _reset.AccessibleName = UiLocalization.WithoutMnemonic(_reset.Text);
        }
    }
}
