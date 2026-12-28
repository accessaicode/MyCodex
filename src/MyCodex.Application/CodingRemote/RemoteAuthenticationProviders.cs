using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;

namespace MyCodex.Application.CodingRemote
{
    /// <summary>
    /// Lists and enables this target's saved providers for the phone. Only display fields leave the computer:
    /// never keys, addresses, advanced settings or raw error text.
    /// </summary>
    public sealed class RemoteAuthenticationProviders
    {
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(45);
        private static readonly Regex SafeCode = new Regex(@"^[a-z0-9_]{1,64}\z", RegexOptions.CultureInvariant);

        private readonly Func<IAuthenticationCenterClient> _createClient;
        private readonly Func<AuthenticationProvider, CancellationToken, Task<AuthenticationApplyResult>> _apply;
        private readonly Func<bool> _reconnectRequired;

        /// <param name="apply">Checks the token only before starting: it may wait for the UI thread while the phone disconnects.</param>
        public RemoteAuthenticationProviders(Func<IAuthenticationCenterClient> createClient,
            Func<AuthenticationProvider, CancellationToken, Task<AuthenticationApplyResult>> apply, Func<bool> reconnectRequired)
        {
            _createClient = createClient ?? throw new ArgumentNullException(nameof(createClient));
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            _reconnectRequired = reconnectRequired ?? throw new ArgumentNullException(nameof(reconnectRequired));
        }

        public async Task<Dictionary<string, object>> ListAsync(CancellationToken cancellationToken)
        {
            var snapshot = await ReadAsync(cancellationToken).ConfigureAwait(false);
            var currentId = CurrentProviderId(snapshot);
            return new Dictionary<string, object>
            {
                { "aggregating", snapshot.Aggregating },
                { "reconnectRequired", _reconnectRequired() },
                { "providers", snapshot.Providers.Select(provider => new Dictionary<string, object>
                    {
                        { "id", provider.Id },
                        { "version", provider.Version },
                        { "name", RemoteProviderUsageReader.BoundedText(provider.Name, 200) },
                        { "kind", provider.Kind },
                        { "model", RemoteProviderUsageReader.BoundedText(provider.Model, 200) },
                        { "accountLabel", RemoteProviderUsageReader.BoundedText(provider.AccountLabel, 200) },
                        { "current", provider.Id == currentId },
                        { "changed", provider.Id == currentId && provider.Version != snapshot.CurrentProviderVersion },
                        { "unavailableReason", AuthenticationProviderAvailability.UnavailableReason(provider) }
                    }).ToArray() }
            };
        }

        /// <summary>
        /// Enables a provider exactly as the phone last saw it. Losing the phone or its pairing stops the switch only
        /// before it starts; once started, it is never cancelled.
        /// </summary>
        public async Task<Dictionary<string, object>> ApplyAsync(string providerId, string expectedVersion,
            Func<bool> stillAuthorized, CancellationToken cancellationToken)
        {
            var snapshot = await ReadAsync(cancellationToken).ConfigureAwait(false);
            var provider = snapshot.Providers.FirstOrDefault(item => item.Id == providerId);
            if (provider == null) throw Failure("provider_not_found");
            if (provider.Version != expectedVersion) throw Failure("version_conflict");
            var unavailable = AuthenticationProviderAvailability.UnavailableReason(provider);
            if (unavailable != null) throw Failure(unavailable);
            // Already in use, for example enabled on the computer while the phone was asking: nothing to restart.
            if (provider.Id == CurrentProviderId(snapshot) && provider.Version == snapshot.CurrentProviderVersion && !_reconnectRequired() &&
                !RuntimeOperationGate.Shared.HasTransition)
                return new Dictionary<string, object> { { "providerId", provider.Id }, { "reconnected", true } };
            bool authorized;
            try { authorized = stillAuthorized == null || stillAuthorized(); }
            catch (Exception) { throw Failure(null); }
            if (!authorized) throw Failure("pairing_revoked");
            // Last, because the pairing check can wait for a lock while the phone disconnects.
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await _apply(provider, cancellationToken).ConfigureAwait(false);
                if (result == null || !result.GlobalApplied) throw Failure("operation_unknown");
                return new Dictionary<string, object> { { "providerId", provider.Id }, { "reconnected", result.Reconnected } };
            }
            catch (Exception error) when (!(error is CodingRemoteOperationException))
            {
                throw Failure((error as AuthenticationCenterException)?.Code);
            }
        }

        // Without a confirmed live configuration no saved provider may be called current.
        private static string CurrentProviderId(AuthenticationCenterSnapshot snapshot) =>
            string.IsNullOrEmpty(snapshot.LiveState) || snapshot.LiveState == "current" ? snapshot.CurrentProviderId : null;

        private async Task<AuthenticationCenterSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(ReadTimeout);
                try
                {
                    return await _createClient().ReadAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) { throw Failure("provider_read_timeout"); }
                catch (Exception error) { throw Failure((error as AuthenticationCenterException)?.Code); }
            }
        }

        private static CodingRemoteOperationException Failure(string code)
        {
            // Backend failures can echo credentials or raw responses; send only a fixed code.
            code = code != null && SafeCode.IsMatch(code) ? code : RemoteErrorCodes.OperationFailed;
            return new CodingRemoteOperationException(code, code);
        }
    }
}
