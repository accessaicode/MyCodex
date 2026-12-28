using MyCodex.Application.DTOs;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class MainFormCommandStatusTests
    {
        [Test]
        public void CommandCompleted_CompactsShellCommandAndPreservesCompletionDetails()
        {
            const string command = "\"C:\\Windows\\System32\\cmd.exe\" /d /s /c \"git status\"";
            var status = new AppServerEventArgs("command_completed", "Completed: " + command + ", exit code: 0",
                commandText: command, workingDirectory: @"E:\MyCodex");

            Assert.That(MainFormStatusPresenter.GetEventStatusText(AppServerEventRoute.CommandCompleted, status),
                Is.EqualTo("Completed: git status, exit code: 0"));
        }

        [Test]
        public void OtherStatus_PreservesOriginalText()
        {
            var status = new AppServerEventArgs("status", "Browser ready", commandText: "unused");

            Assert.That(MainFormStatusPresenter.GetEventStatusText(AppServerEventRoute.Default, status),
                Is.EqualTo(status.Content));
        }
    }
}
