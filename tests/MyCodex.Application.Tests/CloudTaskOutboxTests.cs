using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class CloudTaskOutboxTests
    {
        [Test]
        public void CompletedNotice_CarriesConversationTitleAndReply()
        {
            var notice = CloudTaskOutbox.Select(new RemoteRelayEvent
            {
                EventType = RemoteEventTypes.CodingMessageCompleted,
                OperationId = "turn-a",
                Payload = new Dictionary<string, object> { { "sessionId", "session-a" } },
                NoticeTitle = "  修复登录  ",
                NoticeText = "已修复，登录恢复正常。"
            });

            Assert.That(notice.kind, Is.EqualTo("completed"));
            Assert.That(notice.title, Is.EqualTo("修复登录"));
            Assert.That(notice.text, Is.EqualTo("已修复，登录恢复正常。"));
        }

        [Test]
        public void ApprovalNotice_DescribesTheRequest()
        {
            var notice = CloudTaskOutbox.Select(new RemoteRelayEvent
            {
                EventType = RemoteEventTypes.ApprovalRequested,
                RequestId = "request-a",
                NoticeTitle = "修复登录",
                Payload = new Dictionary<string, object>
                {
                    { "sessionId", "session-a" }, { "title", "需要批准命令" },
                    { "questionText", "允许运行以下命令吗？" }, { "summaryText", "npm test" }, { "detailsText", "npm test" }
                }
            });

            Assert.That(notice.kind, Is.EqualTo("approval"));
            Assert.That(notice.title, Is.EqualTo("修复登录"));
            Assert.That(notice.text, Is.EqualTo("需要批准命令\n允许运行以下命令吗？\nnpm test"));
        }

        [Test]
        public void ToolInputNotice_NamesTheFirstQuestion()
        {
            var notice = CloudTaskOutbox.Select(new RemoteRelayEvent
            {
                EventType = RemoteEventTypes.ToolInputRequested,
                RequestId = "request-b",
                Payload = new Dictionary<string, object>
                {
                    { "sessionId", "session-a" }, { "title", "Plan Mode" }, { "headerText", "The tool needs additional input before it can continue." },
                    { "questions", new List<Dictionary<string, object>> { new Dictionary<string, object> { { "header", "范围" }, { "question", "要同时修改测试吗？" } } } }
                }
            });

            Assert.That(notice.text, Is.EqualTo("Plan Mode\nThe tool needs additional input before it can continue.\n要同时修改测试吗？"));
        }

        [Test]
        public void NoticeWithoutText_LeavesTheFieldsEmpty()
        {
            var notice = CloudTaskOutbox.Select(new RemoteRelayEvent
            {
                EventType = RemoteEventTypes.CodingMessageCompleted,
                OperationId = "turn-a",
                Payload = new Dictionary<string, object> { { "sessionId", "session-a" } }
            });

            Assert.That(notice.title, Is.Null);
            Assert.That(notice.text, Is.Null);
        }

        [Test]
        public void Clip_ShortensLongTextWithoutSplittingASurrogatePair()
        {
            Assert.That(CloudTaskOutbox.Clip("  abc  ", 10), Is.EqualTo("abc"));
            Assert.That(CloudTaskOutbox.Clip(new string('字', 20), 10), Is.EqualTo(new string('字', 9) + "…"));
            var emoji = new string('a', 8) + "😀😀";
            var clipped = CloudTaskOutbox.Clip(emoji, 10);
            Assert.That(clipped.Length, Is.LessThanOrEqualTo(10));
            Assert.That(char.IsHighSurrogate(clipped[clipped.Length - 2]), Is.False);
        }

        [TestCase("", null)]
        [TestCase(",\"text\":\"older preview\"", "older preview")]
        [TestCase(",\"protectedPreview\":\"AA==\"", null)]
        public async Task Drain_DeliversOlderNoticesAndToleratesUnreadablePreviews(string preview, string expectedText)
        {
            var directory = Path.Combine(Path.GetTempPath(), "MyCodex-Outbox-" + Guid.NewGuid().ToString("N"));
            var account = Guid.NewGuid().ToString("D");
            var pending = Path.Combine(directory, "cloud-v2-events", account);
            var id = Guid.NewGuid().ToString("D");
            Directory.CreateDirectory(pending);
            try
            {
                var path = Path.Combine(pending, id + ".json");
                File.WriteAllText(path, "{\"eventId\":\"" + id + "\",\"sessionId\":\"session-a\",\"kind\":\"completed\"" + preview + "}");
                CloudTaskOutbox.Notice delivered = null;
                await new CloudTaskOutbox(directory).DrainAsync(account, notice =>
                {
                    delivered = notice;
                    return Task.CompletedTask;
                }, CancellationToken.None);
                Assert.That(delivered.eventId, Is.EqualTo(id));
                Assert.That(delivered.text, Is.EqualTo(expectedText));
                Assert.That(File.Exists(path), Is.False);
            }
            finally { Directory.Delete(directory, true); }
        }

        [Test]
        public async Task Enqueue_WakesTheReporterAtOnce()
        {
            var directory = Path.Combine(Path.GetTempPath(), "MyCodex-Outbox-" + Guid.NewGuid().ToString("N"));
            try
            {
                var outbox = new CloudTaskOutbox(directory);
                var waiting = outbox.WaitForNoticeAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
                var notice = CloudTaskOutbox.Select(new RemoteRelayEvent
                {
                    EventType = RemoteEventTypes.CodingMessageCompleted,
                    OperationId = "turn-a",
                    Payload = new Dictionary<string, object> { { "sessionId", "session-a" } }
                });
                outbox.Enqueue(Guid.NewGuid().ToString("D"), notice);

                var finished = await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(5)));
                Assert.That(finished, Is.SameAs(waiting), "The reporter does not wait for its next poll");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
