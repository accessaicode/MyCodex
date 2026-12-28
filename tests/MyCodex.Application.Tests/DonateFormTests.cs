using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public sealed class DonateFormTests
    {
        [Test]
        public void DonateForm_QrCodeParticipatesInTabOrder()
        {
            using (var form = new DonateForm())
            {
                form.Show();
                System.Windows.Forms.Application.DoEvents();

                var infoTextBox = FormTestDriver.Single<TextBox>(form);
                var qrPictureBox = FormTestDriver.Single<PictureBox>(form);
                Assert.That(FormTestDriver.Descendants<Button>(form), Is.Empty);

                Assert.That(infoTextBox.TabStop, Is.True);
                Assert.That(infoTextBox.TabIndex, Is.EqualTo(0));
                Assert.That(qrPictureBox.TabStop, Is.True);
                Assert.That(qrPictureBox.TabIndex, Is.EqualTo(1));
                Assert.That(qrPictureBox.AccessibleRole, Is.EqualTo(AccessibleRole.Graphic));

                infoTextBox.Focus();
                System.Windows.Forms.Application.DoEvents();

                var moved = form.SelectNextControl(infoTextBox, true, true, true, true);
                System.Windows.Forms.Application.DoEvents();

                Assert.That(moved, Is.True);
                Assert.That(qrPictureBox.Focused, Is.True);
            }
        }

        [TestCase(false, Keys.Enter)]
        [TestCase(true, Keys.Enter)]
        [TestCase(false, Keys.Escape)]
        [TestCase(true, Keys.Escape)]
        public void DescriptionAndQrCodeSupportKeyboardDismissal(bool onPicture, Keys key)
        {
            using (var form = new DonateForm())
            {
                form.Show();
                Control control = onPicture ? (Control)FormTestDriver.Single<PictureBox>(form) : FormTestDriver.Single<TextBox>(form);
                control.Focus();
                Assert.That(FormTestDriver.PreprocessPlainKey(control, key), Is.EqualTo(PreProcessControlState.MessageProcessed));
                Assert.That(form.IsDisposed, Is.True);
            }
        }
    }
}
