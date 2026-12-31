using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private readonly ThreadFollowUpQueue<QueuedFollowUpMessage> _followUpMessageQueue =
            new ThreadFollowUpQueue<QueuedFollowUpMessage>();

        private string GetConfiguredActiveTurnFollowUpMode()
        {
            return ActiveTurnFollowUpMode.Normalize(
                _appConfigSnapshot != null ? _appConfigSnapshot.ActiveTurnFollowUpMode : null);
        }

        private void EnqueueFollowUpMessage(
            ChatSession session,
            WorkspaceInfo workspace,
            IReadOnlyCollection<AppServerUserInputItem> inputItems,
            ApprovalMode? approvalMode,
            string modelId,
            string reasoningEffort,
            AppServerCollaborationMode collaborationMode,
            string dispatchText,
            string previewText,
            IReadOnlyList<PendingAttachmentItem> attachments,
            string remoteOperationId = null)
        {
            var queuedMessage = new QueuedFollowUpMessage(
                session,
                workspace,
                inputItems,
                approvalMode,
                modelId,
                reasoningEffort,
                collaborationMode,
                dispatchText, previewText, attachments,
                remoteOperationId);
            _followUpMessageQueue.Enqueue(session.ThreadId, queuedMessage);
        }

        private void ScheduleQueuedFollowUpDispatch(string threadId)
        {
            if (string.IsNullOrWhiteSpace(threadId) || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            BeginInvoke(new Action(() => { _ = DispatchNextQueuedFollowUpAsync(threadId); }));
        }

        private async Task DispatchNextQueuedFollowUpAsync(string threadId)
        {
            QueuedFollowUpMessage queuedMessage;
            if (!_followUpMessageQueue.TryBeginDispatch(threadId, out queuedMessage))
            {
                return;
            }

            var turnStarted = false;
            var currentThreadId = threadId;
            try
            {
                if (queuedMessage.Session == null ||
                    queuedMessage.Workspace == null ||
                    !string.Equals(queuedMessage.Session.ThreadId, threadId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(UiLocalization.Text(
                        "MainForm.Error.QueuedMessageSessionUnavailable",
                        "The queued message could not be sent because its session is no longer available."));
                }

                InvalidateSessionHistoryCache(threadId);
                ResetTurnProgressSummaryBeforeSend(threadId, ComposeAttachmentState.CollectTurnSkillNames(queuedMessage.Attachments));
                MarkLocalDesktopRealtimeTurn(threadId);
                RegisterPendingInvalidEncryptedContentRetry(
                    queuedMessage.Session,
                    queuedMessage.Workspace,
                    queuedMessage.InputItems,
                    queuedMessage.ApprovalMode,
                    queuedMessage.ModelId,
                    queuedMessage.ReasoningEffort,
                    queuedMessage.CollaborationMode,
                    queuedMessage.DispatchText,
                    queuedMessage.PreviewText);
                TraceSendDiagnostic("QueuedDispatch", "sending queued turn/start; thread=" + FormatDiagnosticValue(threadId));
                var sendResult = await _sessionThreadService.SendUserMessageAsync(
                    queuedMessage.Session,
                    queuedMessage.Workspace,
                    queuedMessage.InputItems,
                    queuedMessage.ApprovalMode,
                    queuedMessage.ModelId,
                    queuedMessage.ReasoningEffort,
                    queuedMessage.CollaborationMode);
                turnStarted = true;
                currentThreadId = queuedMessage.Session.ThreadId;
                if (!string.Equals(threadId, currentThreadId, StringComparison.OrdinalIgnoreCase))
                {
                    ClearLocalDesktopRealtimeTurn(threadId);
                    MarkLocalDesktopRealtimeTurn(currentThreadId);
                }

                MarkCollaborationModeSent(queuedMessage.Session, queuedMessage.CollaborationMode);
                _followUpMessageQueue.MovePending(threadId, currentThreadId);
                var completionPlan = SessionSendCompletionPlanner.Build(
                    sendResult,
                    queuedMessage.Session,
                    queuedMessage.Workspace,
                    queuedMessage.DispatchText,
                    queuedMessage.PreviewText);
                await ApplySessionSendCompletionPlanAsync(completionPlan, queuedMessage.Session);
                SortSessions();
                ApplySendTargetRefresh(queuedMessage.Session);
                TraceSendDiagnostic("QueuedDispatchComplete", "queued turn started; thread=" + FormatDiagnosticValue(currentThreadId));
            }
            catch (Exception ex)
            {
                // A turn can start and even finish before the turn/start response arrives.
                TraceSendDiagnosticError("QueuedSendFailed", ex);
                if (!turnStarted && !IsThreadCurrentlyRunning(currentThreadId) && !EnsureThreadTurnSummaryState(currentThreadId).IsFinalized)
                {
                    HandleQueuedFollowUpSendFailure(queuedMessage, currentThreadId, ex);
                    if (queuedMessage.RemoteOperationId != null && _remoteAppServerEventForwarder != null)
                        await _remoteAppServerEventForwarder.ForwardQueuedSendFailureAsync(
                            queuedMessage.Session.Id, currentThreadId, queuedMessage.RemoteOperationId, ex);
                }
            }
            finally
            {
                _followUpMessageQueue.CompleteDispatch(threadId);
            }

            if (_followUpMessageQueue.HasPending(currentThreadId) && !IsThreadCurrentlyRunning(currentThreadId))
            {
                ScheduleQueuedFollowUpDispatch(currentThreadId);
            }
        }

        private void HandleQueuedFollowUpSendFailure(
            QueuedFollowUpMessage queuedMessage,
            string threadId,
            Exception exception)
        {
            ClearPendingInvalidEncryptedContentRetry(threadId);
            ClearLocalDesktopRealtimeTurn(threadId);
            UpdateTurnProgressSummaryState(new AppServerEventArgs(
                "turn_failed",
                exception.Message,
                threadId: threadId));
            AddSendTargetHistoryItem(queuedMessage.Session, ChatHistoryItemFactory.GetErrorSenderText(), exception.Message);
            if (ShouldApplySendTargetUi(queuedMessage.Session))
            {
                SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.SendFailed", "Send failed"));
            }
        }

        private sealed class QueuedFollowUpMessage
        {
            internal QueuedFollowUpMessage(
                ChatSession session,
                WorkspaceInfo workspace,
                IReadOnlyCollection<AppServerUserInputItem> inputItems,
                ApprovalMode? approvalMode,
                string modelId,
                string reasoningEffort,
                AppServerCollaborationMode collaborationMode,
                string dispatchText,
                string previewText,
                IReadOnlyList<PendingAttachmentItem> attachments,
                string remoteOperationId)
            {
                Session = session;
                Workspace = workspace;
                InputItems = inputItems;
                ApprovalMode = approvalMode;
                ModelId = modelId;
                ReasoningEffort = reasoningEffort;
                CollaborationMode = collaborationMode;
                DispatchText = dispatchText ?? string.Empty;
                PreviewText = previewText ?? string.Empty;
                Attachments = attachments ?? new PendingAttachmentItem[0];
                RemoteOperationId = remoteOperationId;
            }

            internal ChatSession Session { get; }

            internal WorkspaceInfo Workspace { get; }

            internal IReadOnlyCollection<AppServerUserInputItem> InputItems { get; }

            internal ApprovalMode? ApprovalMode { get; }

            internal string ModelId { get; }

            internal string ReasoningEffort { get; }

            internal AppServerCollaborationMode CollaborationMode { get; }

            internal string DispatchText { get; }

            internal string PreviewText { get; }

            internal IReadOnlyList<PendingAttachmentItem> Attachments { get; }

            internal string RemoteOperationId { get; }
        }
    }
}
