using MyCodex.Application.DTOs;

namespace MyCodex.Application.Services
{
    public static class McpServerOwnershipResolver
    {
        public static McpServerOwnership Resolve(AppServerMcpServerStatus server, bool managedByAuthenticationCenter)
        {
            if (managedByAuthenticationCenter)
            {
                return McpServerOwnership.AuthenticationCenter;
            }

            switch (server?.ConfigSourceType ?? string.Empty)
            {
                case "user":
                    return McpServerOwnership.UserConfig;
                case "project":
                    return McpServerOwnership.ProjectConfig;
                case "system":
                case "mdm":
                case "legacyManagedConfigTomlFromFile":
                case "legacyManagedConfigTomlFromMdm":
                    return McpServerOwnership.Policy;
            }

            return string.IsNullOrWhiteSpace(server?.PluginId)
                ? McpServerOwnership.Runtime
                : McpServerOwnership.Plugin;
        }

        // The authentication center follows the user config, so a user server it has not taken in yet waits for a refresh.
        public static bool CanEditHere(McpServerOwnership ownership)
        {
            return ownership == McpServerOwnership.AuthenticationCenter;
        }
    }
}
