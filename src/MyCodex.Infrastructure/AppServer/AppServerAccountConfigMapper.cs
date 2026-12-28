using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerAccountConfigMapper
    {
        internal static AppServerAuthenticationState BuildAuthenticationState(
            IDictionary<string, object> accountState)
        {
            var account = AppServerJsonValueReader.GetDictionary(accountState, "account");
            var accountType = AppServerJsonValueReader.GetString(account, "type");
            var normalizedAuthMode = NormalizeAuthMode(accountType);
            var email = GetAuthenticationEmail(account);

            return new AppServerAuthenticationState
            {
                HasAccount = HasAccount(accountState),
                IsAuthenticated = !string.IsNullOrWhiteSpace(normalizedAuthMode) || !string.IsNullOrWhiteSpace(accountType),
                RequiresOpenAiAuth = AppServerJsonValueReader.GetNullableBool(accountState, "requiresOpenaiAuth"),
                AuthMode = normalizedAuthMode,
                AccountType = accountType,
                Email = email,
                PlanType = AppServerJsonValueReader.GetString(account, "planType")
            };
        }

        private static bool HasAccount(IDictionary<string, object> accountState)
        {
            return AppServerJsonValueReader.GetValue(accountState, "account") != null;
        }

        private static string NormalizeAuthMode(string accountType)
        {
            if (string.Equals(accountType, "apiKey", StringComparison.OrdinalIgnoreCase))
            {
                return "apikey";
            }

            if (string.Equals(accountType, "chatgpt", StringComparison.OrdinalIgnoreCase))
            {
                return "chatgpt";
            }

            return null;
        }

        private static string GetAuthenticationEmail(IDictionary<string, object> account)
        {
            return GetFirstNonEmpty(
                AppServerJsonValueReader.GetString(account, "email"),
                GetNestedString(account, "user", "email"),
                AppServerJsonValueReader.GetString(account, "userEmail"),
                AppServerJsonValueReader.GetString(account, "emailAddress"),
                GetNestedString(account, "address", "email"));
        }

        private static string GetNestedString(IDictionary<string, object> source, string nestedKey, string valueKey)
        {
            return AppServerJsonValueReader.GetString(AppServerJsonValueReader.GetDictionary(source, nestedKey), valueKey);
        }

        internal static AppServerRateLimitsSnapshot BuildRateLimitsSnapshot(IDictionary<string, object> result)
        {
            var snapshot = new AppServerRateLimitsSnapshot();
            var resetCredits = AppServerJsonValueReader.GetDictionary(result, "rateLimitResetCredits");
            snapshot.RateLimitResetCreditsAvailableCount = AppServerJsonValueReader.GetNullableInt(resetCredits, "availableCount");
            if (AppServerJsonValueReader.GetValue(resetCredits, "credits") != null)
            {
                snapshot.ResetCredits = new List<AppServerRateLimitResetCredit>();
                foreach (var creditObject in AppServerJsonValueReader.GetArray(resetCredits, "credits"))
                {
                    var credit = creditObject as IDictionary<string, object>;
                    if (credit != null)
                    {
                        snapshot.ResetCredits.Add(BuildRateLimitResetCredit(credit));
                    }
                }
            }

            var buckets = AppServerJsonValueReader.GetDictionary(result, "rateLimitsByLimitId");
            foreach (var pair in buckets)
            {
                var bucket = pair.Value as IDictionary<string, object>;
                if (bucket == null)
                {
                    continue;
                }

                snapshot.Buckets.Add(BuildRateLimitBucket(bucket, pair.Key));
            }

            if (snapshot.Buckets.Count == 0)
            {
                var singleBucket = AppServerJsonValueReader.GetDictionary(result, "rateLimits");
                if (singleBucket.Count > 0)
                {
                    snapshot.Buckets.Add(BuildRateLimitBucket(singleBucket, AppServerJsonValueReader.GetString(singleBucket, "limitId")));
                }
            }

            return snapshot;
        }

        internal static AppServerConfigSnapshot BuildConfigSnapshot(IDictionary<string, object> result, string serverCwd = null)
        {
            var snapshot = new AppServerConfigSnapshot();
            AppServerCredentialReferenceMapper.Apply(snapshot, result);
            var config = AppServerJsonValueReader.GetDictionary(result, "config");
            snapshot.ModelId = AppServerJsonValueReader.GetString(config, "model");
            snapshot.ReviewModelId = AppServerJsonValueReader.GetString(config, "review_model");
            snapshot.ModelProviderId = AppServerJsonValueReader.GetString(config, "model_provider");
            snapshot.AuthCredentialsStore = AppServerJsonValueReader.GetString(config, "cli_auth_credentials_store");
            snapshot.ModelReasoningEffort = AppServerJsonValueReader.GetString(config, "model_reasoning_effort");
            snapshot.ApprovalPolicy = DescribeApprovalPolicyValue(AppServerJsonValueReader.GetValue(config, "approval_policy"));
            snapshot.SandboxMode = AppServerJsonValueReader.GetString(config, "sandbox_mode");
            snapshot.ModelContextWindow = AppServerJsonValueReader.GetNullableLong(config, "model_context_window");
            snapshot.ModelAutoCompactTokenLimit = AppServerJsonValueReader.GetNullableLong(config, "model_auto_compact_token_limit");
            snapshot.ModelReasoningSummary = AppServerJsonValueReader.GetString(config, "model_reasoning_summary");
            snapshot.ModelVerbosity = AppServerJsonValueReader.GetString(config, "model_verbosity");
            snapshot.ServiceTier = AppServerJsonValueReader.GetString(config, "service_tier");
            snapshot.WebSearchMode = AppServerJsonValueReader.GetString(config, "web_search");
            snapshot.ToolOutputTokenLimit = AppServerJsonValueReader.GetNullableLong(config, "tool_output_token_limit");
            snapshot.ProjectDocMaxBytes = AppServerJsonValueReader.GetNullableLong(config, "project_doc_max_bytes");

            var tools = AppServerJsonValueReader.GetDictionary(config, "tools");
            snapshot.ViewImageToolEnabled = AppServerJsonValueReader.GetNullableBool(tools, "view_image");
            var webSearchTool = AppServerJsonValueReader.GetDictionary(tools, "web_search");
            snapshot.WebSearchContextSize = AppServerJsonValueReader.GetString(webSearchTool, "context_size");

            var origins = AppServerJsonValueReader.GetDictionary(result, "origins");
            foreach (var pair in origins)
            {
                var metadata = pair.Value as IDictionary<string, object>;
                if (metadata == null)
                {
                    continue;
                }

                var source = AppServerJsonValueReader.GetDictionary(metadata, "name");
                snapshot.Origins[pair.Key] = new AppServerConfigOrigin
                {
                    KeyPath = pair.Key,
                    SourceText = BuildConfigLayerSourceText(source),
                    SourceType = GetConfigLayerSourceType(source),
                    Version = AppServerJsonValueReader.GetString(metadata, "version")
                };
            }

            var layers = AppServerJsonValueReader.GetArray(result, "layers").OfType<IDictionary<string, object>>().ToList();
            var userSource = layers.Select(layer => AppServerJsonValueReader.GetDictionary(layer, "name"))
                .FirstOrDefault(name => GetConfigLayerSourceType(name) == "user");
            var userFile = AppServerJsonValueReader.GetString(userSource, "file");
            foreach (var layer in layers)
            {
                var source = AppServerJsonValueReader.GetDictionary(layer, "name");
                var reason = AppServerJsonValueReader.GetString(layer, "disabledReason");
                if (snapshot.UntrustedProjectPath == null && GetConfigLayerSourceType(source) == "project")
                {
                    snapshot.UntrustedProjectPath = GetUntrustedProjectPath(
                        AppServerJsonValueReader.GetString(source, "dotCodexFolder"), reason, userFile);
                }
                snapshot.Layers.Add(new AppServerConfigLayer
                {
                    SourceText = BuildConfigLayerSourceText(source),
                    SourceType = GetConfigLayerSourceType(source),
                    Version = AppServerJsonValueReader.GetString(layer, "version"),
                    DisabledReason = reason,
                    FilePath = AppServerJsonValueReader.GetString(source, "file")
                });
            }

            var projects = AppServerJsonValueReader.GetDictionary(config, "projects");
            if (snapshot.UntrustedProjectPath != null)
            {
                var comparison = snapshot.UntrustedProjectPath.StartsWith("/", StringComparison.Ordinal)
                    ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                snapshot.ProjectExplicitlyUntrusted = projects.Any(pair =>
                    string.Equals(pair.Key, snapshot.UntrustedProjectPath, comparison) &&
                    AppServerJsonValueReader.GetString(pair.Value as IDictionary<string, object>, "trust_level") == "untrusted");
            }
            else if (userFile != null && !snapshot.Layers.Any(layer => layer.SourceType == "project") &&
                !string.IsNullOrEmpty(serverCwd))
            {
                // Never widen a folder selection to an inferred repository root or replace an existing trust decision.
                var unix = serverCwd.StartsWith("/", StringComparison.Ordinal);
                var separator = unix ? '/' : '\\';
                var path = serverCwd.TrimEnd(separator);
                bool absoluteFolder = unix ? path.Length > 0 : path.Length > 3 &&
                    ((char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\') || path.StartsWith(@"\\", StringComparison.Ordinal));
                var comparison = unix ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                if (absoluteFolder && !path.Any(char.IsControl) && !path.Split(separator).Any(part => part == "." || part == "..") &&
                    !projects.Any(pair => AppServerJsonValueReader.GetString(pair.Value as IDictionary<string, object>, "trust_level") != null &&
                        (path + separator).StartsWith(pair.Key.TrimEnd(separator) + separator, comparison)))
                {
                    snapshot.NewProjectPath = unix ? path : path.ToLowerInvariant();
                }
            }
            if (serverCwd != null && snapshot.ProjectToTrust != null)
            {
                var unix = serverCwd.StartsWith("/", StringComparison.Ordinal);
                var separator = unix ? '/' : '\\';
                snapshot.TrustMatchesRequestedWorkspace = string.Equals(serverCwd.TrimEnd(separator),
                    snapshot.ProjectToTrust.TrimEnd(separator), unix ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            }
            return snapshot;
        }

        // The protocol supplies the trust key in disabledReason. Only accept it from a project layer
        // when both its own .codex folder and the runtime's user config corroborate the guidance.
        private static string GetUntrustedProjectPath(string folder, string reason, string userFile)
        {
            const string prefix = "To load project-local config, hooks, and exec policies, add ";
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(userFile) || reason == null ||
                !reason.StartsWith(prefix, StringComparison.Ordinal)) return null;

            var suffix = " as a trusted project in " + userFile + ".";
            if (!reason.EndsWith(suffix, StringComparison.Ordinal) || reason.Length <= prefix.Length + suffix.Length) return null;

            var path = reason.Substring(prefix.Length, reason.Length - prefix.Length - suffix.Length);
            var unix = path.StartsWith("/", StringComparison.Ordinal);
            var separator = unix ? '/' : '\\';
            var comparison = unix ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (!unix && !(path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\') &&
                !path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            if (path.Any(char.IsControl) || path.Split(separator).Any(part => part == "." || part == "..") ||
                !folder.EndsWith(separator + ".codex", comparison) ||
                !folder.StartsWith(path.TrimEnd(separator) + separator, comparison)) return null;
            return path;
        }

        internal static AppServerModelOption BuildModelOption(IDictionary<string, object> source)
        {
            var modelId = AppServerJsonValueReader.GetString(source, "model");
            if (string.IsNullOrWhiteSpace(modelId))
            {
                modelId = AppServerJsonValueReader.GetString(source, "id");
            }

            var displayName = AppServerJsonValueReader.GetString(source, "displayName");
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = modelId;
            }

            var option = new AppServerModelOption
            {
                ModelId = modelId,
                DisplayName = displayName,
                Description = AppServerJsonValueReader.GetString(source, "description"),
                IsDefault = AppServerJsonValueReader.GetNullableBool(source, "isDefault").GetValueOrDefault(),
                DefaultReasoningEffort = AppServerJsonValueReader.GetString(source, "defaultReasoningEffort"),
                DefaultServiceTier = AppServerJsonValueReader.GetString(source, "defaultServiceTier")
            };

            foreach (var effortObject in AppServerJsonValueReader.GetArray(source, "supportedReasoningEfforts"))
            {
                var effort = effortObject as IDictionary<string, object>;
                if (effort == null)
                {
                    continue;
                }

                var effortId = AppServerJsonValueReader.GetString(effort, "reasoningEffort");
                if (string.IsNullOrWhiteSpace(effortId))
                {
                    continue;
                }

                option.ReasoningEfforts.Add(new AppServerModelEffortOption
                {
                    EffortId = effortId,
                    Description = AppServerJsonValueReader.GetString(effort, "description")
                });
            }

            AddServiceTiers(option.ServiceTiers, AppServerJsonValueReader.GetArray(source, "serviceTiers"));
            if (option.ServiceTiers.Count == 0)
            {
                AddServiceTiers(option.ServiceTiers, AppServerJsonValueReader.GetArray(source, "additionalSpeedTiers"));
            }

            return option;
        }

        private static AppServerRateLimitResetCredit BuildRateLimitResetCredit(IDictionary<string, object> source)
        {
            var grantedAt = AppServerJsonValueReader.GetNullableLong(source, "grantedAt");
            var expiresAt = AppServerJsonValueReader.GetNullableLong(source, "expiresAt");
            return new AppServerRateLimitResetCredit
            {
                Id = AppServerJsonValueReader.GetString(source, "id"),
                ResetType = AppServerJsonValueReader.GetString(source, "resetType"),
                Status = AppServerJsonValueReader.GetString(source, "status"),
                GrantedAtLocalTime = grantedAt.HasValue
                    ? DateTimeOffset.FromUnixTimeSeconds(grantedAt.Value).LocalDateTime
                    : default(DateTime),
                ExpiresAtLocalTime = expiresAt.HasValue
                    ? (DateTime?)DateTimeOffset.FromUnixTimeSeconds(expiresAt.Value).LocalDateTime
                    : null,
                Title = AppServerJsonValueReader.GetString(source, "title"),
                Description = AppServerJsonValueReader.GetString(source, "description")
            };
        }

        private static void AddServiceTiers(List<AppServerModelServiceTier> target, IEnumerable<object> source)
        {
            foreach (var tierObject in source)
            {
                var legacyId = tierObject as string;
                if (!string.IsNullOrWhiteSpace(legacyId))
                {
                    target.Add(new AppServerModelServiceTier
                    {
                        Id = legacyId,
                        Name = legacyId
                    });
                    continue;
                }

                var tier = tierObject as IDictionary<string, object>;
                if (tier == null)
                {
                    continue;
                }

                var id = AppServerJsonValueReader.GetString(tier, "id");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                target.Add(new AppServerModelServiceTier
                {
                    Id = id,
                    Name = AppServerJsonValueReader.GetString(tier, "name"),
                    Description = AppServerJsonValueReader.GetString(tier, "description")
                });
            }
        }

        private static AppServerRateLimitBucket BuildRateLimitBucket(IDictionary<string, object> source, string fallbackLimitId)
        {
            return new AppServerRateLimitBucket
            {
                LimitId = AppServerJsonValueReader.GetString(source, "limitId") ?? fallbackLimitId,
                LimitName = AppServerJsonValueReader.GetString(source, "limitName"),
                PlanType = AppServerJsonValueReader.GetString(source, "planType"),
                Primary = BuildRateLimitWindow(AppServerJsonValueReader.GetDictionary(source, "primary")),
                Secondary = BuildRateLimitWindow(AppServerJsonValueReader.GetDictionary(source, "secondary")),
                Credits = BuildCreditsInfo(AppServerJsonValueReader.GetDictionary(source, "credits"))
            };
        }

        private static AppServerRateLimitWindowInfo BuildRateLimitWindow(IDictionary<string, object> source)
        {
            if (source == null || source.Count == 0)
            {
                return null;
            }

            var resetsAt = AppServerJsonValueReader.GetNullableLong(source, "resetsAt");
            return new AppServerRateLimitWindowInfo
            {
                UsedPercent = AppServerJsonValueReader.GetNullableDecimal(source, "usedPercent").GetValueOrDefault(),
                WindowDurationMinutes = AppServerJsonValueReader.GetNullableInt(source, "windowDurationMins"),
                ResetsAtLocalTime = resetsAt.HasValue
                    ? (DateTime?)DateTimeOffset.FromUnixTimeSeconds(resetsAt.Value).LocalDateTime
                    : null
            };
        }

        private static AppServerCreditsInfo BuildCreditsInfo(IDictionary<string, object> source)
        {
            if (source == null || source.Count == 0)
            {
                return null;
            }

            return new AppServerCreditsInfo
            {
                HasCredits = AppServerJsonValueReader.GetNullableBool(source, "hasCredits").GetValueOrDefault(),
                Unlimited = AppServerJsonValueReader.GetNullableBool(source, "unlimited").GetValueOrDefault(),
                Balance = AppServerJsonValueReader.GetString(source, "balance")
            };
        }

        private static string DescribeApprovalPolicyValue(object value)
        {
            if (value == null)
            {
                return null;
            }

            var text = value as string;
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }

            var dictionary = value as IDictionary<string, object>;
            if (dictionary != null)
            {
                return dictionary.ContainsKey("granular") ? "granular" : "object";
            }

            return Convert.ToString(value);
        }

        private static string BuildConfigLayerSourceText(IDictionary<string, object> source)
        {
            var sourceType = GetConfigLayerSourceType(source);
            if (string.Equals(sourceType, "mdm", StringComparison.Ordinal))
            {
                return LF(
                    "AppServerClient.ConfigSource.Mdm.Template",
                    "MDM: {0}/{1}",
                    AppServerJsonValueReader.GetString(source, "domain") ?? SharedLocalization.Text("AppServerClient.Value.UnknownDomain", "(Unknown domain)"),
                    AppServerJsonValueReader.GetString(source, "key") ?? SharedLocalization.Text("AppServerClient.Value.UnknownKey", "(Unknown key)"));
            }

            switch (sourceType)
            {
                case "user":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.User.Prefix", "User config: ") + AppServerPathUtilities.NormalizeDisplayPath(AppServerJsonValueReader.GetString(source, "file"));
                case "project":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.Project.Prefix", "Project config: ") + AppServerPathUtilities.NormalizeDisplayPath(AppServerJsonValueReader.GetString(source, "dotCodexFolder"));
                case "system":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.System.Prefix", "System config: ") + AppServerPathUtilities.NormalizeDisplayPath(AppServerJsonValueReader.GetString(source, "file"));
                case "sessionFlags":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.SessionArguments", "Session arguments");
                case "legacyManagedConfigTomlFromFile":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.LegacyManaged.Prefix", "Legacy managed config: ") + AppServerPathUtilities.NormalizeDisplayPath(AppServerJsonValueReader.GetString(source, "file"));
                case "legacyManagedConfigTomlFromMdm":
                    return SharedLocalization.Text("AppServerClient.ConfigSource.LegacyMdmManaged", "Legacy MDM managed config");
                default:
                    return SharedLocalization.Text("AppServerClient.ConfigSource.UnknownLayer", "Unknown config layer");
            }
        }

        private static string GetConfigLayerSourceType(IDictionary<string, object> source)
        {
            return AppServerJsonValueReader.GetString(source, "type") ?? string.Empty;
        }

        private static string GetFirstNonEmpty(params string[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return null;
        }

        private static string LF(string key, string fallback, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, SharedLocalization.Text(key, fallback), args ?? Array.Empty<object>());
        }
    }
}
