using System.IO;
using MyCodex.Application.Tests.SourceGuards;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class OfficePluginOnlyHostTests
    {
        [Category(SourceGuardCategory.SourceBehavior)]
        [Test]
        public void OfficePromptGuidanceUsesCapabilityFirstToolSelection()
        {
            var source = RepositorySource.ReadSourceFile("OfficeDeveloperInstructionComposer.cs");

            Assert.That(source, Does.Contain("OfficeCapabilityPackage.CreateDefault()"));
            Assert.That(source, Does.Contain("selected Skill, plugin, MCP tool, or CLI tool"));
            Assert.That(source, Does.Not.Contain("local Office automation"));
            Assert.That(source, Does.Not.Contain("Office automation surface"));
            Assert.That(source, Does.Not.Contain("legacy MyCodex internal slash-style Office tool"));
            Assert.That(source, Does.Not.Contain("Prefer mycodex-office"));
            Assert.That(source, Does.Not.Contain("MyCodex internal Office document tools"));
        }
    }
}
