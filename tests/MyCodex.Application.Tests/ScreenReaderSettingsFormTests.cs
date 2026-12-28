using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Enums;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class ScreenReaderSettingsFormTests
    {
        [Test]
        public void ProviderList_OnlyOffersTheWebApiForBaoYi()
        {
            using (var form = new ScreenReaderSettingsForm(ScreenReaderProviderKind.Auto, false, null))
            {
                var list = FormTestDriver.Field<ComboBox>(form, "_providerComboBox");
                var providers = new[]
                {
                    ScreenReaderProviderKind.Auto, ScreenReaderProviderKind.BaoYiWebApi,
                    ScreenReaderProviderKind.Zdsr, ScreenReaderProviderKind.Nvda
                };
                Assert.That(list.Items.Count, Is.EqualTo(providers.Length));
                for (var index = 0; index < providers.Length; index++)
                {
                    list.SelectedIndex = index;
                    form.ApplySelection();
                    Assert.That(form.SelectedProvider, Is.EqualTo(providers[index]));
                }
            }
        }

        [SetUICulture("zh-CN")]
        [TestCase(1)]
        [TestCase(4)]
        [TestCase(5)]
        public void BaoYiWebApi_PreservesChannelSettingsIncludingLegacySelections(int provider)
        {
            using (var form = new ScreenReaderSettingsForm((ScreenReaderProviderKind)provider, true, "  Web Channel  "))
            {
                var list = FormTestDriver.Field<ComboBox>(form, "_providerComboBox");
                Assert.That(list.SelectedItem.ToString(), Is.EqualTo("保益悦听"));
                Assert.That(FormTestDriver.Field<TextBox>(form, "_descriptionTextBox").Text, Does.Contain("127.0.0.1:26609"));
                var channelNameTextBox = FormTestDriver.Field<TextBox>(form, "_independentChannelNameTextBox");
                var manualBrowseCheckBox = FormTestDriver.Field<CheckBox>(form, "_manualBrowseMainChannelCheckBox");

                Assert.That(channelNameTextBox.Enabled, Is.True);
                Assert.That(manualBrowseCheckBox.Enabled, Is.True);

                FormTestDriver.ClickOk(form);

                Assert.That(form.SelectedProvider, Is.EqualTo(ScreenReaderProviderKind.BaoYiWebApi));
                Assert.That(form.ManualBrowseUseReaderMainChannel, Is.True);
                Assert.That(form.ScreenReaderIndependentChannelName, Is.EqualTo("Web Channel"));
            }
        }

        [Test]
        public void Zdsr_AllowsIndependentChannelAndManualBrowseMainChannel()
        {
            using (var form = new ScreenReaderSettingsForm(
                ScreenReaderProviderKind.Zdsr,
                true,
                "  Zdsr Channel  "))
            {
                var channelNameTextBox = FormTestDriver.Field<TextBox>(form, "_independentChannelNameTextBox");
                var manualBrowseCheckBox = FormTestDriver.Field<CheckBox>(form, "_manualBrowseMainChannelCheckBox");

                Assert.That(channelNameTextBox.Enabled, Is.True);
                Assert.That(manualBrowseCheckBox.Enabled, Is.True);

                FormTestDriver.ClickOk(form);

                Assert.That(form.SelectedProvider, Is.EqualTo(ScreenReaderProviderKind.Zdsr));
                Assert.That(form.ManualBrowseUseReaderMainChannel, Is.True);
                Assert.That(form.ScreenReaderIndependentChannelName, Is.EqualTo("Zdsr Channel"));
            }
        }
    }
}
