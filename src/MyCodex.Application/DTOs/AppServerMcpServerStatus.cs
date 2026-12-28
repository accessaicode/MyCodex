using System.Collections.Generic;

namespace MyCodex.Application.DTOs
{
    public class AppServerMcpServerStatus
    {
        public AppServerMcpServerStatus()
        {
            Resources = new List<AppServerMcpResourceSummary>();
            ResourceTemplates = new List<AppServerMcpResourceSummary>();
        }

        public string ServerName { get; set; }

        public string Status { get; set; }

        public string AuthStatus { get; set; }

        public bool? Enabled { get; set; }

        public int? ToolCount { get; set; }

        public int? ResourceCount { get; set; }

        public int? ResourceTemplateCount { get; set; }

        public List<AppServerMcpResourceSummary> Resources { get; private set; }

        public List<AppServerMcpResourceSummary> ResourceTemplates { get; private set; }

        public string SourceSummary { get; set; }

        public string SourceDetail { get; set; }

        public Dictionary<string, object> ConfigValues { get; set; }

        /// <summary>Plugin that provides this server, when the runtime reports one.</summary>
        public string PluginId { get; set; }

        /// <summary>Config layer type that defines this server (user, project, system, ...); null when it is not in the config.</summary>
        public string ConfigSourceType { get; set; }

        public string ConfigSourceText { get; set; }

        public bool SupportsOAuth { get; set; }

        public bool? IsRequired { get; set; }

        public string OAuthResource { get; set; }

        public string EnabledToolsText { get; set; }

        public string DisabledToolsText { get; set; }

        public string EnvironmentText { get; set; }

        public string ErrorText { get; set; }

        public string DetailText { get; set; }
    }
}
