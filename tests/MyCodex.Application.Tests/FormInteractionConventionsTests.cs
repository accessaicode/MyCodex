using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class FormInteractionConventionsTests
    {
        [Test]
        public void ConfigureRefreshButton_RemovesTabStopByDefault()
        {
            var button = new System.Windows.Forms.Button
            {
                TabStop = true
            };

            FormInteractionConventions.ConfigureRefreshButton(button);

            Assert.That(button.TabStop, Is.False);
        }

        [Test]
        public void ConfigureRefreshButton_CanKeepTabStopForSpecialCases()
        {
            var button = new System.Windows.Forms.Button
            {
                TabStop = false
            };

            FormInteractionConventions.ConfigureRefreshButton(button, true);

            Assert.That(button.TabStop, Is.True);
        }
    }
}
