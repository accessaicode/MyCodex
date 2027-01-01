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
        private sealed partial class OfflineClient
        {
            public bool Steered;
            public new Task<AppServerTurnSteerResult> TrySteerTurnAsync(string threadId,
                IReadOnlyCollection<AppServerUserInputItem> inputItems, string clientUserMessageId = null)
            {
                Steered = true;
                return Task.FromResult(AppServerTurnSteerResult.AcceptedResult("new", "new"));
            }
        }

        [Test]
        public void AcceptedSteerPreservesTheRunningTurnAndItsUsage()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                _ = form.Handle;
                ImportDraftTestThread(fixture, "steer");
                fixture.Client.Connect = () => Task.CompletedTask;
                fixture.Client.ReadOptions = _ => Task.FromResult(new AppServerConfigSnapshot { ModelId = "test" });
                FormTestDriver.Field<AppConfigSnapshot>(form, "_appConfigSnapshot").ActiveTurnFollowUpMode = ActiveTurnFollowUpMode.Steer;
                var summary = FormTestDriver.Invoke<TurnProgressSummaryState>(form, "EnsureThreadTurnSummaryState", "steer");
                summary.TurnId = "new";
                summary.LastTurnTotalTokens = 94000;
                FormTestDriver.Invoke(form, "MarkThreadBusy", "steer");

                var send = typeof(MainForm).GetMethod("SendCurrentInputAsync",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(string), typeof(bool) }, null);
                var task = (Task)send.Invoke(form, new object[] { "continue", false });
                PumpUntil(() => task.IsCompleted);
                task.GetAwaiter().GetResult();
                Assert.That(fixture.Client.Steered, Is.True, "Expected to append to the current turn");
                Assert.That(summary.TurnId, Is.EqualTo("new"));
                Assert.That(summary.LastTurnTotalTokens, Is.EqualTo(94000));
            }
        }

        [Test]
        public void DetachedWindowWaitsForNewUsageEvenWhenTokenCountsAreIdentical()
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                _ = form.Handle;
                ImportDraftTestThread(fixture, "detached");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                session.ThreadTokenUsageLastTotalTokens = 5000;
                session.ThreadTokenUsageModelContextWindow = 100000;
                using (var window = new SessionWorkbenchForm(new SessionWorkbenchContext(
                    session, new WorkspaceInfo(), null, ""), new SessionWorkbenchOperations { IsWorking = _ => true }))
                {
                    FormTestDriver.Field<Dictionary<string, SessionWorkbenchForm>>(form, "_sessionWorkbenches").Add(session.Id, window);
                    Assert.That(window.Text, Does.Contain("95%"));
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", fixture.Client,
                        new AppServerEventArgs("turn_started", "", session.ThreadId, "new"));
                    Assert.That(window.Text, Does.Not.Contain("95%"));
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", fixture.Client,
                        new AppServerEventArgs("token_usage", "", session.ThreadId, "new",
                            threadTokenUsage: new AppServerThreadTokenUsageSnapshot
                            {
                                ModelContextWindow = 100000,
                                Last = new AppServerTokenUsageBreakdown { TotalTokens = 5000 }
                            }));
                    Assert.That(window.Text, Does.Contain("95%"));
                }
            }
        }

        [TestCase(null)]
        [TestCase("reasoning_summary_delta")]
        [TestCase("turn_diff_updated")]
        [TestCase("file_change_completed")]
        [TestCase("turn_completed")]
        [TestCase("turn_interrupted")]
        public void LateUsageFromInterruptedTurnCannotReplaceCurrentContextPercentage(string lateEvent)
        {
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                _ = form.Handle;
                ImportDraftTestThread(fixture, "resend");
                var session = FormTestDriver.Field<List<ChatSession>>(form, "_sessions").Single();
                FormTestDriver.SetField(form, "_currentSession", session);
                void Notify(AppServerEventArgs e) =>
                    FormTestDriver.Invoke(form, "AppServerClientOnEventReceived", fixture.Client, e);
                void Usage(string turn, long tokens) => Notify(new AppServerEventArgs("token_usage", "",
                    session.ThreadId, turn, threadTokenUsage: new AppServerThreadTokenUsageSnapshot
                    {
                        ModelContextWindow = 100000,
                        Last = new AppServerTokenUsageBreakdown { TotalTokens = tokens }
                    }));

                Notify(new AppServerEventArgs("turn_started", "", session.ThreadId, "stopped"));
                Usage("stopped", 5000);
                Assert.That(form.Text, Does.Contain("95%"));
                if (lateEvent != "turn_interrupted")
                    Notify(new AppServerEventArgs("turn_interrupted", "", session.ThreadId, "stopped"));
                Notify(new AppServerEventArgs("turn_started", "", session.ThreadId, "new"));
                Assert.That(form.Text, Does.Not.Contain("95%"));
                var summary = FormTestDriver.Invoke<TurnProgressSummaryState>(form, "EnsureThreadTurnSummaryState", session.ThreadId);
                Assert.That(summary.LastTurnTotalTokens, Is.Null);
                Assert.That(FormTestDriver.Invoke<string>(form, "GetWindowStatusText"), Does.Not.Contain("95%"));
                Assert.That(session.ThreadTokenUsageLastTotalTokens, Is.EqualTo(5000));
                Usage("new", 94000);
                Assert.That(SessionDisplayFormatter.CalculateContextRemainingPercentage(session), Is.EqualTo(6));

                if (lateEvent != null) Notify(new AppServerEventArgs(lateEvent, "old", session.ThreadId, "stopped"));
                Usage("stopped", 5000);
                Assert.That(SessionDisplayFormatter.CalculateContextRemainingPercentage(session), Is.EqualTo(6));
                Assert.That(FormTestDriver.Invoke<string>(form, "GetWindowStatusText"), Does.Contain("6%"));
                Usage("new", 96000);
                Assert.That(FormTestDriver.Invoke<string>(form, "GetWindowStatusText"), Does.Contain("4%"));

                Notify(new AppServerEventArgs("turn_completed", "", session.ThreadId, "new"));
                if (lateEvent != null) Notify(new AppServerEventArgs(lateEvent, "old", session.ThreadId, "stopped"));
                Usage("new", 97000);
                Assert.That(summary.IsFinalized, Is.True);
                Assert.That(summary.TurnId, Is.EqualTo("new"));
                Assert.That(summary.LastTurnTotalTokens, Is.EqualTo(97000));
                Assert.That(session.ThreadTokenUsageLastTotalTokens, Is.EqualTo(97000));
            }
        }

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
