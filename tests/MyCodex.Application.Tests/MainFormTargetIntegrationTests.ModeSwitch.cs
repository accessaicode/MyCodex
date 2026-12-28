using System;
using System.Collections.Generic;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.WinForms.Controls;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [Test]
        public void UnboundModeDraftsStayIndependentWhenAnImportedSessionAppears()
        {
            using (var host = new Panel())
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                FormTestDriver.AttachOfflineMainForm(host, form);
                ImportDraftTestThread(fixture, "background");
                FormTestDriver.SetField(form, "_currentSession", null);
                FormTestDriver.Invoke(form, "InitializeModeTabsAfterStateLoad");
                form.Show();
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                var tabs = FormTestDriver.Field<TabControl>(form, "_modeTabControl");
                input.Text = "编程草稿";
                tabs.SelectedIndex = 1;
                Assert.That(input.Text, Is.Empty);
                input.Text = "办公草稿";
                tabs.SelectedIndex = 0;
                Assert.That(FormTestDriver.Field<ChatSession>(form, "_currentSession"), Is.Null);
                Assert.That(input.Text, Is.EqualTo("编程草稿"));
                tabs.SelectedIndex = 1;
                Assert.That(input.Text, Is.EqualTo("办公草稿"));
            }
        }

        [Test]
        public void SwitchingModesRetainsTheNativeHistoryViewportAndDraftWithoutReinsertingMessages()
        {
            using (var host = new Panel())
            using (var fixture = new TargetFormFixture())
            {
                var form = fixture.Form;
                FormTestDriver.AttachOfflineMainForm(host, form);
                var project = new WorkspaceService().CreateFromPath(fixture.Root);
                var office = new OfficeWorkspaceService().CreateOfficeWorkspace(fixture.Root);
                var snapshot = new AppStateSnapshot();
                snapshot.RuntimeProfiles.Add(new RuntimeProfileStateSnapshot
                {
                    RuntimeProfileId = "windows", CurrentWorkspaceId = project.Id, CurrentSessionId = "coding", RecentWorkspaces = { project }
                });
                snapshot.OfficeRuntimeStates.Add(new OfficeRuntimeStateSnapshot
                {
                    RuntimeScopeId = "windows", CurrentWorkspaceId = office.Id, CurrentSessionId = "office", RecentWorkspaces = { office }
                });
                snapshot.Sessions.Add(new ChatSession
                {
                    Id = "coding", ThreadId = "code", WorkspaceId = project.Id, RuntimeProfileId = "windows"
                });
                snapshot.Sessions.Add(new ChatSession
                {
                    Id = "office", ThreadId = "doc", WorkspaceId = office.Id,
                    Mode = AppInteractionMode.Office, OfficeRuntimeScopeId = "windows"
                });
                fixture.State.Save(snapshot);
                FormTestDriver.Invoke(form, "LoadPersistedState", false);
                FormTestDriver.Invoke(form, "InitializeModeTabsAfterStateLoad");
                form.Show();
                var tabs = FormTestDriver.Field<TabControl>(form, "_modeTabControl");
                var input = FormTestDriver.Field<AttachmentComposerTextBox>(form, "_inputBox");
                ChatHistoryListBox History() => FormTestDriver.Field<ChatHistoryListBox>(form, "_chatHistoryListBox");
                var coding = History();
                var browse = FormTestDriver.Field<object>(form, "_mainManualBrowseContext");
                var handle = coding.Handle;
                var all = FormTestDriver.Field<List<ChatHistoryItem>>(form, "_allChatHistoryItems");
                for (int i = 0; i < 250; i++)
                    all.Add(new ChatHistoryItem { FullText = "message " + i, TurnId = "turn" + i });
                FormTestDriver.Invoke(form, "ApplyChatHistoryFilters", (object)null);
                coding.SelectSingleIndex(62);
                coding.TopIndex = 60;
                input.Text = "coding draft";

                tabs.SelectedIndex = 1;
                var document = History();
                Assert.That(document, Is.Not.SameAs(coding));
                Assert.That(FormTestDriver.Field<object>(form, "_mainManualBrowseContext"), Is.Not.SameAs(browse));
                Assert.That(coding.Visible, Is.False);
                Assert.That(coding.Items.Count, Is.EqualTo(250));
                Assert.That(document.AccessibleName, Is.EqualTo(coding.AccessibleName));
                Assert.That(document.ContextMenu, Is.SameAs(coding.ContextMenu));
                Assert.That(FormTestDriver.Invoke<bool>(form, "HasPendingHistoryReload",
                    FormTestDriver.Field<ChatSession>(form, "_currentSession")), Is.True);
                input.Text = "office draft";

                tabs.SelectedIndex = 0;
                Assert.That(History(), Is.SameAs(coding));
                Assert.That(FormTestDriver.Field<object>(form, "_mainManualBrowseContext"), Is.SameAs(browse));
                Assert.That(coding.Handle, Is.EqualTo(handle));
                Assert.That(coding.Visible, Is.True);
                Assert.That(document.Visible, Is.False);
                Assert.That(coding.TopIndex, Is.EqualTo(60));
                Assert.That(coding.SelectedIndex, Is.EqualTo(62));
                Assert.That(coding.Items[62], Is.SameAs(all[62]));
                Assert.That(input.Text, Is.EqualTo("coding draft"));

                tabs.SelectedIndex = 1;
                Assert.That(History(), Is.SameAs(document));
                Assert.That(input.Text, Is.EqualTo("office draft"));
                FormTestDriver.Invoke(form, "InvalidateSessionHistoryCache", "code");
                tabs.SelectedIndex = 0;
                Assert.That(FormTestDriver.Invoke<bool>(form, "HasPendingHistoryReload",
                    FormTestDriver.Field<ChatSession>(form, "_currentSession")), Is.True);
                tabs.SelectedIndex = 1;
                FormTestDriver.Invoke(form, "ClearModeHistoryViewStates");
                tabs.SelectedIndex = 0;
                Assert.That(coding.Items.Count, Is.LessThan(250));
                Assert.That(FormTestDriver.Invoke<bool>(form, "HasPendingHistoryReload",
                    FormTestDriver.Field<ChatSession>(form, "_currentSession")), Is.True);
            }
        }
    }
}
