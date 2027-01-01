using System.Windows.Forms;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class MainWindowShortcutTests
    {
        [TestCase(Keys.Control | Keys.E, "WorkspaceFiles")]
        [TestCase(Keys.Alt | Keys.E, "GlobalFiles")]
        [TestCase(Keys.Control | Keys.D1, "Coding")]
        [TestCase(Keys.Control | Keys.D2, "Office")]
        [TestCase(Keys.Alt | Keys.D1, "Workspaces")]
        [TestCase(Keys.Alt | Keys.NumPad1, "Workspaces")]
        [TestCase(Keys.Alt | Keys.D2, "Sessions")]
        [TestCase(Keys.Alt | Keys.NumPad2, "Sessions")]
        [TestCase(Keys.Alt | Keys.U, "Usage")]
        [TestCase(Keys.Control | Keys.Shift | Keys.A, "Insert")]
        [TestCase(Keys.Alt | Keys.A, "None")]
        [TestCase(Keys.Control | Keys.NumPad1, "None")]
        [TestCase(Keys.Control | Keys.NumPad2, "None")]
        [TestCase(Keys.Control | Keys.Tab, "None")]
        [TestCase(Keys.Control | Keys.Shift | Keys.Tab, "None")]
        public void ResolveRespectsModifiersAndLeavesNativeNavigationAlone(Keys keys, string command)
        {
            Assert.That(MainWindowShortcuts.Resolve(keys, true).ToString(), Is.EqualTo(command));
        }

        [TestCase(Keys.D1)]
        [TestCase(Keys.D2)]
        public void DisabledWindowDoesNotSwitchModes(Keys key)
        {
            Assert.That(MainWindowShortcuts.Resolve(Keys.Control | key, false), Is.EqualTo(MainWindowCommand.None));
        }
    }
}
