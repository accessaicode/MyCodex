using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.DTOs;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.Fakes;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase(true, null, 1)]
        [TestCase(true, null, 2)]
        [TestCase(true, "turn_started", 0)]
        [TestCase(true, "turn_completed", 0)]
        [TestCase(false, null, 0)]
        public void QueuedSendFailureOnlyNotifiesPhoneBeforeARealTurn(bool remote, string observedEvent, int expectedEvents)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                ImportDraftTestThread(fixture, "queued");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                var sink = new RemoteAppServerEventForwarderTests.RecordingRemoteRealtimeEventSink();
                FormTestDriver.SetField(form, "_remoteAppServerEventForwarder", new RemoteAppServerEventForwarder(id => session, sink));
                var client = new QueuedSendClient();
                var state = FormTestDriver.Invoke<TurnProgressSummaryState>(form, "EnsureThreadTurnSummaryState", session.ThreadId);
                string observedStatus = null;
                if (observedEvent != null)
                    client.BeforeFailure = () =>
                    {
                        FormTestDriver.Invoke(form, "UpdateTurnProgressSummaryState",
                            new AppServerEventArgs(observedEvent, "", session.ThreadId, "real-turn"));
                        observedStatus = state.StatusText;
                    };
                FormTestDriver.SetField(form, "_sessionThreadService", new SessionThreadService(client, new WorkspaceService(), path => null));
                var input = new[] { new AppServerUserInputItem { Type = "text", Text = "hello" } };
                if (remote)
                {
                    var settings = fixture.Config.Load();
                    settings.ActiveTurnFollowUpMode = ActiveTurnFollowUpMode.Queue;
                    FormTestDriver.SetField(form, "_appConfigSnapshot", settings);
                    FormTestDriver.Invoke(form, "MarkThreadBusy", session.ThreadId);
                    var context = new CodingRemoteActiveTurnDispatchContext
                    {
                        SessionId = session.Id, OperationId = "private-operation", InputItems = input,
                        DispatchText = "hello", PreviewText = "hello"
                    };
                    var result = FormTestDriver.Invoke<Task<CodingRemoteMessageSendResult>>(form,
                        "TryDispatchRemoteActiveTurnMessageAsync", context, CancellationToken.None).GetAwaiter().GetResult();
                    Assert.That(result.Accepted, Is.True);
                    Assert.That(result.DispatchMode, Is.EqualTo("queue"));
                    if (expectedEvents == 2)
                    {
                        _ = form.Handle;
                        sink.CancelFirst = true;
                        context.OperationId = "second-operation";
                        FormTestDriver.InvokeAndWait(form, "TryDispatchRemoteActiveTurnMessageAsync", context, CancellationToken.None);
                    }
                    FormTestDriver.Invoke(form, "ClearThreadBusy", session.ThreadId);
                }
                else
                {
                    var workspace = FormTestDriver.Invoke<WorkspaceInfo>(form, "FindWorkspaceById", session.WorkspaceId);
                    FormTestDriver.Invoke(form, "EnqueueFollowUpMessage", session, workspace, input,
                        null, null, null, null, "hello", "hello", null, null);
                }

                FormTestDriver.InvokeAndWait(form, "DispatchNextQueuedFollowUpAsync", session.ThreadId);
                if (expectedEvents == 2) PumpUntil(() => client.Calls == 2);
                Assert.That(client.Calls, Is.EqualTo(Math.Max(1, expectedEvents)));
                Assert.That(sink.Events, Has.Count.EqualTo(expectedEvents));
                if (observedEvent != null)
                {
                    Assert.That(state.TurnId, Is.EqualTo("real-turn"));
                    Assert.That(state.IsFinalized, Is.EqualTo(observedEvent == "turn_completed"));
                    Assert.That(state.StatusText, Is.EqualTo(observedStatus));
                }
                if (expectedEvents == 0) return;
                Assert.That(sink.Cancellable, Is.True);
                Assert.That(sink.Events.Select(e => e.OperationId), Is.Unique);
                Assert.That(sink.Events.All(e => e.EventType == RemoteEventTypes.CodingMessageFailed), Is.True);
                Assert.That(sink.Events.All(e => (string)e.Payload["noticeKind"] == "auth"), Is.True);
            }
        }

        private sealed class QueuedSendClient : UnsupportedAppServerThreadClient
        {
            public Action BeforeFailure;
            public int Calls;

            public override Task SendUserMessageAsync(string threadId, string workspacePath,
                IReadOnlyCollection<AppServerUserInputItem> inputItems, ApprovalMode? approvalMode,
                string modelId, string reasoningEffort, AppServerCollaborationMode collaborationMode = null, string[] additionalDirectories = null)
            {
                Calls++;
                BeforeFailure?.Invoke();
                throw new InvalidOperationException("invalid_api_key: private credential");
            }
        }
    }
}
