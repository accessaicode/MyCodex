using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Shared.Helpers;

namespace MyCodex.Application.CodingRemote
{
    public sealed partial class RemoteCommandDispatcher
    {
        private async Task<RemoteRelayEvent> DispatchSessionInsightsAsync(RemoteRelayCommand command, CancellationToken cancellationToken)
        {
            if (_sessionInsights == null) return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.UnsupportedCommand, "Session insights are not supported.");
            var action = command.CommandType.EndsWith("statistics.get", StringComparison.Ordinal) ? "statistics" : command.CommandType.Substring(command.CommandType.LastIndexOf('.') + 1);
            var sessionId = JsonValueReader.GetString(command.Payload, "sessionId");
            if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 512)
                return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.InvalidCommand, "Session ID is required.");
            long? budget = null;
            object raw;
            if (command.Payload.TryGetValue("tokenBudget", out raw) && raw != null)
            {
                long value;
                if (!long.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.None, CultureInfo.InvariantCulture, out value) || value <= 0 || value > 10000000)
                    return CreateError(command.RequestId, command.OperationId, command.DeviceId, "invalid_goal", "Invalid token budget.");
                budget = value;
            }
            var request = new RemoteSessionInsightsRequest
            {
                Action = action, SessionId = sessionId, Office = command.CommandType.StartsWith("office.", StringComparison.Ordinal),
                Objective = JsonValueReader.GetString(command.Payload, "objective"), TokenBudget = budget,
                ExpectedGoalVersion = JsonValueReader.GetString(command.Payload, "expectedGoalVersion"),
                OperationId = command.OperationId, DeviceId = command.DeviceId
            };
            Func<Task<RemoteRelayEvent>> execute = async () => CreateEvent(command, command.CommandType + ".result", await _sessionInsights.ExecuteAsync(request, cancellationToken).ConfigureAwait(false));
            if (action == "set" || action == "clear")
            {
                if (string.IsNullOrWhiteSpace(command.DeviceId) || string.IsNullOrWhiteSpace(command.OperationId) || command.OperationId.Length > 128)
                    return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.InvalidCommand, "Device and operation IDs are required.");
                return await DispatchSessionMutationOnceAsync(command, sessionId, command.OperationId, execute).ConfigureAwait(false);
            }
            return await execute().ConfigureAwait(false);
        }
    }
}
