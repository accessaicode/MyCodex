using System;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Shared.Helpers;

namespace MyCodex.Application.CodingRemote
{
    public sealed partial class RemoteCommandDispatcher
    {
        private async Task<RemoteRelayEvent> DispatchProvidersAsync(
            RemoteRelayCommand command, Func<bool> stillAuthorized, CancellationToken cancellationToken)
        {
            if (_authenticationProviders == null)
                return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.UnsupportedCommand, "Provider management is not supported.");
            if (command.CommandType == RemoteCommandTypes.HostProvidersList)
                return CreateEvent(command, RemoteEventTypes.HostProvidersListResult,
                    await _authenticationProviders.ListAsync(cancellationToken).ConfigureAwait(false));
            var providerId = JsonValueReader.GetString(command.Payload, "providerId");
            var version = JsonValueReader.GetString(command.Payload, "expectedVersion");
            if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(version))
                return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.InvalidCommand, "Provider ID and version are required.");
            return CreateEvent(command, RemoteEventTypes.HostProviderApplyResult,
                await _authenticationProviders.ApplyAsync(providerId, version, stillAuthorized, cancellationToken).ConfigureAwait(false));
        }
    }
}
