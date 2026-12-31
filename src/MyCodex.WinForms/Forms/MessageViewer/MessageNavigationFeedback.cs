using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.WinForms.Localization;
using System.Windows.Automation.Provider;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageNavigationFeedback : IDisposable
    {
        private readonly RichTextBox _body;
        private readonly IConfigurableScreenReaderService _service;
        private readonly MessageNavigationStatus _status;
        private CancellationTokenSource _pending;

        public MessageNavigationFeedback(RichTextBox body, MessageNavigationStatus status, IConfigurableScreenReaderService service)
        {
            _body = body;
            _service = service;
            _status = status;
        }

        public void Cancel()
        {
            _pending?.Cancel();
            _pending = null;
        }

        public async void Report(string text)
        {
            Cancel();
            _status.Text = text;
            if (!_body.Focused) return;
            using (var request = new CancellationTokenSource())
            {
                _pending = request;
                try
                {
                    await Task.Delay(90, request.Token);
                    if (!_body.Focused || request.IsCancellationRequested) return;
                    if (_service != null && await _service.SpeakNavigationAsync(text, request.Token)) return;
                    if (request.IsCancellationRequested || !_body.Focused) return;
                    if (!_status.Notify(text)) ReportUnavailable(text);
                }
                catch (OperationCanceledException) { }
                catch (Exception)
                {
                    if (!request.IsCancellationRequested && !_body.IsDisposed) ReportUnavailable(text);
                }
                finally
                {
                    if (ReferenceEquals(_pending, request)) _pending = null;
                }
            }
        }

        private void ReportUnavailable(string text)
        {
            _status.Text = text + Environment.NewLine + UiLocalization.Text("MessageText.Unavailable", "Speech unavailable");
        }

        public void Dispose() => Cancel();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class MessageNavigationStatus : Label, IRawElementProviderSimple
    {
        [DllImport("UIAutomationCore.dll")]
        private static extern int UiaRaiseNotificationEvent(IntPtr provider, int kind, int processing,
            [MarshalAs(UnmanagedType.BStr)] string message, [MarshalAs(UnmanagedType.BStr)] string activityId);

        [DllImport("user32.dll")]
        private static extern void NotifyWinEvent(uint eventType, IntPtr window, int objectId, int childId);

        // Listeners already running at window creation need the fully constructed accessibility tree.
        internal static void AnnounceReady(Form owner)
        {
            const uint objectCreate = 0x8000;
            if (owner.IsHandleCreated && !owner.IsDisposed) NotifyWinEvent(objectCreate, owner.Handle, 0, 0);
        }

        internal bool Notify(string text)
        {
            var provider = Marshal.GetComInterfaceForObject(this, typeof(IRawElementProviderSimple));
            try
            {
                const int other = 4, importantMostRecent = 1;
                return UiaRaiseNotificationEvent(provider, other, importantMostRecent, text, "MyCodex.Message.Navigate") == 0;
            }
            finally { Marshal.Release(provider); }
        }

        ProviderOptions IRawElementProviderSimple.ProviderOptions => ProviderOptions.ServerSideProvider;
        IRawElementProviderSimple IRawElementProviderSimple.HostRawElementProvider => AutomationInteropProvider.HostProviderFromHandle(Handle);
        object IRawElementProviderSimple.GetPatternProvider(int pattern) => null;
        object IRawElementProviderSimple.GetPropertyValue(int id)
        {
            if (id == 30003) return 50020; // UIA_TextControlTypeId
            return id == 30005 ? Text : null;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x3d && unchecked((int)m.LParam.ToInt64()) == AutomationInteropProvider.RootObjectId)
            {
                m.Result = AutomationInteropProvider.ReturnRawElementProvider(Handle, m.WParam, m.LParam, this);
                return;
            }
            base.WndProc(ref m);
        }
    }
}
