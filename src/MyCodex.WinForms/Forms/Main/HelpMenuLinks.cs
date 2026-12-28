using System;
using System.Windows.Forms;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class HelpMenuLinks
    {
        public MenuItem Website { get; } = new MenuItem();
        public MenuItem QqGroup { get; } = new MenuItem();

        public HelpMenuLinks(Action<string> openLink)
        {
            Website.Click += (sender, e) => openLink("https://mycodex.jtl.world/");
            QqGroup.Click += (sender, e) => openLink(
                "http://qm.qq.com/cgi-bin/qm/qr?_wv=1027&k=WiXmgd_IbdqT3_JRUIfDlWiEpfO6x4p3" +
                "&authKey=miEO%2FkjW7My4qpbAbuFYwVINIJ3Z7sKuMewbbfrWDpBPmV1fyfCybk9Qa1xf%2BfSj" +
                "&noverify=0&group_code=1065203493");
        }

        public void ApplyLocalizedText()
        {
            Website.Text = UiLocalization.Text("MainMenu.OfficialWebsite", "Visit &Website");
            QqGroup.Text = UiLocalization.Text("MainMenu.JoinOfficialQqGroup", "Join the Official &QQ Group: 1065203493");
        }
    }
}
