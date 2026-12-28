using System.Collections.Generic;
using MyCodex.Application.Capabilities;
using MyCodex.Infrastructure.BrowserUse;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class BrowserUseToolInstructionTests
    {
        [Test]
        public void DescribesOnlyThisToolsCapabilitiesAndPreservesExistingInstructions()
        {
            var text = BrowserUseToolInstructionComposer.Compose("Existing Office instructions");
            Assert.That(text, Does.StartWith("Existing Office instructions"));
            Assert.That(text, Does.Contain("mcp__cua_repl__js").And.Contain("external web pages"));
            Assert.That(text, Does.Not.Contain("node_repl").And.Not.Contain("@oai/sky").And.Not.Contain("must"));
            Assert.That(BrowserUseToolInstructionComposer.Compose(text), Is.EqualTo(text));
        }

        [Test]
        public void ThreadOverridePreservesOtherInstructionsAndDoesNotChangeInputsOrGlobalConfig()
        {
            var config = new Dictionary<string, object> { { "developer_instructions", "global instructions" } };
            var overrides = new Dictionary<string, object> { { "developer_instructions", "thread instructions" }, { "model", "keep" } };
            var result = BrowserUseConfigurationPlanner.ApplyToolInstructions(config, overrides);
            Assert.That(result["developer_instructions"], Does.StartWith("thread instructions"));
            Assert.That(result["model"], Is.EqualTo("keep"));
            Assert.That(config["developer_instructions"], Is.EqualTo("global instructions"));
            Assert.That(overrides["developer_instructions"], Is.EqualTo("thread instructions"));
            var inherited = BrowserUseConfigurationPlanner.ApplyToolInstructions(config, new Dictionary<string, object>());
            Assert.That(inherited["developer_instructions"], Does.StartWith("global instructions"));
            var cleared = BrowserUseConfigurationPlanner.ApplyToolInstructions(config,
                new Dictionary<string, object> { { "developer_instructions", null } });
            Assert.That(cleared["developer_instructions"], Does.Not.Contain("global instructions"));
        }
    }
}
