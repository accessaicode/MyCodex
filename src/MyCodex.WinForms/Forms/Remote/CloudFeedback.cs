using System;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;

namespace MyCodex.WinForms.Forms
{
    internal sealed class CloudFeedback
    {
        private readonly Form _owner;
        private bool _deactivated;
        public IScreenReaderService Reader { get; }

        public CloudFeedback(Form owner, IScreenReaderService reader)
        {
            _owner = owner;
            Reader = reader;
            owner.Deactivate += (s, e) => _deactivated = true;
            owner.Activated += (s, e) => _deactivated = false;
        }

        public void Focus(Control control)
        {
            if (control == null || !control.CanSelect || !_owner.Visible || _owner.IsDisposed) return;
            // Disabling the last focused control can leave ActiveForm null. Preserve Tab navigation
            // without activating a window the user has left during the request.
            _owner.ActiveControl = control;
            if (!_deactivated && _owner.WindowState != FormWindowState.Minimized) control.Focus();
        }

        public void Announce(string message)
        {
            if (Reader == null || _owner.IsDisposed || string.IsNullOrWhiteSpace(message)) return;
            try
            {
                Reader.Speak(message, useSlave: true, append: true, allowBreak: true);
            }
            catch (Exception ex)
            {
                // A reader shutting down must not turn a successful payment or account action into a failure.
                System.Diagnostics.Trace.TraceWarning("Cloud feedback unavailable ({0}).", ex.GetType().Name);
            }
        }
    }
}
