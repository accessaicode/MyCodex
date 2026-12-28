using System;

namespace MyCodex.Application.Services
{
    /// <summary>
    /// Keeps a phone request that was already on its way from reopening MyCodex right after the user closed it, and a
    /// target that fails during startup from being started over and over.
    /// </summary>
    public sealed class RemoteWakeGuard
    {
        // Cloud keeps a request for 30 seconds, so nothing sent before the exit is left afterwards. A phone waits a minute.
        internal static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);

        private readonly Func<DateTime> _utcNow;
        private DateTime? _ignoreUntil;

        public RemoteWakeGuard(Func<DateTime> utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public void TargetsExited()
        {
            _ignoreUntil = _utcNow() + QuietPeriod;
        }

        public bool Accept()
        {
            return _ignoreUntil == null || _utcNow() >= _ignoreUntil;
        }
    }
}
