using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MyCodex.WinForms.Forms
{
    /// <summary>
    /// Runs an action on the UI thread once after a delay, however often it is requested in between.
    /// Requests do not push the run back, so a steady stream of them still runs it once per delay.
    /// </summary>
    internal sealed class DeferredAction : IDisposable
    {
        private readonly Timer _timer;
        private readonly Func<Task> _action;
        private bool _running;

        public DeferredAction(int delayMilliseconds, Func<Task> action)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
            _timer = new Timer { Interval = delayMilliseconds };
            _timer.Tick += Timer_Tick;
        }

        public bool IsPending
        {
            get { return _timer.Enabled; }
        }

        public void Request()
        {
            if (!_timer.Enabled)
            {
                _timer.Start();
            }
        }

        public void Cancel() => _timer.Stop();

        public void Dispose()
        {
            Cancel();
            _timer.Dispose();
        }

        private async void Timer_Tick(object sender, EventArgs e)
        {
            if (_running) return;
            _timer.Stop();
            _running = true;
            try { await _action(); }
            finally { _running = false; }
        }
    }
}
