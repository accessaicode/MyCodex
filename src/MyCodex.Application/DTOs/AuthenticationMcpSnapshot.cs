using System;
using System.Collections.Generic;

namespace MyCodex.Application.DTOs
{
    public sealed class AuthenticationMcpSnapshot
    {
        public string Version { get; set; }
        public List<AuthenticationMcpServer> Servers { get; set; } = new List<AuthenticationMcpServer>();
        /// <summary>Applications other than Codex that the backend can manage; empty when it cannot.</summary>
        public List<AuthenticationMcpApplication> Applications { get; set; } = new List<AuthenticationMcpApplication>();
        /// <summary>Another MyCodex store already manages the other applications on this machine.</summary>
        public bool ApplicationsOwnedElsewhere { get; set; }
        /// <summary>The configuration files changed outside MyCodex and could not be followed yet.</summary>
        public bool ExternalChangesPending { get; set; }
        /// <summary>The backend follows the configuration files itself; older backends needed an explicit import.</summary>
        public bool FollowsConfigurationFiles { get; set; }
    }

    public sealed class AuthenticationMcpServer
    {
        public string Id { get; set; }
        public bool Enabled { get; set; }
        public Dictionary<string, object> Config { get; set; }
        /// <summary>Application id to whether the server is written into that application's file.</summary>
        public Dictionary<string, bool> Applications { get; set; } = new Dictionary<string, bool>(StringComparer.Ordinal);
    }

    public sealed class AuthenticationMcpApplication
    {
        public const string Codex = "codex";

        public string Id { get; set; }
        public bool Detected { get; set; }
        public bool Authorized { get; set; }
    }
}
