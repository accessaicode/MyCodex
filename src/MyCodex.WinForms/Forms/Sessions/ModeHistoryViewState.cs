using System;
using System.Collections.Generic;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Controls;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ModeHistoryViewState
    {
        private readonly string _runtimeProfileId;
        private readonly string _workspaceId;
        private readonly string _sessionId;
        private readonly string _threadId;
        private readonly int _generation;

        internal ModeHistoryViewState(ChatHistoryListBox listBox, List<ChatHistoryItem> items,
            string runtimeProfileId = null, string workspaceId = null, ChatSession session = null,
            int generation = 0, ManualBrowseContext browse = null)
        {
            ListBox = listBox;
            Items = items;
            _runtimeProfileId = runtimeProfileId;
            _workspaceId = workspaceId;
            _sessionId = session?.Id;
            _threadId = session?.ThreadId;
            _generation = generation;
            Browse = browse;
        }

        internal ChatHistoryListBox ListBox { get; }
        internal List<ChatHistoryItem> Items { get; }

        internal ManualBrowseContext Browse { get; }

        internal bool HasChanged(ChatSession session, SessionHistoryStateStore history) =>
            !string.Equals(_threadId, session?.ThreadId, StringComparison.OrdinalIgnoreCase) ||
            _generation != history.GetGeneration(session?.ThreadId) || history.HasPendingReload(session?.ThreadId);

        internal bool Matches(string runtimeProfileId, string workspaceId, string sessionId)
        {
            return _runtimeProfileId != null && (sessionId == null || Items.Count != 0) &&
                string.Equals(_runtimeProfileId, runtimeProfileId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_workspaceId, workspaceId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_sessionId, sessionId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
