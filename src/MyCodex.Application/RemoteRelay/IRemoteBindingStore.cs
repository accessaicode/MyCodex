namespace MyCodex.Application.RemoteRelay
{
    public interface IRemoteBindingStore
    {
        System.Collections.Generic.IReadOnlyList<RemoteDeviceBinding> ListActive(
            string tenantId,
            string hostId);

        RemoteDeviceBinding FindActive(string tenantId, string hostId, string deviceId);

        void Revoke(string tenantId, string hostId, string deviceId);
    }
}
