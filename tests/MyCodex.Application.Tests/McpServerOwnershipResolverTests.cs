using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class McpServerOwnershipResolverTests
    {
        [TestCase("user", null, false, McpServerOwnership.UserConfig, false)]
        [TestCase("user", null, true, McpServerOwnership.AuthenticationCenter, true)]
        [TestCase(null, null, true, McpServerOwnership.AuthenticationCenter, true)]
        [TestCase("project", null, false, McpServerOwnership.ProjectConfig, false)]
        [TestCase("system", null, false, McpServerOwnership.Policy, false)]
        [TestCase("mdm", null, false, McpServerOwnership.Policy, false)]
        [TestCase("legacyManagedConfigTomlFromFile", null, false, McpServerOwnership.Policy, false)]
        [TestCase(null, "bridge@market", false, McpServerOwnership.Plugin, false)]
        [TestCase("sessionFlags", null, false, McpServerOwnership.Runtime, false)]
        [TestCase(null, null, false, McpServerOwnership.Runtime, false)]
        public void Resolve_FollowsTheLayerThatDefinesTheServer(
            string sourceType,
            string pluginId,
            bool managed,
            McpServerOwnership expected,
            bool editableHere)
        {
            var server = new AppServerMcpServerStatus { ServerName = "demo", ConfigSourceType = sourceType, PluginId = pluginId };

            var ownership = McpServerOwnershipResolver.Resolve(server, managed);

            Assert.That(ownership, Is.EqualTo(expected));
            Assert.That(McpServerOwnershipResolver.CanEditHere(ownership), Is.EqualTo(editableHere));
        }
    }
}
