using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void HelpMenu_OpensOfficialWebsiteOnClick()
        {
            var opened = new List<string>();
            var links = new HelpMenuLinks(opened.Add);
            using (links.Website)
            {
                links.ApplyLocalizedText();
                Assert.That(opened, Is.Empty);
                links.Website.PerformClick();
                Assert.That(opened, Is.EqualTo(new[] { "https://mycodex.jtl.world/" }));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SettingsMenu_PreservesTopLevelAndNestedOrder(bool withTargetContext)
        {
            using (var fixture = new TargetFormFixture(withTargetContext))
            {
                var form = fixture.Form;
                Assert.That(form.Menu.MenuItems.Cast<MenuItem>(), Is.EqualTo(new[]
                {
                    FormTestDriver.Field<MenuItem>(form, "_fileMenuItem"), FormTestDriver.Field<MenuItem>(form, "_settingsMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_gitMenuItem"), FormTestDriver.Field<MenuItem>(form, "_accountMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_helpMenuItem")
                }));
                Assert.That(FormTestDriver.Field<MenuItem>(form, "_settingsMenuItem").MenuItems.Cast<MenuItem>(), Is.EqualTo(new[]
                {
                    FormTestDriver.Field<MenuItem>(form, "_defaultModelMenuItem"), FormTestDriver.Field<MenuItem>(form, "_defaultPermissionMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_optionsMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, withTargetContext ? "_targetsMenuItem" : "_appServerRuntimeSettingsMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_extensionsMenuItem")
                }));
                Assert.That(FormTestDriver.Field<MenuItem>(form, "_accountMenuItem").MenuItems.Cast<MenuItem>(), Is.EqualTo(new[]
                {
                    FormTestDriver.Field<MenuItem>(form, "_cloudAccountMenuItem"), FormTestDriver.Field<MenuItem>(form, "_deviceConnectionsMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_userCenterMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_authenticationCenterMenuItem")
                }));
                Assert.That(FormTestDriver.Field<MenuItem>(form, "_extensionsMenuItem").MenuItems.Cast<MenuItem>(), Is.EqualTo(new[]
                {
                    FormTestDriver.Field<MenuItem>(form, "_pluginManagementMenuItem"), FormTestDriver.Field<MenuItem>(form, "_skillsManagementMenuItem"),
                    FormTestDriver.Field<MenuItem>(form, "_mcpManagementMenuItem"), FormTestDriver.Field<MenuItem>(form, "_hooksManagementMenuItem")
                }));
                var help = FormTestDriver.Field<MenuItem>(form, "_helpMenuItem").MenuItems;
                var links = FormTestDriver.Field<HelpMenuLinks>(form, "_helpLinks");
                Assert.That(help[1], Is.SameAs(links.Website));
                if (withTargetContext)
                {
                    var items = FormTestDriver.Field<MenuItem>(form, "_targetsMenuItem").MenuItems;
                    Assert.That(items.Count, Is.EqualTo(3));
                    Assert.That(items[1].Text, Is.EqualTo("-"));
                    Assert.That(items[2], Is.SameAs(FormTestDriver.Field<MenuItem>(form, "_appServerRuntimeSettingsMenuItem")));
                }
            }
        }
    }
}
