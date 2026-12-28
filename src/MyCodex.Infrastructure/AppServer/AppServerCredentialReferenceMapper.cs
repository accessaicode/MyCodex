using System.Collections;
using System.Collections.Generic;
using MyCodex.Application.DTOs;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerCredentialReferenceMapper
    {
        internal static void Apply(AppServerConfigSnapshot snapshot, IDictionary<string, object> result)
        {
            var config = AppServerJsonValueReader.GetDictionary(result, "config");
            snapshot.CredentialReferenceScope = "effective_config";
            var layers = result != null && result.TryGetValue("layers", out var rawLayers) && rawLayers is IEnumerable sequence ? sequence : new object[0];
            foreach (var item in layers)
            {
                var layer = item as IDictionary<string, object>;
                if (layer == null) continue;
                var name = AppServerJsonValueReader.GetDictionary(layer, "name");
                if (AppServerJsonValueReader.GetString(name, "type") == "user" &&
                    string.IsNullOrEmpty(AppServerJsonValueReader.GetString(layer, "disabledReason")) &&
                    layer.TryGetValue("config", out var value) && value is IDictionary<string, object> user)
                {
                    config = user;
                    snapshot.CredentialReferenceScope = "user_layer";
                    snapshot.CredentialReferenceFilePath = AppServerJsonValueReader.GetString(name, "file");
                    break;
                }
            }
            var provider = AppServerJsonValueReader.GetString(config, "model_provider") ?? "openai";
            snapshot.CredentialReferenceProviderId = provider;
            snapshot.CredentialReferenceHasProfile = config.ContainsKey("profile");
            var table = AppServerJsonValueReader.GetDictionary(AppServerJsonValueReader.GetDictionary(config, "model_providers"), provider);
            if (table.ContainsKey("env_key"))
                Add(snapshot, "env_key", table["env_key"] as string);
            foreach (var header in AppServerJsonValueReader.GetDictionary(table, "env_http_headers"))
                Add(snapshot, "env_http_headers", header.Value as string);
        }

        private static void Add(AppServerConfigSnapshot snapshot, string field, string name)
        {
            // Bound diagnostics even for unusually large provider maps. No credential values are copied.
            if (snapshot.CredentialEnvironmentReferences.Count < 32)
                snapshot.CredentialEnvironmentReferences.Add(new AppServerCredentialEnvironmentReference { Field = field, VariableName = name });
            else snapshot.CredentialReferencesTruncated = true;
        }
    }
}
