using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;
using Kind = MyCodex.Application.Services.MessageElementKind;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageTextPresentation : IDisposable
    {
        private readonly Font _body = UiTheme.CreateUiFont(UiTheme.ReadingFontSize, FontStyle.Regular);
        private readonly Font _heading = UiTheme.CreateUiFont(UiTheme.SubtitleFontSize, FontStyle.Bold);
        private readonly Font _code = UiTheme.CreateCodeFont(UiTheme.ReadingFontSize, FontStyle.Regular);
        private readonly Font _link = UiTheme.CreateUiFont(UiTheme.ReadingFontSize, FontStyle.Underline);
        private readonly Dictionary<FontStyle, Font> _styles = new Dictionary<FontStyle, Font>();

        internal static string Describe(MessageElement e)
        {
            string name;
            switch (e.Kind)
            {
                case Kind.Heading: name = string.Format(UiLocalization.Text("MessageText.Heading", "Heading {0}"), e.Level); break;
                case Kind.Quote: name = UiLocalization.Text("MessageText.Quote", "Quote"); break;
                case Kind.Code:
                    name = string.Format(UiLocalization.Text("MessageText.Code", "{0} code, {1} lines"), e.Language, e.Value.Split('\n').Length).Trim();
                    break;
                case Kind.InlineCode: name = UiLocalization.Text("MessageText.Inline", "Inline code"); break;
                case Kind.Link: name = UiLocalization.Text("MessageText.Link", "Link"); break;
                case Kind.Image: name = UiLocalization.Text("MessageText.Image", "Image"); break;
                case Kind.File: name = UiLocalization.Text("MessageText.File", "File or folder"); break;
                case Kind.Task: name = e.IsChecked ? UiLocalization.Text("MessageText.Checked", "Checked") : UiLocalization.Text("MessageText.Unchecked", "Unchecked"); break;
                case Kind.List: name = UiLocalization.Text("MessageText.List", "List"); break;
                case Kind.Item: name = UiLocalization.Text("MessageText.Item", "List item"); break;
                case Kind.Table: name = UiLocalization.Text("MessageText.Table", "Table"); break;
                case Kind.Separator: return UiLocalization.Text("MessageText.Separator", "Separator");
                case Kind.Command: name = UiLocalization.Text("MessageText.Command", "Command"); break;
                default: name = UiLocalization.Text("MessageText.Paragraph", "Paragraph"); break;
            }
            return name + "  " + e.Caption;
        }

        public void Apply(RichTextBox box, MessageTextDocument document)
        {
            box.Font = _body;
            box.ForeColor = UiTheme.TextColor;
            box.BackColor = UiTheme.CardBackColor;
            box.Text = document.Text;
            bool dark = UiTheme.CurrentMode == UiThemeMode.Dark;
            foreach (var e in document.Elements)
            {
                if (e.Kind == Kind.Heading || e.Kind == Kind.Quote || e.Kind == Kind.Code)
                {
                    box.Select(e.Start, e.End - e.Start);
                    if (e.Kind == Kind.Heading) box.SelectionFont = _heading;
                    else if (e.Kind == Kind.Quote) box.SelectionColor = UiTheme.MutedTextColor;
                    else
                    {
                        box.SelectionFont = _code;
                        box.SelectionBackColor = dark ? UiTheme.SubtleBackColor : Color.FromArgb(243, 245, 248);
                    }
                }
                if (e.Kind == Kind.InlineCode || e.Kind == Kind.Link || e.Kind == Kind.File || e.Kind == Kind.Image)
                {
                    box.Select(e.Start, e.End - e.Start);
                    box.SelectionFont = e.Kind == Kind.InlineCode && e.Caption != null ? _code : _link;
                    box.SelectionColor = dark ? Color.FromArgb(147, 197, 253) : Color.FromArgb(11, 99, 206);
                }
            }
            foreach (var style in document.Styles)
            {
                if (style.Length <= 0) continue;
                box.Select(style.Start, style.Length);
                if (!_styles.TryGetValue(style.Style, out var font))
                    _styles.Add(style.Style, font = new Font(_body, style.Style));
                box.SelectionFont = font;
            }
            box.Select(0, 0);
        }

        public void Dispose()
        {
            foreach (var font in _styles.Values) font.Dispose();
            _body.Dispose();
            _heading.Dispose();
            _code.Dispose();
            _link.Dispose();
        }
    }
}
