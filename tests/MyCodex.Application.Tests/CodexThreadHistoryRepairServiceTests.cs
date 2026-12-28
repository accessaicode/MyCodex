using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class CodexThreadHistoryRepairServiceTests
    {
        [Test]
        public async Task TryRepairInvalidEncryptedContentAsync_RemovesAllEncryptedContentFields()
        {
            var root = CreateUniqueDirectory();
            var sessionPath = Path.Combine(root, "rollout-demo.jsonl");
            var corrupted = "{\"type\":\"response_item\",\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"gAAAAABdemo==</thinking>\\n\\n我来定位焦点恢复逻辑。\",\"summary\":[],\"content\":[]}}";
            var normal = "{\"type\":\"response_item\",\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"gAAAAABnormal==\",\"summary\":[],\"content\":[]}}";
            File.WriteAllText(sessionPath, corrupted + "\n" + normal + "\n", new UTF8Encoding(false));
            var service = new CodexThreadHistoryRepairService(new[] { root });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = sessionPath });

            Assert.That(result.Repaired, Is.True);
            Assert.That(result.RepairCount, Is.EqualTo(2));
            var lines = File.ReadAllLines(sessionPath, Encoding.UTF8);
            var repairedPayload = ReadPayload(lines[0]);
            var normalPayload = ReadPayload(lines[1]);
            Assert.That(repairedPayload.ContainsKey("encrypted_content"), Is.False);
            Assert.That(repairedPayload["type"], Is.EqualTo("reasoning"));
            Assert.That(repairedPayload.ContainsKey("summary"), Is.True);
            Assert.That(normalPayload.ContainsKey("encrypted_content"), Is.False);
            Assert.That(Directory.GetFiles(root, "*.bak"), Has.Length.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task LocalRepairKeepsPaginatedUtf8OffsetsAndLineEndings(bool bom)
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-paged.jsonl");
            var first = "{\"ordinal\":0,\"type\":\"session_meta\"}\r\n";
            var second = "{\"ordinal\":1,\"payload\":{\"encrypted_content\":\"摘要🔒\",\"type\":\"reasoning\"}}\n";
            var last = "{\"ordinal\":2,\"payload\":{\"type\":\"task_complete\"}}";
            var original = first + second + last;
            File.WriteAllText(path, original, new UTF8Encoding(bom));
            var originalSize = new FileInfo(path).Length;
            var service = new CodexThreadHistoryRepairService(new[] { root });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });
            var repaired = File.ReadAllText(path, Encoding.UTF8);

            Assert.That(result.Repaired, Is.True);
            Assert.That(repaired, Does.Not.Contain("encrypted_content").And.Not.Contain("摘要"));
            Assert.That(repaired, Does.StartWith(first).And.EndWith("\n" + last));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(originalSize));
            Assert.That(ReadPayload(repaired.Split('\n')[1])["type"], Is.EqualTo("reasoning"));
        }

        [TestCase(8191)]
        [TestCase(8192)]
        [TestCase(8193)]
        public async Task LocalRepairPreservesUnrelatedBytesAcrossBufferBoundaries(int firstLineLength)
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-boundary.jsonl");
            var prefix = "{}".PadRight(firstLineLength - 2) + "\r\n" +
                "{\"payload\":{\"type\":\"reasoning\",\"data\":{\"encrypted_content\":\"keep\"}," +
                "\"text\":\"\\\"encrypted_content\\\":\\\"quoted\\\"\"";
            var removed = ", \"encrypted_content\" : \"文本🔒\\\"end\"";
            var suffix = "}}\r\n" + "{\"type\":\"session_meta\"}".PadRight(9000);
            File.WriteAllText(path, prefix + removed + suffix, new UTF8Encoding(true));

            var result = await new CodexThreadHistoryRepairService(new[] { root })
                .TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });

            var expected = "\uFEFF" + prefix + new string(' ', Encoding.UTF8.GetByteCount(removed)) + suffix;
            Assert.That(result.RepairCount, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(Encoding.UTF8.GetBytes(expected)));
        }

        [Test]
        public async Task LocalRepairLeavesInvalidUtf8Unchanged()
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-invalid.jsonl");
            var original = Encoding.UTF8.GetBytes("{\"encrypted_content\":\"x\"}\n");
            original[original.Length - 4] = 0xff;
            File.WriteAllBytes(path, original);
            var service = new CodexThreadHistoryRepairService(new[] { root });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });

            Assert.That(result.Repaired, Is.False);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        }

        [Test]
        public async Task LocalRepairKeepsCompactionsAndToolDataIntact()
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-mixed.jsonl");
            var protectedRecords =
                "{\"type\":\"response_item\",\"payload\":{\"type\":\"compaction\",\"encrypted_content\":\"summary\"}}\n" +
                "{\"type\":\"compacted\",\"payload\":{\"replacement_history\":[{\"type\":\"compaction\",\"encrypted_content\":\"older\"}]}}\r\n" +
                "{\"type\":\"response_item\",\"payload\":{\"type\":\"function_call_output\",\"output\":{\"encrypted_content\":\"data\"}}}\n";
            var reasoning = "{\"type\":\"response_item\",\"payload\":{\"type\":\"reasoning\",\"encryptedContent\":\"旧内容\"}}";
            File.WriteAllText(path, protectedRecords + reasoning, new UTF8Encoding(false));

            var result = await new CodexThreadHistoryRepairService(new[] { root })
                .TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });

            Assert.That(result.RepairCount, Is.EqualTo(1));
            Assert.That(File.ReadAllText(path), Does.StartWith(protectedRecords).And.Not.Contain("旧内容"));
            Assert.That(File.ReadAllText(Directory.GetFiles(root, "*.bak")[0]), Is.EqualTo(protectedRecords + reasoning));
        }

        [Test]
        public async Task LocalRepairRejectsNonObjectRecordsBeforeReplacingTheFile()
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-nonobject.jsonl");
            var original = "{\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"old\"}}\nnull\n";
            File.WriteAllText(path, original);

            var result = await new CodexThreadHistoryRepairService(new[] { root })
                .TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });

            Assert.That(result.Repaired, Is.False);
            Assert.That(File.ReadAllText(path), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
            Assert.That(Directory.GetFiles(root, "*.bak"), Is.Empty);
        }

        [Test]
        public async Task LocalRepairPreventsAppendsUntilTheReplacementIsComplete()
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-active.jsonl");
            var original = "{\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"old\"}}\n";
            File.WriteAllText(path, original);
            var service = new CodexThreadHistoryRepairService(new[] { root }, (source, destination, backup) =>
            {
                Assert.Throws<IOException>(() => File.AppendAllText(destination, "{\"type\":\"event_msg\"}\n"));
                File.Replace(source, destination, backup);
            });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });

            Assert.That(result.Repaired, Is.True);
            File.AppendAllText(path, "{\"type\":\"event_msg\"}\n");
            Assert.That(File.ReadAllText(path), Does.Contain("event_msg"));
        }

        [Test]
        public async Task LocalRepairSkipsBusyFileWithoutThrowing()
        {
            var root = CreateUniqueDirectory();
            var path = Path.Combine(root, "rollout-busy.jsonl");
            var original = "{\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"old\"}}\n";
            File.WriteAllText(path, original);
            using (File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                var result = await new CodexThreadHistoryRepairService(new[] { root })
                    .TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = path });
                Assert.That(result.Repaired, Is.False);
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }

        [Test]
        public async Task TryRepairInvalidEncryptedContentAsync_LeavesUnsupportedPathUnchanged()
        {
            var root = CreateUniqueDirectory();
            var sessionPath = Path.Combine(root, "rollout-demo.jsonl");
            var original = "{\"type\":\"response_item\",\"payload\":{\"type\":\"reasoning\",\"encrypted_content\":\"gAAAAABdemo==</thinking>\\n\\n我来定位焦点恢复逻辑。\"}}";
            File.WriteAllText(sessionPath, original + "\n", new UTF8Encoding(false));
            var service = new CodexThreadHistoryRepairService(new[] { Path.Combine(root, "other") });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = sessionPath });

            Assert.That(result.Repaired, Is.False);
            Assert.That(File.ReadAllText(sessionPath, Encoding.UTF8), Is.EqualTo(original + "\n"));
        }

        [Test]
        public async Task TryRepairInvalidEncryptedContentAsync_RepairsProfileSessionRoot()
        {
            var root = CreateUniqueDirectory();
            var profileSessionsRoot = Path.Combine(root, "profiles", "work", ".codex", "sessions");
            Directory.CreateDirectory(profileSessionsRoot);
            var sessionPath = Path.Combine(profileSessionsRoot, "rollout-profile.jsonl");
            File.WriteAllText(
                sessionPath,
                "{\"type\":\"response_item\",\"payload\":{\"encrypted_content\":\"encrypted\",\"content\":[]}}\n",
                new UTF8Encoding(false));
            var service = new CodexThreadHistoryRepairService(new[] { profileSessionsRoot });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = sessionPath });

            Assert.That(result.Repaired, Is.True);
            Assert.That(File.ReadAllText(sessionPath, Encoding.UTF8), Does.Not.Contain("encrypted_content"));
        }

        [Test]
        public async Task TryRepairInvalidEncryptedContentAsync_PreservesOriginalWhenReplaceFails()
        {
            var root = CreateUniqueDirectory();
            var sessionPath = Path.Combine(root, "rollout-demo.jsonl");
            var original = "{\"type\":\"response_item\",\"payload\":{\"encrypted_content\":\"encrypted\",\"content\":[]}}\n";
            File.WriteAllText(sessionPath, original, new UTF8Encoding(false));
            var service = new CodexThreadHistoryRepairService(
                new[] { root },
                (source, destination, backup) => { throw new IOException("injected replace failure"); });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = sessionPath });

            Assert.That(result.Repaired, Is.False);
            Assert.That(File.ReadAllText(sessionPath, Encoding.UTF8), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }

        [Test]
        public async Task TryRepairInvalidEncryptedContentAsync_PreservesOriginalWhenRepairedJsonLinesAreInvalid()
        {
            var root = CreateUniqueDirectory();
            var sessionPath = Path.Combine(root, "rollout-demo.jsonl");
            var original = "{\"type\":\"response_item\",\"payload\":{\"encrypted_content\":\"encrypted\"}\n";
            File.WriteAllText(sessionPath, original, new UTF8Encoding(false));
            var service = new CodexThreadHistoryRepairService(new[] { root });

            var result = await service.TryRepairInvalidEncryptedContentAsync(new ChatSession { SessionPath = sessionPath });

            Assert.That(result.Repaired, Is.False);
            Assert.That(File.ReadAllText(sessionPath, Encoding.UTF8), Is.EqualTo(original));
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }

        private static Dictionary<string, object> ReadPayload(string line)
        {
            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(line) as Dictionary<string, object>;
            Assert.That(root, Is.Not.Null);
            return root["payload"] as Dictionary<string, object>;
        }

        private static string CreateUniqueDirectory()
        {
            var root = Path.Combine(
                TestContext.CurrentContext.WorkDirectory,
                "thread-history-repair-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }
    }
}
