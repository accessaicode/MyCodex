using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.DTOs;
using MyCodex.Infrastructure.BrowserUse;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Application.Tests.TestSupport;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class BrowserUsePluginSetupTests
    {
        [Test]
        public void BuiltBrowserPluginPackagePassesVerification()
        {
            var installation = TestContext.CurrentContext.TestDirectory;

            Assert.That(BrowserUsePluginSetup.VerifyPackage(installation),
                Is.EqualTo(Path.Combine(installation, "browser-use")));
        }

        [TestCase("older", true, true)]
        [TestCase("missing", true, true)]
        [TestCase("stale-content", true, true)]
        [TestCase("current", true, false)]
        [TestCase("current", false, true)]
        public async Task ExistingSourcePathChecksTheActualCachedPlugin(string cacheState, bool enabled, bool changed)
        {
            var installation = TestContext.CurrentContext.TestDirectory;
            var root = BrowserUsePluginSetup.VerifyPackage(installation);
            var source = Path.Combine(root, "plugins", "browser-use");
            var manifest = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                File.ReadAllText(Path.Combine(source, ".codex-plugin", "plugin.json")));
            var expectedVersion = (string)manifest["version"];
            var cache = Path.Combine(TestContext.CurrentContext.WorkDirectory, "cache-" + Guid.NewGuid().ToString("N"),
                "plugins", "cache", BrowserUsePluginSetup.Marketplace, "browser-use");
            string cachedSkill = null;
            void InstallCache(string version)
            {
                var target = Path.Combine(cache, version);
                foreach (var relative in new[] { ".codex-plugin/plugin.json", "skills/browser-use/SKILL.md" })
                {
                    var file = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.Copy(Path.Combine(source, relative), file, true);
                }
                cachedSkill = Path.Combine(target, "skills", "browser-use", "SKILL.md");
            }
            if (cacheState != "missing") InstallCache(cacheState == "older" ? "0.0.0" : expectedVersion);
            if (cacheState == "stale-content") File.AppendAllText(cachedSkill, "\nOld desktop routing fixture.\n");
            var methods = new List<string>();
            var client = (AppServerClient)FormatterServices.GetUninitializedObject(typeof(AppServerClient));
            var operations = new AppServerClientOperations(() => { }, () => new AppServerProtocolCapabilities
            {
                SupportsInstalledPluginObservation = true, SupportsMarketplaceRegistration = true,
                SupportsPluginManagement = true, SupportsPluginMutation = true, SupportsSkills = true
            }, (method, parameters, token, timeout) =>
            {
                methods.Add(method);
                IDictionary<string, object> result = new Dictionary<string, object>();
                if (method == "plugin/installed")
                    result["marketplaces"] = new object[] { new Dictionary<string, object>
                    {
                        { "name", BrowserUsePluginSetup.Marketplace },
                        { "plugins", new object[] { new Dictionary<string, object>
                            {
                                { "id", BrowserUsePluginSetup.PluginId }, { "name", "browser-use" },
                                { "installed", true }, { "enabled", enabled }, { "localVersion", expectedVersion },
                                { "source", new Dictionary<string, object> { { "type", "local" }, { "path", source } } }
                            }
                        } }
                    } };
                else if (method == "skills/list") result["data"] = new object[] { new Dictionary<string, object>
                {
                    { "cwd", root }, { "skills", new object[] { new Dictionary<string, object>
                        { { "name", "browser-use:browser-use" }, { "path", cachedSkill }, { "enabled", true } } } }
                } };
                else if (method == "marketplace/add") result["marketplaceName"] = BrowserUsePluginSetup.Marketplace;
                else if (method == "plugin/install") InstallCache(expectedVersion);
                else if (method == "config/batchWrite") enabled = true;
                else Assert.Fail("Unexpected setup mutation: " + method);
                return Task.FromResult(result);
            }, (path, _) => path, path => path, path => path, (path, _, __) => path, (_, __, ___) => { }, _ => { });
            FormTestDriver.SetField(client, "_operations", operations);

            Assert.That(await BrowserUsePluginSetup.EnableAsync(client, installation, CancellationToken.None), Is.EqualTo(changed));
            Assert.That(methods.Count(method => method == "plugin/install"), Is.EqualTo(changed ? 1 : 0));
            Assert.That(File.ReadAllBytes(cachedSkill), Is.EqualTo(File.ReadAllBytes(Path.Combine(source, "skills/browser-use/SKILL.md"))));
            Assert.That(enabled, Is.True);
            methods.Clear();
            Assert.That(await BrowserUsePluginSetup.EnableAsync(client, installation, CancellationToken.None), Is.False);
            Assert.That(methods, Is.EqualTo(new[] { "plugin/installed", "skills/list" }));
        }

        [Test]
        public void OwnedPluginRoutesStopInterruptAndSubagentCleanupToTheBrowserRuntime()
        {
            using (var resource = typeof(WindowsBrowserExtensionSetupService).Assembly.GetManifestResourceStream("MyCodex.BrowserUse.PluginManifest"))
            using (var reader = new StreamReader(resource))
            {
                var plugin = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                var hooks = (IDictionary<string, object>)((IDictionary<string, object>)plugin["hooks"])["hooks"];
                foreach (var name in new[] { "Stop", "Interrupt", "SubagentStop" })
                {
                    var group = (IDictionary<string, object>)((IList)hooks[name])[0];
                    var hook = (IDictionary<string, object>)((IList)group["hooks"])[0];
                    Assert.That(hook["server"], Is.EqualTo("cua_repl"));
                    Assert.That(hook["tool"], Is.EqualTo("turn_ended"));
                    var input = (IDictionary<string, object>)hook["input"];
                    Assert.That(input["session_id"], Is.EqualTo(name == "SubagentStop" ? "${agent_id}" : "${session_id}"));
                    Assert.That(input["turn_id"], Is.EqualTo("${turn_id}"));
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PluginPackageRejectsUnexpectedMcpOrTamperedSkillFiles(bool tampered)
        {
            var installation = Path.Combine(TestContext.CurrentContext.WorkDirectory, "browser-plugin-" + Guid.NewGuid().ToString("N"));
            var resources = new Dictionary<string, string>
            {
                { ".agents/plugins/marketplace.json", "MyCodex.BrowserUse.PluginMarketplace" },
                { "plugins/browser-use/.codex-plugin/plugin.json", "MyCodex.BrowserUse.PluginManifest" },
                { "plugins/browser-use/skills/browser-use/SKILL.md", "MyCodex.BrowserUse.PluginSkill" }
            };
            foreach (var item in resources)
            {
                var path = Path.Combine(installation, "browser-use", item.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var source = typeof(WindowsBrowserExtensionSetupService).Assembly.GetManifestResourceStream(item.Value))
                using (var destination = File.Create(path)) source.CopyTo(destination);
            }
            Assert.That(BrowserUsePluginSetup.VerifyPackage(installation), Is.EqualTo(Path.Combine(installation, "browser-use")));
            var changed = Path.Combine(installation, "browser-use", "plugins", "browser-use",
                tampered ? "skills/browser-use/SKILL.md" : ".mcp.json");
            File.WriteAllText(changed, "untrusted fixture");
            Assert.Throws<InvalidDataException>(() => BrowserUsePluginSetup.VerifyPackage(installation));
        }

        [TestCase(false, false, false, BrowserAutomationToolState.Missing)]
        [TestCase(true, false, false, BrowserAutomationToolState.Disabled)]
        [TestCase(true, true, false, BrowserAutomationToolState.Configured)]
        [TestCase(false, false, true, BrowserAutomationToolState.Ready)]
        public void SetupStateDoesNotConfuseInstalledNativeBridgeWithConversationTools(bool installed, bool enabled, bool tools, BrowserAutomationToolState expected)
        {
            var plugins = new List<AppServerPluginSummary>();
            if (installed) plugins.Add(new AppServerPluginSummary { PluginId = BrowserUsePluginSetup.PluginId, Installed = true, Enabled = enabled });
            var servers = new List<AppServerMcpServerStatus>();
            if (tools) servers.Add(new AppServerMcpServerStatus { ServerName = "cua_repl", ToolCount = 3 });
            Assert.That(BrowserUsePluginSetup.State(plugins, servers), Is.EqualTo(expected));
        }

        [Test]
        public void FailedOrDisabledMcpServerDoesNotReportReady()
        {
            var plugins = new[] { new AppServerPluginSummary { PluginId = "chrome@openai-bundled", Installed = true, Enabled = true } };
            var server = new AppServerMcpServerStatus { ServerName = "cua_repl", ToolCount = 3, ErrorText = "fixture failure" };
            Assert.That(BrowserUsePluginSetup.State(plugins, new[] { server }), Is.EqualTo(BrowserAutomationToolState.Configured));
            server.ErrorText = null;
            server.Enabled = false;
            Assert.That(BrowserUsePluginSetup.State(plugins, new[] { server }), Is.EqualTo(BrowserAutomationToolState.Configured));
        }

        [Test]
        public void InstalledOwnedPluginIsRecognizedByTheActualThreadConfigurationPlanner()
        {
            var config = new Dictionary<string, object>();
            Assert.That(BrowserUseConfigurationPlanner.IsRequested(config, null), Is.False);
            config["plugins"] = new Dictionary<string, object>
            {
                { BrowserUsePluginSetup.PluginId, new Dictionary<string, object> { { "enabled", true } } }
            };
            Assert.That(BrowserUseConfigurationPlanner.IsRequested(config, null), Is.True);
            Assert.That(BrowserUsePluginSetup.EnableKey, Is.EqualTo("plugins.\"browser-use@mycodex-browser-use\".enabled"));
        }
    }
}
