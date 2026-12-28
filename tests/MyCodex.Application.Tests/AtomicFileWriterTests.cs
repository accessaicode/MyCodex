using System;
using System.IO;
using MyCodex.Infrastructure.Persistence;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class AtomicFileWriterTests
    {
        [Test]
        public void LongDestinationCanBeCreatedAndReplacedWithBackup()
        {
            var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "atomic-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(directory, new string('x', 239 - directory.Length));
            var backup = Path.Combine(directory, "backup");
            try
            {
                AtomicFileWriter.WriteText(path, "first");
                AtomicFileWriter.WriteText(path, "second", backup);
                Assert.That(File.ReadAllText(path), Is.EqualTo("second"));
                Assert.That(File.ReadAllText(backup), Is.EqualTo("first"));
                Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
