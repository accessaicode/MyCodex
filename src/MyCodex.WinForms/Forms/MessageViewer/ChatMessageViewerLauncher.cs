using System;
using System.Windows.Forms;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal static class ChatMessageViewerLauncher
    {
        public static void Show(IWin32Window owner, ChatHistoryItem item, string previewMode,
            Action<string> setStatus, Func<MessageViewerContext> createContext)
        {
            if (item == null) return;
            try
            {
                var context = createContext();
                if (MessageDetailPreviewMode.Normalize(previewMode) != MessageDetailPreviewMode.Text)
                {
                    if (TryShowWebViewer(owner, item, context)) return;
                    setStatus?.Invoke(UiLocalization.Text("MainForm.ScreenReader.Message.WebViewFallback", "Web message viewer is unavailable. Opened the text viewer instead."));
                }

                using (var viewer = new StructuredMessageViewerForm(item, context))
                    viewer.ShowDialog(owner);
            }
            catch (Exception ex)
            {
                StructuredMessageViewerForm.MessageViewerDiagnostics.LogException("Creating message viewer failed.", ex);
                MessageBox.Show(owner,
                    UiLocalization.Text("MainForm.ScreenReader.Message.ViewerInitFailed", "Message viewer initialization failed."),
                    (owner as Form)?.Text ?? AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static bool TryShowWebViewer(IWin32Window owner, ChatHistoryItem item, MessageViewerContext context)
        {
            if (!WebMessageViewerForm.IsWebView2RuntimeAvailable())
            {
                return false;
            }

            using (var viewer = new WebMessageViewerForm(item, context))
            {
                viewer.ShowDialog(owner);
                return !viewer.InitializationFailed;
            }
        }
    }
}
