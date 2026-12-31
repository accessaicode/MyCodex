using System;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private const int AuxiliarySpeechSuppressMilliseconds = 1500;
        private DateTime _suppressAuxiliarySpeechUntil = DateTime.MinValue;

        private bool HandleScreenReaderHotkey(Keys keyData)
        {
            return _mainManualBrowseContext != null &&
                   _mainManualBrowseContext.HandleHotkey(keyData);
        }

        private ManualBrowseContext CreateMainManualBrowseContext()
        {
            return new ManualBrowseContext(new ManualBrowseContextCallbacks
            {
                GetMessages = () => _chatHistoryListBox.Items.OfType<ChatHistoryItem>().ToArray(),
                EnsureMessageVisible = EnsureChatHistoryItemVisible,
                GetTerminalLines = GetReadableTerminalLines,
                GetActivityItems = GetReadableActivityItems,
                OpenMessageDetail = OpenMainChatMessageDetail,
                PrepareManualReadOutput = PrepareManualReadOutput,
                SpeakManualText = SpeakManualTextOrSetStatus,
                SetStatus = SetStatus
            });
        }

        private string[] GetReadableTerminalLines()
        {
            return ManualReadTargetState.GetReadableTerminalLines(_commandTerminalBuffer);
        }

        private string[] GetReadableActivityItems()
        {
            return _activityBrowseControl == null
                ? Array.Empty<string>()
                : _activityBrowseControl.GetReadableItems();
        }

        private void EnsureChatHistoryItemVisible(int index)
        {
            if (index < 0 || index >= _chatHistoryListBox.Items.Count)
            {
                return;
            }

            try
            {
                _chatHistoryListBox.TopIndex = index;
            }
            catch
            {
            }
        }

        private void OpenCurrentChatMessageViewer() => OpenMainChatMessageDetail(GetPrimaryChatHistoryItem());

        private void OpenMainChatMessageDetail(ChatHistoryItem item)
        {
            ShowMessageDetail(this, item, _currentSession, _currentWorkspace);
        }

        private void ShowMessageDetail(IWin32Window owner, ChatHistoryItem item, ChatSession session,
            WorkspaceInfo workspace, AppServerFileWindowRuntimeScope scope = null)
        {
            ChatMessageViewerLauncher.Show(owner, item, _appConfigSnapshot?.MessageDetailPreviewMode, SetStatus,
                () => new MessageViewerContext(_appServerClient, _screenReaderService as IConfigurableScreenReaderService,
                    workspace, scope ?? BuildCurrentAppServerFileWindowRuntimeScope(), BuildCurrentAppServerFileWindowRuntimeScope,
                    () => GetEffectiveApprovalMode(session), GetCurrentRuntimeDisplayName(),
                    () => _appConfigSnapshot, text => SpeakAuxiliaryTextWithScreenReader(text)));
        }

        private void ToggleAutomaticChatReading()
        {
            if (_appConfigSnapshot == null)
            {
                return;
            }

            var isEnabled = !_appConfigSnapshot.EnableAutomaticChatReading;
            if (isEnabled && !EnsureScreenReaderReady())
            {
                SetStatus(string.IsNullOrWhiteSpace(_screenReaderService.LastError)
                    ? UiLocalization.Text("MainForm.ScreenReader.Status.ServiceUnavailable", "Screen reader service unavailable")
                    : _screenReaderService.LastError);
                return;
            }

            _appConfigSnapshot.EnableAutomaticChatReading = isEnabled;
            if (!SaveAppConfig())
            {
                _appConfigSnapshot.EnableAutomaticChatReading = !isEnabled;
                return;
            }

            UpdateChatHistorySpeechMenuState();
            SetStatus(isEnabled
                ? UiLocalization.Text("MainForm.ScreenReader.Status.AutoReadEnabled", "Automatic reading enabled")
                : UiLocalization.Text("MainForm.ScreenReader.Status.AutoReadDisabled", "Automatic reading disabled"));
        }

        private void UpdateChatHistorySpeechMenuState()
        {
            _enableAutoReadMenuItem.Enabled = _screenReaderService.IsAvailable;
            _enableAutoReadMenuItem.Checked = _appConfigSnapshot != null && _appConfigSnapshot.EnableAutomaticChatReading;
        }

        private void TryAutoReadIncomingMessage(ChatHistoryItem item, string threadId)
        {
            // Voice replies are already spoken; reading them as well would talk over the voice.
            if (item == null ||
                _voiceChat?.IsSpeakingForThread(threadId) == true ||
                _appConfigSnapshot == null ||
                !_appConfigSnapshot.EnableAutomaticChatReading ||
                _currentSession == null ||
                string.IsNullOrWhiteSpace(threadId) ||
                !string.Equals(_currentSession.ThreadId, threadId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var text = ChatHistorySpeechFormatter.BuildSpeechText(item);
            if (!SpeakAuxiliaryTextWithScreenReader(text))
            {
                SetStatus(string.IsNullOrWhiteSpace(_screenReaderService.LastError)
                    ? UiLocalization.Text("MainForm.ScreenReader.Status.AutoReadFailed", "Automatic reading failed")
                    : _screenReaderService.LastError);
            }
        }

        private void SpeakScreenReaderStatus(string text)
        {
            SpeakManualTextOrSetStatus(text);
        }

        private void SpeakManualTextOrSetStatus(string text)
        {
            if (!SpeakManualTextWithScreenReader(text))
            {
                SetStatus(string.IsNullOrWhiteSpace(_screenReaderService.LastError)
                    ? UiLocalization.Text("MainForm.ScreenReader.Status.ReadFailed", "Reading failed")
                    : _screenReaderService.LastError);
            }
        }

        private bool SpeakManualTextWithScreenReader(string text)
        {
            if (!EnsureScreenReaderReady())
            {
                return false;
            }

            StopManualScreenReaderOutput();
            return _screenReaderService.Speak(text, false, false, true);
        }

        private bool SpeakAuxiliaryTextWithScreenReader(string text)
        {
            if (IsAuxiliarySpeechSuppressed() || !EnsureScreenReaderReady())
            {
                return true;
            }

            StopAuxiliaryScreenReaderOutput();
            return _screenReaderService.Speak(text, true, false, true);
        }

        private bool EnsureScreenReaderReady()
        {
            return _screenReaderService != null &&
                   _screenReaderService.IsAvailable &&
                   _screenReaderService.EnsureInitialized();
        }

        private void StopOwnedScreenReaderOutput()
        {
            (_screenReaderService as IConfigurableScreenReaderService)?.StopOwnedOutput();
        }

        private void StopAuxiliaryScreenReaderOutput()
        {
            if (_screenReaderService == null || !_screenReaderService.IsAvailable)
            {
                return;
            }

            _screenReaderService.Stop(true);
        }

        private void PrepareManualReadOutput()
        {
            _suppressAuxiliarySpeechUntil = DateTime.Now.AddMilliseconds(AuxiliarySpeechSuppressMilliseconds);
            StopAuxiliaryScreenReaderOutput();
        }

        private void StopManualScreenReaderOutput()
        {
            if (_screenReaderService == null || !_screenReaderService.IsAvailable)
            {
                return;
            }

            _screenReaderService.Stop(false);
        }

        private bool IsAuxiliarySpeechSuppressed()
        {
            return DateTime.Now < _suppressAuxiliarySpeechUntil;
        }

        private void OnEnableAutoReadMenuItemClick(object sender, EventArgs e)
        {
            ToggleAutomaticChatReading();
        }
    }
}
