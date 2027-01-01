using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.AppServer;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class AppServerClientMessageTests
    {
        [Test]
        public async Task FirstSendAfterResumeDoesNotWaitForAnUnresponsiveSkillList()
        {
            var client = CreateClient();
            using (var stream = new MemoryStream())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
            {
                FormTestDriver.SetField(client, "_isConnected", true);
                FormTestDriver.SetField(client, "_process", Process.GetCurrentProcess());
                FormTestDriver.SetField(client, "_inputWriter", writer);
                var send = client.SendUserMessageAsync("thread-1", TestContext.CurrentContext.WorkDirectory,
                    new[] { new AppServerUserInputItem { Type = "text", Text = "hello" } }, null, null, null);
                await CompleteResumeProviderReadAsync(client, stream, 1);
                var resume = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 2));
                Assert.That(resume["method"], Is.EqualTo("thread/resume"));
                CompleteRequest(client, resume["id"].ToString(), new Dictionary<string, object>
                {
                    { "thread", new Dictionary<string, object> { { "id", "thread-1" } } }
                });
                var skills = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 3));
                Assert.That(skills["method"], Is.EqualTo("skills/list"));
                var afterSkills = stream.Length;
                FormTestDriver.Invoke(client, "HandleNotification", new Dictionary<string, object>
                {
                    { "method", "thread/goal/cleared" },
                    { "params", new Dictionary<string, object> { { "threadId", "thread-1" } } }
                });

                // Deliver the late skill response while turn/start is still awaiting acknowledgement.
                var dispatched = SpinWait.SpinUntil(() => stream.Length > afterSkills, 5000);
                CompleteRequest(client, skills["id"].ToString(), new Dictionary<string, object>());
                var turn = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 4));
                Assert.That(turn["method"], Is.EqualTo("turn/start"));
                Assert.That(send.IsCompleted, Is.False);
                CompleteRequest(client, turn["id"].ToString(), new Dictionary<string, object>
                {
                    { "turn", new Dictionary<string, object> { { "id", "turn-1" } } }
                });
                await send;
                Assert.That(dispatched, Is.True, "No turn/start until skills/list replied.");
                Assert.That(Encoding.UTF8.GetString(stream.ToArray()).Split(new[] { "turn/start" }, StringSplitOptions.None), Has.Length.EqualTo(2));
            }
        }

        [TestCase(@"E:\work\project")]
        [TestCase("/home/test/wsl-project")]
        [TestCase("/Users/test/mac-project")]
        [TestCase("/srv/unix-project")]
        public async Task ColdResumeUsesCurrentWorkspaceProviderWithoutRewritingHistory(string workspace)
        {
            using (var client = CreateClient())
            using (var stream = new MemoryStream())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
            {
                FormTestDriver.SetField(client, "_inputWriter", writer);
                var parameters = new Dictionary<string, object>
                {
                    { "threadId", "original-thread" }, { "cwd", workspace },
                    { "excludeTurns", true }, { "approvalPolicy", "never" },
                    { "config", new Dictionary<string, object> { { "model_reasoning_effort", "high" } } }
                };
                var operation = InvokeBrowserUseRequest(client, "thread/resume", parameters, CancellationToken.None);
                var read = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 1));
                Assert.That(read["method"], Is.EqualTo("config/read"));
                Assert.That(AppServerJsonValueReader.GetDictionary(read, "params")["cwd"], Is.EqualTo(workspace));
                Assert.That(RuntimeOperationGate.Shared.TryEnterTransition(), Is.Null);
                CompleteRequest(client, Convert.ToString(read["id"], CultureInfo.InvariantCulture),
                    new Dictionary<string, object> { { "config", new Dictionary<string, object> { { "model_provider", "current-provider" } } } });
                var resume = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 2));
                Assert.That(resume["method"], Is.EqualTo("thread/resume"));
                var sent = AppServerJsonValueReader.GetDictionary(resume, "params");
                Assert.That(sent["modelProvider"], Is.EqualTo("current-provider"));
                Assert.That(sent["threadId"], Is.EqualTo("original-thread"));
                Assert.That(sent["excludeTurns"], Is.True);
                Assert.That(sent["approvalPolicy"], Is.EqualTo("never"));
                Assert.That(AppServerJsonValueReader.GetDictionary(sent, "config")["model_reasoning_effort"], Is.EqualTo("high"));
                Assert.That(parameters.ContainsKey("modelProvider"), Is.False);
                CompleteRequest(client, Convert.ToString(resume["id"], CultureInfo.InvariantCulture),
                    new Dictionary<string, object> { { "thread", new Dictionary<string, object> { { "id", "original-thread" } } } });
                await operation;
                FormTestDriver.SetField(client, "_inputWriter", null);
            }
        }

        private static async Task CompleteResumeProviderReadAsync(AppServerClient client, MemoryStream stream, int lineCount)
        {
            var read = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, lineCount));
            Assert.That(read["method"], Is.EqualTo("config/read"));
            CompleteRequest(client, Convert.ToString(read["id"], CultureInfo.InvariantCulture),
                new Dictionary<string, object> { { "config", new Dictionary<string, object> { { "model_provider", "current-provider" } } } });
        }

        [Test]
        public async Task ResumeDoesNotSendOldConfigurationToANewConnectionEpoch()
        {
            using (var client = CreateClient())
            using (var stream = new MemoryStream())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true))
            {
                FormTestDriver.SetField(client, "_inputWriter", writer);
                var operation = InvokeBrowserUseRequest(client, "thread/resume", new Dictionary<string, object>
                {
                    { "threadId", "original" }, { "cwd", "/work" }
                }, CancellationToken.None);
                var read = ReadLastWrittenMessage(await WaitForWrittenLineCountAsync(stream, 1));
                FormTestDriver.SetField(client, "_connectionEpoch", FormTestDriver.Field<long>(client, "_connectionEpoch") + 1);
                CompleteRequest(client, Convert.ToString(read["id"], CultureInfo.InvariantCulture),
                    new Dictionary<string, object> { { "config", new Dictionary<string, object> { { "model_provider", "old-runtime" } } } });
                var failure = Assert.ThrowsAsync<InvalidOperationException>(async () => await operation);
                Assert.That(failure.InnerException, Is.TypeOf<AppServerTransportWriteException>());
                Assert.That(Encoding.UTF8.GetString(stream.ToArray()), Does.Not.Contain("thread/resume"));
                FormTestDriver.SetField(client, "_inputWriter", null);
            }
        }
    }
}
