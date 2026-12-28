using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class InsertDialogKeyboardTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void EmptyPickerFocusesItsListAndEscapeDismissesIt(bool skills)
        {
            using (Form form = skills ? (Form)new InsertSkillForm(null) : new InsertPluginForm(null))
            {
                form.Show();
                var list = FormTestDriver.Descendants<ListView>(form).Single();
                Assert.That(list.Focused, Is.True);
                Assert.That(list.AccessibleDescription, Does.Contain("0"));
                Assert.That(FormTestDriver.Descendants<Button>(form).Single(), Is.SameAs(form.AcceptButton));
                Assert.That(((Button)form.AcceptButton).Enabled, Is.False);
                Assert.That(FormTestDriver.Invoke<bool>(list, "ProcessDialogKey", Keys.Escape), Is.True);
                Assert.That(form.IsDisposed, Is.True);
            }
        }
    }
}
