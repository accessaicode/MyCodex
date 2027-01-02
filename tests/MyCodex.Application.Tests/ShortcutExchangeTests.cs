using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ShortcutExchangeTests
    {
        private readonly ShortcutCatalog _catalog = new ShortcutCatalog();

        [Test]
        public void ExportOnlyIncludesSelectedLayerKeysAndRoundTripsUnboundAction()
        {
            var profiles = new ShortcutProfiles(new ShortcutSettings());
            var privateProfile = profiles.Add("personal machine");
            profiles.Select("private-host", privateProfile.Id);
            privateProfile.Keys["MainMenu.Help"] = (int)(Keys.Alt | Keys.Z);
            profiles.Overrides("private-host")["Command.Find"] = 0;
            var output = ShortcutExchange.Export(_catalog, profiles.Effective("private-host"));
            var json = Encoding.UTF8.GetString(output);
            Assert.That(json, Does.Not.Contain("private-host").And.Not.Contain(privateProfile.Name).And.Not.Contain(privateProfile.Id));
            Assert.That(ShortcutExchange.Import(_catalog, new MemoryStream(output)), Is.EquivalentTo(profiles.Effective("private-host")));
        }

        [TestCase(@"{""Version"":1,""Keys"":{""Common.OK"":0}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""MainForm.Session.Rename"":66}}")]
        [TestCase(@"{""Version"":2,""Keys"":{}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""Unknown"":0}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""Command.Find"":65}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""MainMenu.Help"":262210}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""Command.Find"":131142,""Command.Next"":131142}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""Command.Find"":262259}}")]
        [TestCase(@"{""Version"":1,""Keys"":{""Command.Find"":196607}}")]
        [TestCase("null")]
        [TestCase("bad contents")]
        public void RejectInvalidProfilesAndConflicts(string input)
        {
            Assert.Throws<InvalidDataException>(() => ShortcutExchange.Import(_catalog,
                new MemoryStream(Encoding.UTF8.GetBytes(input))));
        }

        [Test]
        public void RefusesOversizeFileBeforeParsing()
        {
            var stream = new MemoryStream(new byte[1024 * 1024]);
            Assert.Throws<InvalidDataException>(() => ShortcutExchange.Import(_catalog, stream));
            Assert.That(stream.Position, Is.Zero);
        }
    }
}
