using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.BrowserUse;
using MyCodex.Infrastructure.Codex;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class RetiredDesktopIntegrationTests
    {
        [TestCase(@"\\.\pipe\mycodex-cua-old", "1", true)]
        [TestCase(@"\\.\pipe\another-tool", "1", false)]
        [TestCase(@"\\.\pipe\mycodex-cua-old", "0", false)]
        [TestCase(null, "1", false)]
        public void SuppressesOnlyTheOldOwnedPipeAndPreservesOtherTools(string pipe, string native, bool suppressed)
        {
            var config = Json("{'mcp_servers':{'node_repl':{'command':'C:/tools/node_repl.exe','enabled':true}}}");
            var node = Child(Child(config, "mcp_servers"), "node_repl");
            node["env"] = new Dictionary<string, object>
            {
                { "SKY_CUA_NATIVE_PIPE", native }, { "SKY_CUA_NATIVE_PIPE_DIRECTORY", pipe }
            };
            var overrides = Json("{'model':'keep','mcp_servers':{'nvda':{'command':'nvda-tool'},'custom':{'url':'http://localhost:9'}}}");
            var before = Serialize(config);
            var explicitBefore = Serialize(overrides);
            var result = RetiredDesktopIntegration.Suppress(config, overrides);
            var servers = Child(result, "mcp_servers");
            Assert.That(servers.ContainsKey("node_repl"), Is.EqualTo(suppressed));
            if (suppressed) Assert.That(Child(servers, "node_repl")["enabled"], Is.False);
            Assert.That(Child(servers, "nvda")["command"], Is.EqualTo("nvda-tool"));
            Assert.That(Child(servers, "custom")["url"], Is.EqualTo("http://localhost:9"));
            Assert.That(result["model"], Is.EqualTo("keep"));
            Assert.That(Serialize(config), Is.EqualTo(before));
            Assert.That(Serialize(overrides), Is.EqualTo(explicitBefore));
        }

        [Test]
        public void RetiredPluginsAreSuppressedOnlyInReturnedOverrides()
        {
            var config = Json("{'plugins':{'computer-use@mycodex-computer-use':{'enabled':true},'computer-use@openai-bundled':{'enabled':true},'custom@local':{'enabled':true}}}");
            var before = Serialize(config);
            var result = RetiredDesktopIntegration.Suppress(config, null);
            var plugins = Child(result, "plugins");
            Assert.That(Child(plugins, RetiredDesktopIntegration.PluginId)["enabled"], Is.False);
            Assert.That(Child(plugins, RetiredDesktopIntegration.LegacyPluginId)["enabled"], Is.False);
            Assert.That(plugins.ContainsKey("custom@local"), Is.False);
            Assert.That(Serialize(config), Is.EqualTo(before));
        }

        [TestCase("\n", false)]
        [TestCase("\r\n", false)]
        [TestCase("\n", true)]
        [TestCase("\r\n", true)]
        public void RemovesOnlyKnownRoutingBlockAndPreservesUserInstructions(string newline, bool windowRecoveryVariant)
        {
            var nativeRouting = windowRecoveryVariant
                ? "For Windows desktop interfaces, including system dialogs and browser-internal pages, use the node_repl MCP server (mcp__node_repl__js) with @oai/sky, following the installed computer-use skill. That server owns the authorized desktop connection. Some packaged system apps, such as Windows Settings, expose no window that Computer Use can target; if launch_app reports that, tell the user instead of relaunching or switching to other UI automation."
                : "For Windows desktop interfaces, including Settings, system dialogs and browser-internal pages, use the node_repl MCP server (mcp__node_repl__js) with @oai/sky, following the installed computer-use skill. That server owns the authorized desktop connection.";
            var old = "# MyCodex UI tool routing" + newline +
                "Use the capabilities configured for this conversation. Generic upstream tool descriptions can describe additional providers that this host has not enabled." + newline +
                nativeRouting;
            var instructions = "Keep Office instructions." + newline + newline + old + newline + newline + "Use my independently installed skill.";
            var config = new Dictionary<string, object> { { "developer_instructions", instructions } };
            var cleaned = (string)RetiredDesktopIntegration.Suppress(config, null)["developer_instructions"];
            Assert.That(cleaned, Does.StartWith("Keep Office instructions.").And.EndWith("Use my independently installed skill."));
            Assert.That(cleaned, Does.Not.Contain("@oai/sky").And.Not.Contain("MyCodex UI tool routing"));
            Assert.That(RetiredDesktopIntegration.RemoveRoutingInstructions(cleaned), Is.EqualTo(cleaned));
            Assert.That(config["developer_instructions"], Is.EqualTo(instructions));
            Assert.That(RetiredDesktopIntegration.RemoveRoutingInstructions("# MyCodex UI tool routing\nMy own instructions"),
                Is.EqualTo("# MyCodex UI tool routing\nMy own instructions"));
            var explicitlyCleared = RetiredDesktopIntegration.Suppress(config, Json("{'developer_instructions':null}"));
            Assert.That(explicitlyCleared["developer_instructions"], Is.Null);
        }

        [Test]
        public async Task DesktopEnabledInOldSettingsCannotLoadComponentsOrInstallAPlugin()
        {
            var calls = new List<string>();
            var config = Json("{'plugins':{'computer-use@mycodex-computer-use':{'enabled':true}}}");
            using (var manager = new BrowserUseSessionManager("missing.exe", "unused", (method, args, token) =>
            {
                calls.Add(method);
                return Task.FromResult<IDictionary<string, object>>(new Dictionary<string, object> { { "config", config } });
            }, null, browserComponentsLoader: _ => throw new AssertionException("Unexpected runtime load")))
            {
                var parameters = Json("{'cwd':'C:/fixture','config':{'mcp_servers':{'custom':{'command':'keep.exe'}}}}");
                Assert.That(await manager.PrepareAsync(parameters, CancellationToken.None), Is.Null);
                Assert.That(calls, Is.EqualTo(new[] { "config/read" }));
                var overrides = Child(parameters, "config");
                Assert.That(Child(Child(overrides, "plugins"), RetiredDesktopIntegration.PluginId)["enabled"], Is.False);
                Assert.That(Child(Child(overrides, "mcp_servers"), "custom")["command"], Is.EqualTo("keep.exe"));
                Assert.That(overrides.ContainsKey("developer_instructions"), Is.False);
            }
        }

        private static IDictionary<string, object> Child(IDictionary<string, object> values, string name) => AppServerJsonValueReader.GetDictionary(values, name);
        private static IDictionary<string, object> Json(string value) => (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(value.Replace('\'', '"'));
        private static string Serialize(object value) => new JavaScriptSerializer().Serialize(value);
    }
}
