using System.Diagnostics;
using System.IO;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed class EmbeddedRelayProcessIdentity
    {
        public EmbeddedRelayProcessIdentity(int processId, string executablePath, long startTimeUtcTicks)
        {
            ProcessId = processId;
            ExecutablePath = executablePath;
            StartTimeUtcTicks = startTimeUtcTicks;
        }

        public int ProcessId { get; private set; }

        public string ExecutablePath { get; private set; }

        public long StartTimeUtcTicks { get; private set; }
    }

    internal sealed class EmbeddedRelayProcessAccess
    {
        public EmbeddedRelayProcessIdentity Inspect(Process process)
        {
            if (process.HasExited)
            {
                return null;
            }

            var mainModule = process.MainModule;
            if (mainModule == null || string.IsNullOrWhiteSpace(mainModule.FileName))
            {
                return null;
            }

            return new EmbeddedRelayProcessIdentity(
                process.Id,
                Path.GetFullPath(mainModule.FileName.Trim().Trim('"')),
                process.StartTime.ToUniversalTime().Ticks);
        }
    }
}
