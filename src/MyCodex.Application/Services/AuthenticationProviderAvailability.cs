using System;
using MyCodex.Application.DTOs;

namespace MyCodex.Application.Services
{
    /// <summary>Whether a saved provider can be enabled; the authentication center and the phone share this rule.</summary>
    public static class AuthenticationProviderAvailability
    {
        /// <summary>A fixed reason code, or null when the provider can be enabled.</summary>
        public static string UnavailableReason(AuthenticationProvider provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (provider.Kind == "chatgpt")
            {
                return provider.NeedsReauthentication ? "reauthentication_required"
                    : string.IsNullOrWhiteSpace(provider.AccountId) ? "account_missing" : null;
            }
            if (provider.Kind != "official_api" && provider.Kind != "responses" &&
                provider.Kind != "chat_completions" && provider.Kind != "anthropic")
            {
                return "kind_unsupported";
            }
            var hasEnvironmentKey = provider.Advanced != null && provider.Advanced.TryGetValue("envKey", out var envKey) &&
                !string.IsNullOrWhiteSpace(envKey as string);
            return provider.HasApiKey || hasEnvironmentKey ? null : "api_key_missing";
        }
    }
}
