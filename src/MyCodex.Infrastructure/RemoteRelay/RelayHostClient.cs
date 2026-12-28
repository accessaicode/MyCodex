using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Shared.Helpers;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed class RelayHostClient : IRelayHostClient
    {
        private readonly IRelayHttpTransport _transport;
        private readonly SecureRelayAuthenticator _authenticator;
        private readonly JavaScriptSerializer _serializer;

        public RelayHostClient()
            : this(new HttpRelayTransport(), new CngRemoteIdentityStore())
        {
        }

        public RelayHostClient(IRelayHttpTransport transport)
            : this(transport, new CngRemoteIdentityStore())
        {
        }

        internal RelayHostClient(
            IRelayHttpTransport transport,
            IRemoteIdentityStore identityStore)
            : this(transport, new SecureRelayAuthenticator(transport, identityStore))
        {
        }

        internal RelayHostClient(
            IRelayHttpTransport transport,
            SecureRelayAuthenticator authenticator)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
            _serializer = new JavaScriptSerializer();
        }

        public async Task<bool> RevokeDeviceAsync(
            RelayHostConfig config,
            string hostId,
            string deviceId,
            CancellationToken cancellationToken)
        {
            var currentConfig = RequireConfig(config, false);
            var ticket = await _authenticator.GetTicketAsync(
                config,
                RelayTicketPurpose.DeviceRevoke,
                hostId,
                deviceId,
                cancellationToken).ConfigureAwait(false);
            var path = "/v1/hosts/" + EscapePath(hostId) + "/devices/" +
                EscapePath(deviceId) + "/revoke?tenantId=" + EscapeQuery(currentConfig.TenantId);
            var response = await SendJsonAsync(
                config,
                "POST",
                path,
                null,
                ticket,
                cancellationToken).ConfigureAwait(false);
            var root = ParseObject(response.Body);
            return GetBoolean(root, "revoked");
        }

        private async Task<RelayHttpResponse> SendJsonAsync(
            RelayHostConfig config,
            string method,
            string path,
            IDictionary<string, object> body,
            string bearer,
            CancellationToken cancellationToken)
        {
            var currentConfig = RequireConfig(config, false);
            var request = new RelayHttpRequest(
                method,
                HttpRelayTransport.BuildUrl(currentConfig, path),
                body == null ? null : _serializer.Serialize(body));
            request.Headers["Authorization"] = "Bearer " + bearer;
            if (body != null)
            {
                request.Headers["Content-Type"] = "application/json";
            }

            var response = await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode < 200 || response.StatusCode >= 300)
            {
                ThrowRelayError(response, currentConfig, bearer);
            }

            return response;
        }

        private static RelayHostConfig RequireConfig(RelayHostConfig config, bool requireTenantSecret)
        {
            RequireEndpointConfig(config);

            if (string.IsNullOrWhiteSpace(config.TenantId))
            {
                throw new InvalidOperationException("Relay tenant ID is required.");
            }

            if (requireTenantSecret && string.IsNullOrWhiteSpace(config.TenantSecret))
            {
                throw new InvalidOperationException("Relay tenant secret is required.");
            }

            return config;
        }

        private static RelayHostConfig RequireEndpointConfig(RelayHostConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (string.IsNullOrWhiteSpace(config.RelayHost))
            {
                throw new InvalidOperationException("Relay host is required.");
            }

            if (config.RelayPort <= 0)
            {
                throw new InvalidOperationException("Relay port is required.");
            }

            return config;
        }

        private static string EscapeQuery(string value)
        {
            return Uri.EscapeDataString(value ?? string.Empty);
        }

        private static string EscapePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("A route identifier is required.", nameof(value));
            }

            return Uri.EscapeDataString(value);
        }

        private void ThrowRelayError(
            RelayHttpResponse response,
            RelayHostConfig config,
            string bearer)
        {
            var code = ExtractErrorCode(response.Body);
            var message = "Relay request failed with HTTP " + response.StatusCode.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(code))
            {
                message += " (" + code + ")";
            }

            message += ".";
            throw new InvalidOperationException(RelaySecretRedactor.Redact(
                message,
                new[] { config.TenantSecret, bearer }));
        }

        private string ExtractErrorCode(string body)
        {
            var root = ParseObject(body);
            return JsonValueReader.GetInvariantString(root, "code");
        }

        private IDictionary<string, object> ParseObject(string json)
        {
            return _serializer.DeserializeObject(json ?? "{}") as IDictionary<string, object> ?? new Dictionary<string, object>();
        }

        private static bool GetBoolean(IDictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value))
            {
                return false;
            }

            if (value is bool)
            {
                return (bool)value;
            }

            bool parsed;
            return bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed) && parsed;
        }

    }
}
