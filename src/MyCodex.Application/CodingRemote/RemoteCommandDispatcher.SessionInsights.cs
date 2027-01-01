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
        public static bool IsActivityCommand(string type) =>
            type == "coding.session.activities.list" || type == "office.session.activities.list" ||
            type == "coding.session.activity.read" || type == "office.session.activity.read";

        private static bool IsSessionInsightsCommand(string type)
        {
            if (IsActivityCommand(type)) return true;
            switch (type)
            {
                case "coding.session.statistics.get":
                case "office.session.statistics.get":
                case "coding.session.goal.get":
                case "office.session.goal.get":
                case "coding.session.goal.set":
                case "office.session.goal.set":
                case "coding.session.goal.clear":
                case "office.session.goal.clear":
                    return true;
                default: return false;
            }
        }

        private async Task<RemoteRelayEvent> DispatchSessionInsightsAsync(RemoteRelayCommand command, CancellationToken cancellationToken)
        {
            if (_sessionInsights == null) return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.UnsupportedCommand, "Session insights are not supported.");
            var action = command.CommandType.EndsWith("statistics.get", StringComparison.Ordinal) ? "statistics" : command.CommandType.Substring(command.CommandType.LastIndexOf('.') + 1);
            var sessionId = JsonValueReader.GetString(command.Payload, "sessionId");
            if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 512)
                return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.InvalidCommand, "Session ID is required.");
            if (action == "list" || action == "read")
            {
                var id = JsonValueReader.GetString(command.Payload, "activityId");
                var cursor = JsonValueReader.GetString(command.Payload, "cursor");
                if (action == "read" && (!Guid.TryParseExact(id, "N", out _) || cursor?.Length > 64))
                    return CreateError(command.RequestId, command.OperationId, command.DeviceId, RemoteErrorCodes.InvalidCommand, "Invalid activity request.");
                var activity = new RemoteSessionInsightsRequest
                {
                    SessionId = sessionId, Office = command.CommandType.StartsWith("office.", StringComparison.Ordinal),
                    Action = "activities", ActivityId = action == "read" ? id : null, Cursor = cursor,
                    StatusOnly = !string.IsNullOrEmpty(cursor) && GetBool(command.Payload, "statusOnly")
                };
                return CreateEvent(command, command.CommandType + ".result",
                    await _sessionInsights.ExecuteAsync(activity, cancellationToken).ConfigureAwait(false));
            }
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
