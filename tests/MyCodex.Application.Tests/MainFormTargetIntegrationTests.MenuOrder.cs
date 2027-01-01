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
        [SetUICulture("zh-CN")]
        public void HelpMenu_OpensWebsiteAndOfficialQqInvitationOnlyOnClick()
        {
            var opened = new List<string>();
            var links = new HelpMenuLinks(url => ExternalUrlLauncher.OpenMessageLink(url, opened.Add, message => Assert.Fail(message)));
            using (links.Website)
            using (links.QqGroup)
            {
                links.ApplyLocalizedText();
                Assert.That(links.QqGroup.Text, Is.EqualTo("加入官方QQ群：1065203493(&Q)"));
                Assert.That(opened, Is.Empty);
                links.Website.PerformClick();
                links.QqGroup.PerformClick();
                Assert.That(opened, Has.Count.EqualTo(2));
                Assert.That(opened[0], Is.EqualTo("https://mycodex.jtl.world/"));
                Assert.That(opened[1], Does.StartWith("http://qm.qq.com/cgi-bin/qm/qr?_wv=1027&k=")
                    .And.Contain("&authKey=").And.EndWith("&noverify=0&group_code=1065203493"));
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
                var settings = FormTestDriver.Field<MenuItem>(form, "_settingsMenuItem").MenuItems.Cast<MenuItem>().ToList();
                if (withTargetContext)
                {
                    Assert.That(settings[3].Name, Is.EqualTo("Shortcuts.Manager"));
                    settings.RemoveAt(3);
                }
                Assert.That(settings, Is.EqualTo(new[]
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
                Assert.That(help[2], Is.SameAs(links.QqGroup));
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
