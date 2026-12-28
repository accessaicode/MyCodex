using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;

namespace MyCodex.Application.CodingRemote
{
    public static class RemoteProviderUsageReader
    {
        public static async Task<Dictionary<string, object>> ReadAsync(
            Func<IAuthenticationCenterClient> createClient, CancellationToken cancellationToken)
        {
            var response = new Dictionary<string, object> { { "status", "backend_unsupported" } };
            if (createClient == null) return response;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                try
                {
                    var client = createClient();
                    var snapshot = await client.ReadAsync(timeout.Token).ConfigureAwait(false);
                    if (!snapshot.SupportsProviderUsage) return response;
                    var provider = CurrentProvider(snapshot);
                    if (provider == null || provider.Kind == "chatgpt")
                    {
                        response["status"] = "no_provider";
                        return response;
                    }
                    response["providerName"] = BoundedText(provider.Name, 200);
                    var settings = await client.ReadUsageAsync(provider.Id, timeout.Token).ConfigureAwait(false);
                    if (!settings.Configured || !settings.Enabled)
                    {
                        response["status"] = settings.Configured ? "disabled" : "not_configured";
                        return response;
                    }
                    var result = await client.QueryUsageAsync(provider.Id, timeout.Token).ConfigureAwait(false);
                    var current = await client.ReadAsync(timeout.Token).ConfigureAwait(false);
                    if (CurrentProvider(current)?.Id != provider.Id ||
                        !string.Equals(current.CurrentProviderVersion, snapshot.CurrentProviderVersion, StringComparison.Ordinal))
                    {
                        response.Remove("providerName");
                        response["status"] = "provider_changed";
                        return response;
                    }
                    if (result == null || !result.Success)
                    {
                        response["status"] = "query_failed";
                        return response;
                    }
                    response["items"] = (result.Items ?? new List<AuthenticationUsageItem>())
                        .Where(item => item != null).Take(64).Select(item => new Dictionary<string, object>
                        {
                            { "planName", BoundedText(item.PlanName, 200) },
                            { "remaining", Amount(item.Remaining) },
                            { "used", Amount(item.Used) },
                            { "total", Amount(item.Total) },
                            { "unit", BoundedText(item.Unit, 40) },
                            { "isValid", item.IsValid }
                        }).ToArray();
                    response["queriedAtUtc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    response["status"] = "ready";
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    response["status"] = "query_timeout";
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    // Provider failures can contain credentials or raw responses; send only a fixed status.
                    response["status"] = "query_failed";
                }
            }
            return response;
        }

        private static AuthenticationProvider CurrentProvider(AuthenticationCenterSnapshot snapshot)
        {
            if (!string.IsNullOrEmpty(snapshot.SyncError) ||
                (!string.IsNullOrEmpty(snapshot.LiveState) && snapshot.LiveState != "current")) return null;
            return snapshot.Providers?.FirstOrDefault(provider => provider.Id == snapshot.CurrentProviderId);
        }

        private static string Amount(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

        internal static string BoundedText(string value, int limit)
        {
            var text = value?.Trim();
            if (text == null || text.Length <= limit) return text;
            // Never end on half a surrogate pair: phones reject the invalid UTF-8 it would become.
            return text.Substring(0, char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit);
        }
    }
}
