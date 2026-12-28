using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using MyCodex.Shared.Helpers;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class JsonValueReaderTests
    {
        [TestCase(7, 7)]
        [TestCase(3.0, 3)]
        [TestCase("12", 12)]
        [TestCase("abc", -1)]
        [TestCase(true, 1)]
        [TestCase(1e20, -1)]
        public void GetInt32OrDefault_ConvertsNumbersAndFallsBack(object value, int expected)
        {
            var source = new Dictionary<string, object> { { "n", value } };

            Assert.That(JsonValueReader.GetInt32OrDefault(source, "n", -1), Is.EqualTo(expected));
        }

        [Test]
        public void GetInt32OrDefault_ReturnsDefaultForMissingKeyOrNullSource()
        {
            Assert.That(JsonValueReader.GetInt32OrDefault(new Dictionary<string, object>(), "n", 50), Is.EqualTo(50));
            Assert.That(JsonValueReader.GetInt32OrDefault(null, "n", 50), Is.EqualTo(50));
        }

        [Test]
        public void GetInvariantString_FormatsNumbersTheSameInEveryCulture()
        {
            var original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var source = new Dictionary<string, object> { { "n", 1.5 } };

                Assert.That(JsonValueReader.GetInvariantString(source, "n"), Is.EqualTo("1.5"));
                Assert.That(JsonValueReader.GetInvariantString(source, "missing"), Is.Null);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }
    }
}
