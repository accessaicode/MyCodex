using System;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class HelpMenuLinks
    {
        public MenuItem Website { get; } = new MenuItem();

        public HelpMenuLinks(Action<string> openLink)
        {
            Website.Click += (sender, e) => openLink("https://mycodex.jtl.world/");
        }

        public void ApplyLocalizedText()
        {
            Website.Text = UiLocalization.Text("MainMenu.OfficialWebsite", "Visit &Website");
        }
    }
}
