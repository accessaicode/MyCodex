using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;
using MyCodex.WinForms.Theming;
using Kind = MyCodex.Application.Services.MessageElementKind;

namespace MyCodex.WinForms.Forms
{
    public sealed class StructuredMessageViewerForm : Form
    {
        private readonly RichTextBox _contentBox = new RichTextBox();
        private readonly ContextMenu _menu = new ContextMenu();
        private readonly MessageTextPresentation _presentation = new MessageTextPresentation();
        private readonly MessageViewerContext _context;
        private readonly MessageTextDocument _document;
        private readonly MessageElementNavigator _navigator;
        private readonly MessageNavigationFeedback _feedback;
        private MessageElement _current;
        private bool _moving;
        private bool _locating;
        private CancellationTokenSource _imageRequest;
        private string _searchText;
        private readonly bool _conversation;

        public StructuredMessageViewerForm(ChatHistoryItem item) : this(item, null) { }

        internal StructuredMessageViewerForm(ChatHistoryItem item, MessageViewerContext context)
        {
            _context = context;
            item = item ?? new ChatHistoryItem();
            string source = !string.IsNullOrWhiteSpace(item.MarkdownText) ? item.MarkdownText :
                !string.IsNullOrWhiteSpace(item.FullText) ? item.FullText : item.DisplayText;
            _conversation = item.Category == ChatHistoryCategory.Conversation;
            _document = new MessageTextDocument(source, _conversation);
            _navigator = new MessageElementNavigator(_document.Elements);

            SuspendLayout();
            UiTheme.ApplyForm(this);
            Name = "StructuredMessageViewerForm";
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MinimumSize = new Size(480, 320);
            ClientSize = new Size(840, 590);
            Padding = new Padding(12);
            Text = string.IsNullOrWhiteSpace(item.Sender)
                ? UiLocalization.Text("StructuredMessageViewerForm.Title.Content", "Message Content")
                : string.Format(UiLocalization.Text("StructuredMessageViewerForm.Title.SenderContent", "{0} Message Content"), item.Sender);
            var status = new MessageNavigationStatus
            {
                Dock = DockStyle.Bottom, Height = Font.Height * 3, AutoEllipsis = true, UseMnemonic = false,
                TabStop = false, AccessibleRole = AccessibleRole.StaticText, TextAlign = ContentAlignment.MiddleLeft,
                Text = UiLocalization.Text("MessageText.Hint", "H headings   Q quotes   K links   F files   C code   J commands   Ctrl+F find   F1 help")
            };
            UiTheme.ApplyLabel(status, true);
            _contentBox.AccessibleName = UiLocalization.Text("StructuredMessageViewerForm.Accessible.Content", "Message Content");
            _contentBox.ReadOnly = true;
            _contentBox.WordWrap = false;
            _contentBox.DetectUrls = false;
            _contentBox.ScrollBars = RichTextBoxScrollBars.Both;
            _contentBox.HideSelection = false;
            _contentBox.BorderStyle = BorderStyle.None;
            _contentBox.TabIndex = 0;
            _contentBox.Dock = DockStyle.Fill;
            // RichEdit requests an OLE menu twice for Apps. Show one WinForms menu for both input paths.
            _contentBox.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right) _menu.Show(_contentBox, e.Location);
            };
            Controls.AddRange(new Control[] { _contentBox, status });
            _presentation.Apply(_contentBox, _document);
            _feedback = new MessageNavigationFeedback(_contentBox, status, context?.Speech);
            ConfigureMenu();
            _contentBox.SelectionChanged += (s, e) =>
            {
                if (_moving) return;
                _current = null;
                _feedback.Cancel();
            };
            _contentBox.LostFocus += (s, e) => _feedback.Cancel();
            Deactivate += (s, e) =>
            {
                _imageRequest?.Cancel();
                _feedback.Cancel();
            };
            _contentBox.MouseDown += MouseDownInText;
            _contentBox.MouseDoubleClick += (s, e) =>
            {
                var element = AtCaret();
                if (e.Button == MouseButtons.Left && IsAction(element)) ActivateElement(element);
            };
            _contentBox.MouseMove += (s, e) => _contentBox.Cursor =
                IsAction(_navigator.At(_contentBox.GetCharIndexFromPosition(e.Location), null)) ? Cursors.Hand : Cursors.IBeam;
            Shown += (s, e) =>
            {
                _contentBox.Focus();
                _contentBox.Select(0, 0);
                _contentBox.ScrollToCaret();
                BeginInvoke((Action)(() => MessageNavigationStatus.AnnounceReady(this)));
            };
            ResumeLayout(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _imageRequest?.Cancel();
                _feedback?.Dispose();
                _menu.Dispose();
                _presentation.Dispose();
            }
            base.Dispose(disposing);
        }

        private void MouseDownInText(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && _contentBox.SelectionLength == 0)
                _contentBox.Select(_contentBox.GetCharIndexFromPosition(e.Location), 0);
        }

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int virtualKey);

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            // Handle navigation before TranslateMessage can generate a character echoed by a reader.
            const int keyDown = 0x100, systemKeyDown = 0x104;
            if (_contentBox.Focused && msg.HWnd == _contentBox.Handle &&
                (msg.Msg == keyDown || (msg.Msg == systemKeyDown && keyData == (Keys.Shift | Keys.F10))) &&
                GetKeyState((int)Keys.LWin) >= 0 && GetKeyState((int)Keys.RWin) >= 0 &&
                HandleBodyKey(keyData))
                return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal bool HandleBodyKey(Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F) || keyData == (Keys.Control | Keys.G) ||
                keyData == (Keys.Control | Keys.Shift | Keys.G))
            {
                if (keyData == (Keys.Control | Keys.F) || _searchText == null) ShowFindDialog();
                else FindText((keyData & Keys.Shift) == 0);
                return true;
            }
            if (keyData == (Keys.Control | Keys.C))
            {
                _imageRequest?.Cancel();
                if (_contentBox.SelectionLength != 0) return false;
                var element = AtCaret();
                if (IsCode(element)) Copy(element.Value);
                else if (element?.Kind == Kind.Image) CopyImage(element.Value);
                else return false;
                return true;
            }
            if ((keyData & (Keys.Control | Keys.Alt)) != 0) return false;
            switch (keyData)
            {
                case Keys.Apps:
                case Keys.Shift | Keys.F10:
                    var point = _contentBox.GetPositionFromCharIndex(_contentBox.SelectionStart);
                    point.Y += _contentBox.Font.Height;
                    _menu.Show(_contentBox, point);
                    return true;
                case Keys.F1:
                    using (var help = new MessageNavigationHelpForm()) help.ShowDialog(this);
                    return true;
                case Keys.Enter: ActivateElement(AtCaret()); return true;
            }
            var code = keyData & Keys.KeyCode;
            if (code != Keys.Oemcomma && (code < Keys.A || code > Keys.Z) && (code < Keys.D1 || code > Keys.D6)) return false;
            char key = code == Keys.Oemcomma ? ',' : (char)code;
            if (MessageElementNavigator.Keys.IndexOf(key) < 0) return code >= Keys.A && code <= Keys.Z;
            bool previous = (keyData & Keys.Shift) != 0;
            var target = _navigator.Find(key, previous, _contentBox.SelectionStart, _contentBox.SelectionLength, _current);
            if (target != null) Jump(target);
            else _feedback.Report(previous ? UiLocalization.Text("MessageText.First", "No previous matching element.") : UiLocalization.Text("MessageText.Last", "No next matching element."));
            return true;
        }

        private void Jump(MessageElement element)
        {
            _moving = true;
            try
            {
                _contentBox.Focus();
                _contentBox.Select(element.Start, 0);
                _contentBox.ScrollToCaret();
                _current = element;
            }
            finally { _moving = false; }
            _feedback.Report(MessageTextPresentation.Describe(element));
        }

        private void ShowFindDialog()
        {
            var selected = _contentBox.SelectedText;
            var initial = string.IsNullOrWhiteSpace(selected) || selected.Contains("\n") ? _searchText : selected;
            using (var dialog = new MessageSearchForm(initial, inMessage: true))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _searchText = dialog.SearchText;
                FindText(dialog.SearchForward);
            }
        }

        private void FindText(bool forward)
        {
            string text = _document.Text;
            int start = _contentBox.SelectionStart;
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            int index = forward
                ? text.IndexOf(_searchText, start + _contentBox.SelectionLength, comparison)
                : start == 0 ? -1 : text.LastIndexOf(_searchText, start - 1, comparison);
            bool wrapped = index < 0;
            if (wrapped)
                index = forward ? text.IndexOf(_searchText, comparison) : text.LastIndexOf(_searchText, comparison);
            _contentBox.Focus();
            if (index < 0)
            {
                _feedback.Report(UiLocalization.Text("MessageText.NotFound", "No matches in this message."));
                return;
            }
            _contentBox.Select(index, _searchText.Length);
            _contentBox.ScrollToCaret();
            int line = _contentBox.GetLineFromCharIndex(index);
            int from = Math.Max(_contentBox.GetFirstCharIndexFromLine(line), index - 40);
            int to = Math.Min(text.Length, index + 80);
            if (char.IsLowSurrogate(text[from]) && from > 0) from--;
            if (to < text.Length && char.IsLowSurrogate(text[to])) to++;
            string excerpt = text.Substring(from, to - from).Split('\n')[0].Trim();
            _feedback.Report(string.Format(wrapped
                ? UiLocalization.Text("MessageText.FoundWrapped", "Wrapped around. Line {0}, {1}")
                : UiLocalization.Text("MessageText.Found", "Line {0}, {1}"), line + 1, excerpt));
        }

        private static bool IsAction(MessageElement element)
        {
            return element != null && (element.Kind == Kind.Link || element.Kind == Kind.File ||
                element.Kind == Kind.Image || element.Kind == Kind.Code || element.Kind == Kind.InlineCode ||
                element.Kind == Kind.Command || element.Kind == Kind.Quote || element.Kind == Kind.Table);
        }

        private MessageElement AtCaret()
        {
            int offset = _contentBox.SelectionStart;
            var element = _navigator.At(offset, _current);
            if (offset > 0 && (offset >= _document.Text.Length || _document.Text[offset] == '\n'))
                element = _navigator.At(offset - 1, _current) ?? element;
            if (_current != null || IsAction(element) || _contentBox.SelectionLength > 0) return element;

            // Preserve Enter anywhere on a line with a single link.
            int start = _contentBox.GetFirstCharIndexOfCurrentLine();
            int end = _document.Text.IndexOf('\n', Math.Max(0, start));
            var links = _document.Elements.Where(e => e.Start >= start && (end < 0 || e.Start < end) &&
                (e.IsLink || e.Matches('F'))).Take(2).ToList();
            return links.Count == 1 ? links[0] : element;
        }

        private async void ActivateElement(MessageElement element)
        {
            if (element == null) return;
            switch (element.Kind)
            {
                case Kind.File:
                case Kind.Image when MessageReference.IsFile(element.Value, true):
                    if (_locating) return;
                    _locating = true;
                    try
                    {
                        if (_context != null && await _context.LocateAsync(this, element.Value)) return;
                    }
                    catch (Exception)
                    {
                        // A failed lookup must never launch the file as a URL.
                    }
                    finally { _locating = false; }
                    if (!IsDisposed) _feedback.Report(UiLocalization.Text("MessageText.MissingFile", "Cannot locate this file or folder on the current target."));
                    return;
                case Kind.Image when element.Value.StartsWith("data:", StringComparison.OrdinalIgnoreCase):
                    CopyImage(element.Value);
                    return;
                case Kind.Link:
                case Kind.Image:
                    ExternalUrlLauncher.OpenMessageLink(this, element.Value);
                    return;
                case Kind.Command:
                    if (_context?.CanRun != true || !MessageReference.CanReviewCommand(element.Value))
                    {
                        _feedback.Report(UiLocalization.Text("MessageText.TargetChanged", "The command or target is no longer available."));
                        return;
                    }
                    using (var dialog = new MessageCommandForm(_context, WindowsLines(element.Value)))
                        dialog.ShowDialog(this);
                    return;
                default:
                    if (IsAction(element) || element == _current) Copy(element.Value);
                    return;
            }
        }

        private static string WindowsLines(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");

        private void Copy(string text)
        {
            _imageRequest?.Cancel();
            if (!string.IsNullOrEmpty(text) && MessageClipboard.Copy(this, WindowsLines(text)))
                _feedback.Report(UiLocalization.Text("MessageText.Copied", "Copied."));
        }

        private static bool IsCode(MessageElement element)
        {
            return element != null && (element.Kind == Kind.Code || element.Kind == Kind.InlineCode || element.Kind == Kind.Command);
        }

        private void ConfigureMenu()
        {
            var items = _menu.MenuItems;
            MessageElement element = null, command = null;
            string selected = null, path = null;
            var selection = items.Add(UiLocalization.Text("StructuredMessageViewerForm.Menu.CopySelection", "Copy Selected Text(&Y)"), (s, e) => Copy(selected));
            var revealSelection = items.Add(UiLocalization.Text("MessageText.RevealSelected", "Show selected path in folder"),
                (s, e) => ActivateElement(new MessageElement { Kind = Kind.File, Value = path }));
            var reviewSelection = items.Add(UiLocalization.Text("MessageText.ReviewSelected", "Review selection as a command…"),
                (s, e) => ActivateElement(new MessageElement { Kind = Kind.Command, Value = selected }));
            var copyCode = items.Add(UiLocalization.Text("StructuredMessageViewerForm.Menu.CopyCode", "Copy Code(&C)") + "\tCtrl+C",
                (s, e) => Copy(element.Value));
            var preview = items.Add(UiLocalization.Text("MessageText.Preview", "Review command…"), (s, e) => ActivateElement(command));
            var copyImage = items.Add(UiLocalization.Text("MessageText.CopyImage", "&Copy image") + "\tCtrl+C", (s, e) => CopyImage(element.Value));
            var openImage = items.Add(UiLocalization.Text("MessageText.OpenImage", "&Open image"), (s, e) => ActivateElement(element));
            var imageAddress = items.Add(UiLocalization.Text("MessageText.ImageLink", "Copy image &address"), (s, e) => Copy(element.Value));
            var reveal = items.Add(UiLocalization.Text("MessageText.Reveal", "Show in folder"), (s, e) => ActivateElement(element));
            var copyPath = items.Add(UiLocalization.Text("MessageText.CopyPath", "Copy path"), (s, e) => Copy(_context?.Resolve(element.Value) ?? element.Value));
            var openLink = items.Add(UiLocalization.Text("StructuredMessageViewerForm.Menu.OpenLink", "Open Link(&O)"), (s, e) => ActivateElement(element));
            var copyLink = items.Add(UiLocalization.Text("StructuredMessageViewerForm.Menu.CopyLink", "Copy Link(&L)"), (s, e) => Copy(element.Value));
            var quote = items.Add(UiLocalization.Text("MessageText.CopyQuote", "Copy quote"), (s, e) => Copy(element.Value));
            var text = items.Add(UiLocalization.Text("MessageText.CopyElement", "Copy element text"), (s, e) => Copy(element.Value));
            var separator = items.Add("-");
            items.Add(UiLocalization.Text("MessageText.CopySource", "Copy original message"), (s, e) => Copy(_document.Source));

            _menu.Popup += (sender, args) =>
            {
                selected = _contentBox.SelectedText;
                bool hasSelection = selected.Length > 0;
                element = hasSelection ? null : AtCaret();
                path = selected.Trim().Trim('"', '\'');
                selection.Visible = hasSelection;
                revealSelection.Visible = hasSelection && MessageReference.IsFile(path) && _context?.Resolve(path) != null;
                reviewSelection.Visible = hasSelection && _conversation && _context?.CanRun == true && MessageReference.CanReviewCommand(selected);
                copyCode.Visible = IsCode(element);
                command = element?.Kind == Kind.Command ? element : !IsCode(element) ? null :
                    _document.Elements.FirstOrDefault(e => e.Kind == Kind.Command && e.Start == element.Start);
                preview.Visible = command != null && _context?.CanRun == true;

                bool image = element?.Kind == Kind.Image;
                bool file = element?.Matches('F') == true;
                copyImage.Visible = image;
                openImage.Visible = image && !file && !element.Value.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
                imageAddress.Visible = openImage.Visible;
                reveal.Visible = copyPath.Visible = file;
                openLink.Visible = element?.Kind == Kind.Link;
                copyLink.Visible = openLink.Visible || (file && element.IsLink);
                quote.Visible = element?.Kind == Kind.Quote;
                text.Visible = element != null && (!IsAction(element) || element.Kind == Kind.Table);
                separator.Visible = hasSelection || element != null;
            };
        }

        private async void CopyImage(string source)
        {
            _imageRequest?.Cancel();
            using (var request = new CancellationTokenSource())
            {
                _imageRequest = request;
                _feedback.Report(UiLocalization.Text("MessageText.LoadingImage", "Loading image…"));
                try
                {
                    using (var image = await MessageImageLoader.LoadAsync(source, _context, request.Token))
                    {
                        if (IsDisposed || request.IsCancellationRequested) return;
                        if (MessageClipboard.CopyImage(this, image))
                            _feedback.Report(UiLocalization.Text("MessageText.ImageCopied", "Image copied."));
                    }
                }
                catch (Exception)
                {
                    if (!IsDisposed && !request.IsCancellationRequested) _feedback.Report(UiLocalization.Text("MessageText.ImageFailed", "Could not copy this image. Check that it is accessible, in a supported format and within the size limit."));
                }
                finally
                {
                    if (ReferenceEquals(request, _imageRequest)) _imageRequest = null;
                }
            }
        }

        internal static class MessageViewerDiagnostics
        {
            private static readonly object SyncRoot = new object();
            private static readonly string LogFilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyCodex",
                "viewer-diagnostics.log");

            public static void LogException(string message, Exception ex)
            {
                var builder = new StringBuilder();
                builder.AppendLine(message ?? string.Empty);
                if (ex != null)
                {
                    builder.AppendLine(ex.ToString());
                }

                WriteEntry("ERROR", builder.ToString().TrimEnd());
            }

            private static void WriteEntry(string level, string message)
            {
                try
                {
                    var directory = Path.GetDirectoryName(LogFilePath);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    var entry = string.Format(
                        CultureInfo.InvariantCulture,
                        "[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] {2}{3}",
                        DateTime.Now,
                        level ?? "INFO",
                        message ?? string.Empty,
                        Environment.NewLine);

                    lock (SyncRoot)
                    {
                        File.AppendAllText(LogFilePath, entry, Encoding.UTF8);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
