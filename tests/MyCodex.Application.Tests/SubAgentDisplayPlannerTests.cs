using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Localization;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class SubAgentDisplayPlannerTests
    {
        [Test]
        public void BuildStatus_ShowsOneStatusWithLiveThreadStateFirst()
        {
            var waiting = new AppServerThreadStatus { Type = "active", ActiveFlags = new[] { "waitingOnApproval" } };
            Assert.That(SubAgentDisplayPlanner.BuildStatus(waiting, "completed"), Is.EqualTo(Text("Approval", "Waiting for approval")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("active"), "completed"), Is.EqualTo(Text("Running", "Running")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("systemError"), "completed"), Is.EqualTo(Text("Error", "Error")));
        }

        [Test]
        public void BuildStatus_UsesTheReportedStateUnlessItIsAStaleRunning()
        {
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("idle"), "completed"), Is.EqualTo(Text("Completed", "Reported complete")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("idle"), "notFound"), Is.EqualTo(Text("NotFound", "Agent not found")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("idle"), "running"), Is.EqualTo(Text("Idle", "Idle")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(null, "running"), Is.EqualTo(Text("Running", "Running")));
            Assert.That(SubAgentDisplayPlanner.BuildStatus(Status("notLoaded"), null), Is.EqualTo(Text("Unloaded", "Not loaded")));
        }

        [Test]
        public void BuildRequesterName_NamesOnlySubagents()
        {
            var agent = new ChatSession { ThreadId = "child", IsSubAgent = true, SubAgentNickname = "Darwin", SubAgentRole = "explorer" };
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(agent, null), Is.EqualTo(string.Format(
                UiLocalization.Text("SubAgentWorkbenchForm.NameWithRole.Template", "{0} ({1})"), "Darwin", "explorer")));
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(null,
                new AppServerThreadSummary { ThreadId = "child", ParentThreadId = "parent", AgentNickname = "Hume" }), Is.EqualTo("Hume"),
                "An agent not yet listed is still named from its thread summary.");
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(new ChatSession { ThreadId = "main" }, null), Is.Null);
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(null, null), Is.Null);
            var known = new System.Collections.Generic.Dictionary<string, AppServerThreadSummary>
            {
                { "child", new AppServerThreadSummary { ThreadId = "child", ParentThreadId = "parent", AgentNickname = "Hume" } }
            };
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(null, known, "child"), Is.EqualTo("Hume"));
            Assert.That(SubAgentDisplayPlanner.BuildRequesterName(null, known, null), Is.Null);
        }

        [Test]
        public void WithRequester_PrefixesOnlySubagentRequests()
        {
            Assert.That(SubAgentDisplayPlanner.WithRequester(null, "Run tests?"), Is.EqualTo("Run tests?"));
            Assert.That(SubAgentDisplayPlanner.WithRequester("Darwin", "Run tests?"), Is.EqualTo(string.Format(
                UiLocalization.Text("SubAgentWorkbenchForm.Requester.Template", "{0} asks: {1}"),
                SubAgentDisplayPlanner.BuildRequesterLabel("Darwin"), "Run tests?")));
        }

        [Test]
        public void AsyncInputSource_NamesTheSubagentInsteadOfItsSessionTitle()
        {
            var session = new ChatSession { ThreadId = "child", Title = "Imported child session" };
            var workspace = new WorkspaceInfo { Name = "MyCodex" };
            Assert.That(AsyncInputSourceNameBuilder.Build("child", session, workspace, "Darwin"),
                Is.EqualTo("MyCodex / " + SubAgentDisplayPlanner.BuildRequesterLabel("Darwin")));
            Assert.That(AsyncInputSourceNameBuilder.Build("child", session, workspace), Is.EqualTo("MyCodex / Imported child session"));
        }

        [Test]
        public void OrderAsTree_PutsEachAgentAfterItsParentAndKeepsOrphansAndCycles()
        {
            var a = new ChatSession { ThreadId = "a", ParentThreadId = "root" };
            var b = new ChatSession { ThreadId = "b", ParentThreadId = "root" };
            var a1 = new ChatSession { ThreadId = "a1", ParentThreadId = "a" };
            var a1x = new ChatSession { ThreadId = "a1x", ParentThreadId = "a1" };
            var orphan = new ChatSession { ThreadId = "orphan", ParentThreadId = "gone" };
            var loopX = new ChatSession { ThreadId = "x", ParentThreadId = "y" };
            var loopY = new ChatSession { ThreadId = "y", ParentThreadId = "x" };
            Assert.That(SubAgentDisplayPlanner.OrderAsTree(new[] { a1x, b, a1, a, null, orphan, loopX, loopY }),
                Is.EqualTo(new[] { b, a, a1, a1x, orphan, loopX, loopY }));
        }

        [Test]
        public void BuildParentName_NamesTheMainAgentAListedParentOrTheRawThread()
        {
            var parent = new ChatSession { ThreadId = "a", IsSubAgent = true, SubAgentNickname = "Ampere" };
            var agents = new[] { parent };
            Assert.That(SubAgentDisplayPlanner.BuildParentName(new ChatSession { ParentThreadId = "ROOT" }, agents, "root"),
                Is.EqualTo(UiLocalization.Text("SubAgentWorkbenchForm.Value.MainAgent", "Main agent")));
            Assert.That(SubAgentDisplayPlanner.BuildParentName(new ChatSession { ParentThreadId = "a" }, agents, "root"), Is.EqualTo("Ampere"));
            Assert.That(SubAgentDisplayPlanner.BuildParentName(new ChatSession { ParentThreadId = "gone" }, agents, "root"), Is.EqualTo("gone"));
            Assert.That(SubAgentDisplayPlanner.BuildParentName(new ChatSession(), agents, "root"), Is.Empty);
        }

        [Test]
        public void RuntimeState_HistoryNeverOverwritesLiveStateAndADisconnectKeepsRequests()
        {
            var state = new SubAgentRuntimeState();
            state.RecordActivity(new AppServerSubAgentActivity { AgentThreadId = "a", Kind = "completed" }, false);
            state.RecordActivity(new AppServerSubAgentActivity { AgentThreadId = "a", Kind = "started" }, true);
            state.RecordActivity(new AppServerSubAgentActivity { AgentThreadId = "b", Kind = "interacted" }, false);
            Assert.That(state.GetStatus("a"), Is.EqualTo("completed"));
            Assert.That(state.GetStatus("b"), Is.Null, "Delivered input does not prove the agent started.");

            state.RecordCollaboration(new AppServerCollaborationActivity { ReceiverThreadIds = new[] { "a" }, Prompt = "Check the loader" }, false);
            state.CountEvent(new AppServerEventArgs("subagent_activity", "started", threadId: "parent",
                subAgentActivity: new AppServerSubAgentActivity { AgentThreadId = "a" }));
            Assert.That(state.GetEventVersion("A"), Is.EqualTo(1));
            Assert.That(state.GetEventVersion("parent"), Is.EqualTo(1));
            state.ListedIdleParentThreadId = "parent";

            state.ResetConnection();
            Assert.That(state.GetStatus("a"), Is.Null);
            Assert.That(state.GetEventVersion("a"), Is.Zero);
            Assert.That(state.ListedIdleParentThreadId, Is.Null);
            Assert.That(state.GetRecentWork("a"), Is.EqualTo("Check the loader"));
            state.Reset();
            Assert.That(state.GetRecentWork("a"), Is.Null);
            Assert.That(state.GetSummary(null), Is.Null);
        }

        private static AppServerThreadStatus Status(string type)
        {
            return new AppServerThreadStatus { Type = type };
        }

        private static string Text(string state, string fallback)
        {
            return UiLocalization.Text("SubAgentWorkbenchForm.State." + state, fallback);
        }
    }
}
