using System.Threading;
using System.Threading.Tasks;

namespace MyCodex.Application.RemoteRelay
{
    public enum RelayTicketPurpose
    {
        DeviceRevoke
    }

    public interface IRelayHostClient
    {
        Task<bool> RevokeDeviceAsync(
            RelayHostConfig config,
            string hostId,
            string deviceId,
            CancellationToken cancellationToken);
    }
}
