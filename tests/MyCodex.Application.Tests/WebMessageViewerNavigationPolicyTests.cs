using System.Reflection;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class WebMessageViewerNavigationPolicyTests
    {
        [Test]
        public void ShouldAllowNavigation_AllowsInitialDataDocumentAndBlocksLaterDataNavigation()
        {
            Assert.That(ShouldAllowNavigation("data:text/html;charset=utf-8,%3Cmain%3Econtent%3C/main%3E", true), Is.True);
            Assert.That(ShouldAllowNavigation("data:text/html;charset=utf-8,%3Cmain%3Econtent%3C/main%3E", false), Is.False);
        }

        [Test]
        public void ShouldAllowNavigation_AllowsAboutBlankButDoesNotAllowExternalLinksInsideWebView()
        {
            Assert.That(ShouldAllowNavigation("about:blank", false), Is.True);
            Assert.That(ShouldAllowNavigation("https://example.com/docs", false), Is.False);
        }

        [TestCase("about:blank", 0, "./first.txt")]
        [TestCase("about:blank#md-标题", 1, "file:///E:/two.apk")]
        [TestCase("about:blank", null, null)]
        [TestCase("about:blank", -1, null)]
        [TestCase("about:blank", 2, null)]
        [TestCase("about:blank.other", 0, null)]
        [TestCase("https://example.org", 0, null)]
        [TestCase("file:///E:/two.apk", 1, null)]
        public void FileLinksRequireTheViewerDocumentAndAnExistingIndex(string source, int? index, string expected)
        {
            var files = new[] { "./first.txt", "file:///E:/two.apk" };
            Assert.That(WebMessageViewerForm.ResolveFileLink(source, index, files), Is.EqualTo(expected));
        }

        private static bool ShouldAllowNavigation(string uri, bool isLoadingLocalDocument)
        {
            var type = typeof(MyCodex.WinForms.Forms.WebMessageViewerForm);
            var method = type.GetMethod("ShouldAllowNavigation", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "ShouldAllowNavigation should exist.");
            return (bool)method.Invoke(null, new object[] { uri, isLoadingLocalDocument });
        }
    }
}
