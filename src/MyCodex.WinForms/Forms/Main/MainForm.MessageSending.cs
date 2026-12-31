using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private async void OnSendButtonClick(object sender, EventArgs e)
        {
            await SendCurrentInputAsync();
        }

        private async Task SendCurrentInputAsync()
        {
            await SendCurrentInputAsync(null, true);
        }

        private async Task<ChatWorkbenchSendResult> SendSubAgentInputAsync(ChatSession session, ChatWorkbenchSendRequest request)
        {
            if (session == null || string.IsNullOrWhiteSpace(session.ThreadId) || request?.InputItems == null || request.InputItems.Count == 0)
                return new ChatWorkbenchSendResult(false, false, UiLocalization.Text("SubAgentWorkbenchForm.Status.NoActiveSubAgent", "No active subagent"));
            if (!await EnsureAppServerAvailableForActionAsync(UiLocalization.Text("SubAgentWorkbenchForm.Action.Send", "Send subagent message")))
                return new ChatWorkbenchSendResult(false, false, UiLocalization.Text("SubAgentWorkbenchForm.Status.AppServerUnavailable", "App Server is unavailable"));
            if (IsSubAgentDeletionPending(session.ThreadId))
                return new ChatWorkbenchSendResult(false, false, UiLocalization.Text("SubAgentWorkbenchForm.Status.NoActiveSubAgent", "No active subagent"));
            var client = _appServerClient as MyCodex.Application.Interfaces.IAppServerSubAgentClient;
            if (client == null) throw new NotSupportedException();
            var runtimeVersion = _subAgentRuntimeVersion;
            await client.SendSubAgentMessageAsync(session.ThreadId, request.InputItems, System.Threading.CancellationToken.None);
            if (IsDisposed || runtimeVersion != _subAgentRuntimeVersion) throw new OperationCanceledException();
            session.LastActiveAt = DateTime.Now;
            PersistState();
            return new ChatWorkbenchSendResult(true, true, UiLocalization.Text("SubAgentWorkbenchForm.Status.MessageSent", "Message sent"));
        }
        private async Task SendCurrentInputAsync(string overrideText, bool includePendingAttachments)
        {
            if (IsTargetExitPreparing || _isExitRequested) return;
            if (_isRuntimeWindowTransitionInProgress)
            {
                SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.SendAfterTransition",
                    "The target is updating. Your message was not sent. Try again when the update finishes."));
                return;
            }
            using var sending = _backendUpdate.BeginSend();
            var sendWatch = Stopwatch.StartNew();
            EnsureCurrentSessionMatchesInteractionMode();
            var hasOverrideText = overrideText != null;
            var rawText = hasOverrideText ? overrideText : _inputBox.ComposeText;
            TraceSendDiagnostic("Begin", string.Format(
                CultureInfo.InvariantCulture,
                "hasOverride={0}; includeAttachments={1}; rawLength={2}; {3}",
                hasOverrideText,
                includePendingAttachments,
                rawText.Length,
                BuildSendDiagnosticContext()));
            var planCommand = PlanSlashCommandParser.Parse(rawText);
            var attachmentsSnapshot = includePendingAttachments
                ? _pendingAttachments.ToArray()
                : Array.Empty<PendingAttachmentItem>();
            var sessionBootstrap = SendInputPreflight.EvaluateSessionBootstrap(_currentSession != null, _currentWorkspace != null);
            if (sessionBootstrap.IsBlocked)
            {
                TraceSendDiagnostic("Blocked", "session bootstrap blocked; status=" + sessionBootstrap.StatusText);
                SetStatus(sessionBootstrap.StatusText);
                return;
            }

            if (sessionBootstrap.RequiresNewSession)
            {
                TraceSendDiagnostic("Bootstrap", "creating new session before send");
                if (!await CreateNewSessionAsync(keepUnboundInput: true))
                {
                    TraceSendDiagnostic("Blocked", "new session was not created");
                    return;
                }

                TraceSendDiagnostic("Bootstrap", "new session created; " + BuildSendDiagnosticContext());
            }

            if (planCommand.IsPlanCommand && string.IsNullOrWhiteSpace(planCommand.PromptText))
            {
                TraceSendDiagnostic("Plan", "plan command toggled without dispatch text");
                SetSessionPlanMode(_currentSession, true, true);
                if (!hasOverrideText) ClearSendTargetInputBeforeDispatch(_currentSession, rawText, attachmentsSnapshot);
                return;
            }

            var sendContext = CaptureSendOperationContext();
            var targetSession = _currentSession;
            var targetWorkspace = _currentWorkspace;
            TraceSendDiagnostic("Context", "captured; " + BuildSendDiagnosticContext());

            var dispatchText = planCommand.IsPlanCommand ? planCommand.PromptText : rawText;
            var previewText = OutgoingInputItemBuilder.BuildPreviewText(dispatchText, attachmentsSnapshot);

            List<PendingAttachmentItem> unavailableAttachments;
            try
            {
                unavailableAttachments = includePendingAttachments
                    ? await EnsurePendingAttachmentsReadyForSendAsync(attachmentsSnapshot)
                    : new List<PendingAttachmentItem>();
            }
            catch (Exception ex)
            {
                TraceSendDiagnosticError("AttachmentCheck", ex);
                SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.CheckRemoteAttachmentFailed", "Failed to check remote attachment"));
                MessageBox.Show(this, ex.Message, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (AbortSendIfContextChanged(sendContext, "attachment check"))
            {
                return;
            }

            var attachmentValidation = SendInputPreflight.EvaluateAttachmentAvailability(unavailableAttachments);
            if (!attachmentValidation.CanContinue)
            {
                TraceSendDiagnostic("Blocked", "attachment validation failed; unavailable=" + unavailableAttachments.Count);
                MessageBox.Show(
                    this,
                    attachmentValidation.WarningMessage,
                    AppConstants.AppName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                SetStatus(attachmentValidation.StatusText);
                return;
            }

            var inputItems = await Task.Run(() => BuildOutgoingInputItems(dispatchText, attachmentsSnapshot)).ConfigureAwait(true);
            if (AbortSendIfContextChanged(sendContext, "input build"))
            {
                return;
            }

            var workspaceAvailable = IsWorkspaceAvailable(targetWorkspace);
            TraceSendDiagnostic("Preflight", string.Format(
                CultureInfo.InvariantCulture,
                "inputItems={0}; workspaceAvailable={1}; {2}",
                inputItems.Count,
                workspaceAvailable,
                BuildSendDiagnosticContext()));
            var dispatchValidation = SendInputPreflight.EvaluateReadyToDispatch(workspaceAvailable, inputItems.Count);
            if (dispatchValidation.Outcome == SendInputValidationOutcome.EmptyInput)
            {
                TraceSendDiagnostic("Blocked", "empty input");
                return;
            }

            if (dispatchValidation.Outcome == SendInputValidationOutcome.WorkspaceUnavailable)
            {
                TraceSendDiagnostic("Blocked", "workspace unavailable; status=" + dispatchValidation.StatusText + "; " + BuildSendDiagnosticContext());
                SetStatus(dispatchValidation.StatusText);
                return;
            }

            if (ShouldApplySendTargetUi(targetSession))
                SetStatus(UiLocalization.Text("MainForm.Status.SendingMessage", "Sending message..."));
            var configStarted = sendWatch.ElapsedMilliseconds;
            var preparedSettings = await PrepareSendSettingsAsync(targetSession, targetWorkspace);
            if (preparedSettings == null) return;
            TraceSendDiagnostic("Timing", string.Format(CultureInfo.InvariantCulture,
                "phase=configuration; elapsedMs={0}; totalMs={1}", sendWatch.ElapsedMilliseconds - configStarted, sendWatch.ElapsedMilliseconds));

            if (AbortSendIfContextChanged(sendContext, "App Server readiness"))
            {
                return;
            }

            var approvalMode = GetEffectiveApprovalMode(targetSession);
            var modelId = preparedSettings.ModelId;
            var reasoningEffort = preparedSettings.ReasoningEffort;
            TraceSendDiagnostic("DispatchConfig", string.Format(
                CultureInfo.InvariantCulture,
                "approval={0}; model={1}; effort={2}; planCommand={3}; {4}",
                approvalMode,
                FormatDiagnosticValue(modelId),
                FormatDiagnosticValue(reasoningEffort),
                planCommand.IsPlanCommand,
                BuildSendDiagnosticContext()));
            if (planCommand.IsPlanCommand)
            {
                SetSessionPlanMode(targetSession, true, true);
            }

            var preview = AddSendTargetHistoryItem(targetSession, ChatHistoryItemFactory.GetUserSenderText(), previewText);
            if (attachmentsSnapshot.Length > 0) SessionHistoryOptimisticMerge.RememberSentText(preview, inputItems);
            if (!hasOverrideText)
            {
                TraceSendDiagnostic("Dispatch", "clearing input before preparing remote thread; thread=" + FormatDiagnosticValue(targetSession.ThreadId));
                ClearSendTargetInputBeforeDispatch(targetSession, rawText, attachmentsSnapshot);
            }
            if (ShouldApplySendTargetUi(targetSession))
            {
                SetStatus(UiLocalization.Text("MainForm.Status.SendingMessage", "Sending message..."));
            }

            var threadStarted = sendWatch.ElapsedMilliseconds;
            var originalThreadIdBeforeRecreate = targetSession.ThreadId;
            if (string.IsNullOrWhiteSpace(targetSession.ThreadId))
            {
                TraceSendDiagnostic("ThreadRecreate", "current session has no thread; creating one before send");
                SessionThreadRecreationResult recreation;
                try
                {
                    recreation = await _sessionThreadService.RecreateThreadAsync(
                        targetSession,
                        targetWorkspace,
                        approvalMode,
                        modelId,
                        reasoningEffort,
                        true, preparedSettings);
                }
                catch (Exception ex)
                {
                    TraceSendDiagnosticError("ThreadRecreate", ex);
                    if (!hasOverrideText) RecoverUnconfirmedInput(targetSession, rawText, attachmentsSnapshot);
                    AddSendTargetHistoryItem(targetSession, ChatHistoryItemFactory.GetErrorSenderText(), ex.Message);
                    if (ShouldApplySendTargetUi(targetSession))
                        SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.SendFailed", "Send failed"));
                    return;
                }

                TraceSendDiagnostic("ThreadRecreate", "created thread; " + BuildSendDiagnosticContext());
                if (AbortSendIfContextChanged(sendContext, "thread recreation"))
                {
                    return;
                }

                ApplySessionThreadRecreationUiState(recreation, targetSession);
                AddSendTargetHistoryItem(
                    targetSession,
                    ChatHistoryItemFactory.GetSystemSenderText(),
                    UiLocalization.Text("MainForm.Message.RecreatedMissingThreadBeforeSend", "Current session had no remote thread. A new one was created automatically."));
            }
            TraceSendDiagnostic("Timing", string.Format(CultureInfo.InvariantCulture,
                "phase=thread; elapsedMs={0}; totalMs={1}", sendWatch.ElapsedMilliseconds - threadStarted, sendWatch.ElapsedMilliseconds));
            var accepted = false;
            var threadWasRecreatedDuringSend = !string.Equals(originalThreadIdBeforeRecreate, targetSession.ThreadId, StringComparison.OrdinalIgnoreCase);

            try
            {
                var turnModelId = modelId;
                var turnReasoningEffort = reasoningEffort;
                var collaborationMode = BuildCollaborationModeForSend(targetSession, targetWorkspace, modelId, reasoningEffort);
                var dispatchDecision = MainFormSendDispatchPlanner.Choose(new MainFormSendDispatchContext
                {
                    ThreadId = targetSession.ThreadId,
                    IsThreadRunning = IsThreadCurrentlyRunning(targetSession.ThreadId),
                    ActiveTurnFollowUpMode = GetConfiguredActiveTurnFollowUpMode(),
                    InputItemCount = inputItems.Count,
                    IsPlanCommand = planCommand.IsPlanCommand,
                    HasSpecialCollaborationPayload = collaborationMode != null,
                    ThreadWasRecreatedDuringSend = threadWasRecreatedDuringSend
                });
                if (dispatchDecision.Mode == MainFormSendDispatchMode.Queue)
                {
                    EnqueueFollowUpMessage(
                        targetSession,
                        targetWorkspace,
                        inputItems,
                        approvalMode,
                        turnModelId,
                        turnReasoningEffort,
                        collaborationMode,
                        dispatchText,
                        previewText,
                        attachmentsSnapshot);
                    accepted = true;
                    PlayMessageSentSoundIfEnabled();
                    var queueCompletionPlan = SessionSendCompletionPlanner.Build(
                        new SessionSendResult(),
                        targetSession,
                        targetWorkspace,
                        dispatchText,
                        previewText);
                    await ApplySessionSendCompletionPlanAsync(queueCompletionPlan, targetSession, false);
                    SortSessions();
                    ClearSendTargetAttachmentsAfterSuccess(targetSession, attachmentsSnapshot, includePendingAttachments);
                    ApplySendTargetRefresh(targetSession);
                    if (ShouldApplySendTargetUi(targetSession))
                    {
                        SetStatus(UiLocalization.Text("MainForm.Status.MessageQueued", "Message queued"));
                    }

                    TraceSendDiagnostic("Queued", "message queued for next turn; thread=" + FormatDiagnosticValue(targetSession.ThreadId));
                    return;
                }

                InvalidateSessionHistoryCache(targetSession.ThreadId);
                ResetTurnProgressSummaryBeforeSend(targetSession.ThreadId, ComposeAttachmentState.CollectTurnSkillNames(attachmentsSnapshot));
                if (dispatchDecision.Mode == MainFormSendDispatchMode.TurnSteer)
                {
                    TraceSendDiagnostic("Dispatch", "sending turn/steer; thread=" + FormatDiagnosticValue(targetSession.ThreadId));
                    MarkLocalDesktopRealtimeTurn(targetSession.ThreadId);
                    var steerResult = await _appServerClient.TrySteerTurnAsync(
                        targetSession.ThreadId,
                        inputItems);
                    if (steerResult != null && steerResult.Accepted)
                    {
                        targetSession.LastActiveAt = DateTime.Now;
                        accepted = true;
                        PlayMessageSentSoundIfEnabled();
                        var steerCompletionPlan = SessionSendCompletionPlanner.Build(new SessionSendResult(), targetSession, targetWorkspace, dispatchText, previewText);
                        await ApplySessionSendCompletionPlanAsync(steerCompletionPlan, targetSession);
                        SortSessions();
                        ClearSendTargetAttachmentsAfterSuccess(targetSession, attachmentsSnapshot, includePendingAttachments);
                        ApplySendTargetRefresh(targetSession);

                        TraceSendDiagnostic("Complete", "steer completed; turn=" + FormatDiagnosticValue(steerResult.TurnId) + "; " + BuildSendDiagnosticContext());
                        return;
                    }

                    ClearLocalDesktopRealtimeTurn(targetSession.ThreadId);
                    TraceSendDiagnostic(
                        "DispatchFallback",
                        "turn/steer fallback; reason=" + FormatDiagnosticValue(steerResult != null ? steerResult.FallbackReason : null));
                }

                TraceSendDiagnostic("Dispatch", "sending turn/start; thread=" + FormatDiagnosticValue(targetSession.ThreadId) + "; plannerReason=" + dispatchDecision.Reason);
                MarkLocalDesktopRealtimeTurn(targetSession.ThreadId);
                RegisterPendingInvalidEncryptedContentRetry(
                    targetSession,
                    targetWorkspace,
                    inputItems,
                    approvalMode,
                    turnModelId,
                    turnReasoningEffort,
                    collaborationMode,
                    dispatchText,
                    previewText);
                var dispatchStarted = sendWatch.ElapsedMilliseconds;
                var sendResult = await _sessionThreadService.SendUserMessageAsync(
                    targetSession,
                    targetWorkspace,
                    inputItems,
                    approvalMode,
                    turnModelId,
                    turnReasoningEffort,
                    collaborationMode,
                    preparedSettings, deferMetadata: true);
                accepted = true;
                TraceSendDiagnostic("Acknowledged", string.Format(CultureInfo.InvariantCulture,
                    "phase=dispatch; elapsedMs={0}; totalMs={1}", sendWatch.ElapsedMilliseconds - dispatchStarted, sendWatch.ElapsedMilliseconds));
                PlayMessageSentSoundIfEnabled();
                MarkCollaborationModeSent(targetSession, collaborationMode);
                var completionPlan = SessionSendCompletionPlanner.Build(sendResult, targetSession, targetWorkspace, dispatchText, previewText);
                await ApplySessionSendCompletionPlanAsync(completionPlan, targetSession);
                SortSessions();
                ClearSendTargetAttachmentsAfterSuccess(targetSession, attachmentsSnapshot, includePendingAttachments);
                ApplySendTargetRefresh(targetSession);
                TraceSendDiagnostic("Complete", "send completed; " + BuildSendDiagnosticContext());
            }
            catch (Exception ex)
            {
                ClearPendingInvalidEncryptedContentRetry(targetSession != null ? targetSession.ThreadId : null);
                ClearLocalDesktopRealtimeTurn(targetSession != null ? targetSession.ThreadId : null);
                TraceSendDiagnosticError("SendFailed", ex);
                if (!hasOverrideText && !accepted) RecoverUnconfirmedInput(targetSession, rawText, attachmentsSnapshot);
                UpdateTurnProgressSummaryState(new AppServerEventArgs(
                    "turn_failed",
                    ex.Message,
                    threadId: targetSession != null ? targetSession.ThreadId : null));
                AddSendTargetHistoryItem(targetSession, ChatHistoryItemFactory.GetErrorSenderText(), ex.Message);
                if (ShouldApplySendTargetUi(targetSession))
                {
                    SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.SendFailed", "Send failed"));
                }
            }
        }

        private bool ShouldApplySendTargetUi(ChatSession targetSession)
        {
            return MainFormSendDispatchPlanner.ShouldApplyVisibleSessionUi(
                targetSession != null ? targetSession.Id : null,
                _currentSession != null ? _currentSession.Id : null);
        }

        private ChatHistoryItem AddSendTargetHistoryItem(ChatSession targetSession, string sender, string message) =>
            ShouldApplySendTargetUi(targetSession) ? AddChatHistoryItem(sender, message) : null;

        private void ClearSendTargetInputBeforeDispatch(
            ChatSession targetSession,
            string capturedInputText,
            IReadOnlyList<PendingAttachmentItem> attachments)
        {
            if (string.IsNullOrWhiteSpace(targetSession?.Id)) return;

            if (ShouldApplySendTargetUi(targetSession))
            {
                if (string.Equals(_inputBox.ComposeText, capturedInputText ?? string.Empty, StringComparison.Ordinal) &&
                    ComposeAttachmentState.SameAttachments(_pendingAttachments, attachments))
                {
                    SetInputBoxText(string.Empty, 0, 0);
                }
                return;
            }

            var scope = GetComposeDraftScopeKey(targetSession);
            var draft = _composeDraftStore.Get(scope, targetSession.Id);
            if (draft != null && draft.DraftText == capturedInputText && ComposeAttachmentState.SameAttachments(draft.Attachments, attachments))
                _composeDraftStore.Save(scope, targetSession.Id, string.Empty, draft.Attachments);
        }

        private void RecoverUnconfirmedInput(ChatSession session, string text, IReadOnlyList<PendingAttachmentItem> sent)
        {
            if (IsTargetStopping || IsTargetExitPreparing || string.IsNullOrEmpty(text) || !_sessions.Contains(session)) return;
            var visible = ShouldApplySendTargetUi(session);
            var scope = GetComposeDraftScopeKey(session);
            var draft = visible ? CaptureCurrentComposeDraftState() : _composeDraftStore.Get(scope, session.Id);
            if (string.IsNullOrEmpty(draft?.DraftText) && ComposeAttachmentState.SameAttachments(draft?.Attachments, sent))
            {
                _composeDraftStore.Save(scope, session.Id, text, sent);
                if (visible) ApplyComposeState(session);
            }
            if (visible) return;
            var warning = UiLocalization.Text("MainForm.Status.UnconfirmedSend", "Delivery was not confirmed. Check the conversation before resending.");
            SetHighPriorityStatus(warning);
            if (!string.IsNullOrEmpty(draft?.DraftText) && draft.DraftText != text)
                OpenMainChatMessageDetail(ChatHistoryItemFactory.Create(ChatHistoryItemFactory.GetErrorSenderText(),
                    warning + Environment.NewLine + text));
        }

        private void ClearSendTargetAttachmentsAfterSuccess(
            ChatSession targetSession,
            IReadOnlyList<PendingAttachmentItem> sentAttachments,
            bool includePendingAttachments)
        {
            if (!includePendingAttachments || targetSession == null) return;

            var isVisibleTarget = ShouldApplySendTargetUi(targetSession);
            var draft = isVisibleTarget
                ? CaptureCurrentComposeDraftState()
                : _composeDraftStore.Get(GetComposeDraftScopeKey(targetSession), targetSession.Id);
            var retainedAttachments = (draft != null ? draft.Attachments : new PendingAttachmentItem[0])
                .Where(item => !ComposeAttachmentState.ContainsSentAttachment(sentAttachments, item))
                .ToArray();
            var draftText = draft != null ? draft.DraftText ?? string.Empty : string.Empty;
            if (isVisibleTarget)
            {
                ReplacePendingAttachments(retainedAttachments, false);
                SynchronizePendingAttachmentsWithInputText(false);
            }

            if (string.IsNullOrEmpty(draftText) && retainedAttachments.Length == 0)
            {
                _composeDraftStore.Remove(
                    GetComposeDraftScopeKey(targetSession),
                    targetSession.Id,
                    false,
                    DeleteTemporaryAttachmentFile);
                return;
            }

            _composeDraftStore.Save(
                GetComposeDraftScopeKey(targetSession),
                targetSession.Id,
                draftText,
                retainedAttachments);
        }

        private void ApplySendTargetRefresh(ChatSession targetSession)
        {
            if (ShouldApplySendTargetUi(targetSession))
            {
                ApplyMainFormRefreshPreset(MainFormRefreshPreset.SessionHeaderPersist);
                return;
            }

            PersistState();
        }

        private SendOperationContext CaptureSendOperationContext()
        {
            return new SendOperationContext(
                _appConfigSnapshot != null ? _appConfigSnapshot.CodexRuntimeSource : null,
                GetCurrentRuntimeProfileIdForDiagnostics(),
                _currentWorkspace != null ? _currentWorkspace.Id : null,
                _currentSession != null ? _currentSession.Id : null);
        }

        private bool AbortSendIfContextChanged(SendOperationContext sendContext, string stage)
        {
            if (IsTargetExitPreparing || _isExitRequested) return true;
            if (sendContext == null ||
                sendContext.MatchesRuntime(
                    _appConfigSnapshot != null ? _appConfigSnapshot.CodexRuntimeSource : null,
                    GetCurrentRuntimeProfileIdForDiagnostics()))
            {
                return false;
            }

            TraceSendDiagnostic("Blocked", "send context changed after " + stage + "; capturedRuntime=" +
                FormatDiagnosticValue(sendContext.RuntimeSource) + "; current=" + BuildSendDiagnosticContext());
            SetStatus(UiLocalization.Text(
                "MainForm.Status.SendCancelledContextChanged",
                "Send cancelled because the active runtime or authentication source changed."));
            return true;
        }
    }
}
