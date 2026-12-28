using System;
using System.Collections.Generic;
using MyCodex.Application.DTOs;
using MyCodex.Infrastructure.BrowserUse;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class BrowserExtensionHostProcessInspectorTests
    {
        [TestCase(BrowserExtensionBrowser.Edge, "msedge.exe")]
        [TestCase(BrowserExtensionBrowser.Chrome, "chrome.exe")]
        public void OldHostRequiresRestartUntilBrowserRelaunchesWithRegisteredPath(BrowserExtensionBrowser browser, string name)
        {
            var entries = Processes(name);
            Assert.That(BrowserExtensionHostProcessInspector.NeedsRestart(browser, @"C:\bridge\new.exe", entries), Is.True);
            entries[2].Path = @"C:\bridge\new.exe";
            Assert.That(BrowserExtensionHostProcessInspector.NeedsRestart(browser, @"C:\bridge\new.exe", entries), Is.False);
        }

        [Test]
        public void OtherBrowserDoesNotTriggerRestartAndUnreadableIdentityStaysUnknown()
        {
            var entries = Processes("chrome.exe");
            Assert.That(BrowserExtensionHostProcessInspector.NeedsRestart(BrowserExtensionBrowser.Edge, @"C:\bridge\new.exe", entries), Is.False);
            entries[2].Path = null;
            Assert.That(BrowserExtensionHostProcessInspector.NeedsRestart(BrowserExtensionBrowser.Chrome, @"C:\bridge\new.exe", entries), Is.Null);
        }

        [Test]
        public void ReusedParentPidCannotIdentifyTheBrowser()
        {
            var entries = Processes("chrome.exe");
            entries[0].Started = entries[2].Started.AddSeconds(1);
            Assert.That(BrowserExtensionHostProcessInspector.NeedsRestart(BrowserExtensionBrowser.Chrome, @"C:\bridge\new.exe", entries), Is.Null);
        }

        private static List<BrowserExtensionHostProcessInspector.Entry> Processes(string browser)
        {
            var start = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
            return new List<BrowserExtensionHostProcessInspector.Entry>
            {
                new BrowserExtensionHostProcessInspector.Entry { Id = 1, Name = browser, Started = start },
                new BrowserExtensionHostProcessInspector.Entry { Id = 2, ParentId = 1, Name = "cmd.exe", Started = start.AddSeconds(1) },
                new BrowserExtensionHostProcessInspector.Entry { Id = 3, ParentId = 2, Name = "extension-host.exe", Started = start.AddSeconds(2), Path = @"C:\bridge\old.exe" }
            };
        }
    }
}
