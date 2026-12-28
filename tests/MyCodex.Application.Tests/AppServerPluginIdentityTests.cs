using MyCodex.Application.Services;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class AppServerPluginIdentityTests
    {
        [TestCase("github@openai-curated", "github")]
        [TestCase("@scope/pkg@market", "@scope/pkg")]
        [TestCase("  github@market  ", "github")]
        [TestCase("github", "github")]
        [TestCase("@scope/pkg", "@scope/pkg")]
        [TestCase("github@", "github")]
        [TestCase(" ", null)]
        [TestCase(null, null)]
        public void GetBaseName_SplitsAtTheLastSeparator(string pluginId, string expected)
        {
            Assert.That(AppServerPluginIdentity.GetBaseName(pluginId), Is.EqualTo(expected));
        }

        [TestCase("github@openai-curated", true)]
        [TestCase("@scope/pkg@market", true)]
        [TestCase("@scope/pkg", false)]
        [TestCase("github@", false)]
        [TestCase("github", false)]
        [TestCase(null, false)]
        public void HasMarketplaceQualifier_RequiresNameAndMarketplace(string pluginId, bool expected)
        {
            Assert.That(AppServerPluginIdentity.HasMarketplaceQualifier(pluginId), Is.EqualTo(expected));
        }
    }
}
