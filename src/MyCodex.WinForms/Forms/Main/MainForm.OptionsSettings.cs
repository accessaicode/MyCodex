using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;
using TextFileMode = MyCodex.Shared.Constants.TextFileOpenMode;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private async Task OpenOptionsAsync()
        {
            if (_appConfigSnapshot == null) LoadAppConfig();

            var officeTarget = GetActiveOfficeRuntimeTarget();
            var context = CreateOfficeDirectoryOptionsContext(officeTarget, false);
            context.ModeSettingsError = OptionsForm.LoadingText;
            var previousTheme = GetConfiguredUiThemePreference();
            var previousLanguage = GetConfiguredUiLanguagePreference();
            var previousSessionListDisplayOrder = SessionListDisplayOrder.Normalize(_appConfigSnapshot.SessionListDisplayOrder);
            var previousBrowserControl = _appConfigSnapshot.BrowserControlEnabled;
            var updatedLocalOptions = false;
            var modeSettingsAvailable = false;
            ModeSettingsSnapshot loadedModeSettings = null;
            IReadOnlyCollection<AppServerConfigWriteEdit> officialEdits = null;
            AppServerConfigSnapshot officialSnapshot;
            AppInteractionMode startupMode;
            string officeRoot;
            bool officeCliEnvironmentChanged;
            bool? browserControlEnabled;
            bool? rememberLastTarget;
            using (var form = new OptionsForm(_appConfigSnapshot, null, null, context, _activeModeSettings, includeVoiceChat: true))
            {
                form.SetTargetDisplayName(context.RuntimeDisplayName);
                form.SetMainWindowHotKeyStateText(GetMainWindowHotKeyStateText());
                form.LoadTargetSettingsWhenShown(token => Task.WhenAll(
                    _targetCatalog == null ? Task.CompletedTask :
                        form.LoadStartupTargetAsync(() => _targetCatalog.Load().RememberLastTarget, token),
                    LoadOfficeAsync(token), LoadServerPagesAsync(token)));

                async Task LoadOfficeAsync(CancellationToken token)
                {
                    var available = await LoadModeSettingsForCurrentRuntimeAsync(token);
                    if (token.IsCancellationRequested) return;
                    loadedModeSettings = _activeModeSettings;
                    form.SetModeSettings(CreateOfficeDirectoryOptionsContext(officeTarget, available), loadedModeSettings);
                }

                async Task LoadServerPagesAsync(CancellationToken token)
                {
                    var connected = await EnsureOptionsConnectionAsync();
                    if (token.IsCancellationRequested) return;
                    form.EnableVoiceChat(() => _voiceChat.CreateOptionsPage(connected &&
                        _appServerClient.ProtocolCapabilities?.SupportsRealtimeVoice == true));
                    await Task.WhenAll(
                        form.LoadOfficialSettingsAsync(connected ? _appServerClient : null, GetCurrentWorkspacePathOrEmpty(), token),
                        GetBrowserControlOptions().LoadPageAsync(form, connected, previousBrowserControl, token));
                }

                form.ValidateSelection = () =>
                {
                    modeSettingsAvailable = form.ModeSettingsAvailable;
                    if (!form.TryConfirmOfficialChanges(out officialEdits)) return false;

                    if (TrySaveOptionsLocalSettings(form, out updatedLocalOptions, out var error)) return true;

                    form.SetMainWindowHotKeyStateText(GetMainWindowHotKeyStateText());
                    MessageBox.Show(form, error, OptionsForm.BaseTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                };
                if (form.ShowDialog(this) != DialogResult.OK) return;

                // Dispose the closed dialog on the UI thread before any remote save can yield.
                officialSnapshot = form.OfficialSnapshot;
                startupMode = form.DefaultStartupMode;
                officeRoot = form.OfficeRootPath;
                officeCliEnvironmentChanged = form.OfficeCliEnvironmentChanged;
                browserControlEnabled = form.BrowserControlEnabled;
                rememberLastTarget = form.RememberLastTargetChange;
            }

            if (updatedLocalOptions)
            {
                ApplySavedOptionsAppearance(previousSessionListDisplayOrder, previousTheme, previousLanguage);
            }
            var updatedModeSettings = false;
            var officeRootChanged = false;
            var saveFailed = false;
            void ReportSaveFailure(string message)
            {
                saveFailed = true;
                MessageBox.Show(this, message, AppConstants.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                SetHighPriorityStatus(message);
            }

            if (rememberLastTarget.HasValue)
            {
                try
                {
                    await Task.Run(() => _targetCatalog.SetRememberLastTarget(rememberLastTarget.Value, _fixedTarget.Id));
                }
                catch (Exception ex)
                {
                    AppendLog(ex.GetType().Name);
                    ReportSaveFailure(UiLocalization.Text("OptionsForm.RememberLastTarget.SaveFailed",
                        "Could not save the startup target setting. Reopen Options and try again."));
                }
            }
            if (modeSettingsAvailable)
            {
                try
                {
                    var modeSettingsResult = await SaveModeSettingsForCurrentRuntimeAsync(loadedModeSettings, startupMode, officeRoot, officeTarget);
                    updatedModeSettings = modeSettingsResult.Item1;
                    officeRootChanged = modeSettingsResult.Item2;
                }
                catch (Exception ex)
                {
                    AppendLog(ex.Message);
                    ReportSaveFailure(string.Format(UiLocalization.Text("OptionsForm.ModeSettings.SaveFailed.Template",
                        "The mode settings for the current runtime could not be saved: {0}"), ex.Message));
                }
            }
            var updatedOfficialOptions = officialEdits != null &&
                await TryWriteOfficialCodexSettingsAsync(_ => officialEdits, officialSnapshot);

            if (officeRootChanged)
            {
                await RefreshActiveOfficeRuntimeRootAsync();
            }

            if (!saveFailed)
            {
                var updated = updatedLocalOptions || rememberLastTarget.HasValue || updatedModeSettings || updatedOfficialOptions;
                SetStatus(updated
                    ? UiLocalization.Text("MainForm.SessionSettings.Status.OptionsUpdated", "Options updated")
                    : UiLocalization.Text("MainForm.SessionSettings.Status.OptionsUnchanged", "Options unchanged"));
            }

            if (officeRootChanged && !saveFailed)
            {
                SetHighPriorityStatus(UiLocalization.Text(
                    "MainForm.Status.OfficeDirectoryChangedFilesNotMoved",
                    "Office directory changed. Existing files were not moved."));
            }

            if (officeCliEnvironmentChanged)
            {
                await RestartAppServerAfterOfficeCliEnvironmentChangeAsync();
            }
            if (browserControlEnabled.HasValue)
                await _browserControlOptions.ApplyAsync(browserControlEnabled.Value, previousBrowserControl != browserControlEnabled);
        }

        private async Task<bool> EnsureOptionsConnectionAsync()
        {
            // A second dialog may open while the connection started by the first one is recovering.
            try
            {
                return await (_appServerRecovery ?? EnsureAppServerAvailableForActionAsync(
                    UiLocalization.Text("MainForm.SessionSettings.Action.ReadOfficialConfig", "Read official config"),
                    promptForLogin: false));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Options connection failed: {0}", ex.GetType().Name);
                return false;
            }
        }

        private void ApplySavedOptionsAppearance(string previousOrder, string previousTheme, string previousLanguage)
        {
            if (previousOrder != SessionListDisplayOrder.Normalize(_appConfigSnapshot.SessionListDisplayOrder)) RefreshSessionList();
            UpdateChatHistorySpeechMenuState();
            _voiceChat.SettingsChanged();
            ApplyModeVisibility();
            if (!string.Equals(previousTheme, GetConfiguredUiThemePreference(), StringComparison.OrdinalIgnoreCase)) ApplyConfiguredTheme();
            if (!string.Equals(previousLanguage, GetConfiguredUiLanguagePreference(), StringComparison.OrdinalIgnoreCase)) ApplyConfiguredUiLanguage();
        }

        private async Task<Tuple<bool, bool>> SaveModeSettingsForCurrentRuntimeAsync(
            ModeSettingsSnapshot loaded, AppInteractionMode startupMode, string officeRoot, OfficeRuntimeTarget officeTarget)
        {
            var officePathComparison = officeTarget.HostPlatform == AppServerHostPlatform.Windows
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var officeRootChanged = !string.Equals(
                NormalizeOptionalText(loaded.OfficeRootPath),
                NormalizeOptionalText(officeRoot),
                officePathComparison);
            var startupModeChanged = loaded.DefaultStartupMode != startupMode;
            if (!officeRootChanged && !startupModeChanged)
            {
                return Tuple.Create(false, false);
            }

            if (officeRootChanged)
            {
                await ResolveAndEnsureOfficeRootAsync(officeTarget, officeRoot);
            }

            await SaveModeSettingsForCurrentRuntimeAsync(new ModeSettingsSnapshot
            {
                DefaultStartupMode = startupModeChanged ? startupMode : _activeModeSettings.DefaultStartupMode,
                OfficeRootPath = officeRootChanged ? officeRoot : _activeModeSettings.OfficeRootPath
            });
            return Tuple.Create(true, officeRootChanged);
        }

        private bool TrySaveOptionsLocalSettings(OptionsForm form, out bool updated, out string error)
        {
            var previous = _appConfigSnapshot;
            updated = false;
            error = null;
            try
            {
                // Keep the live snapshot untouched until the complete target preference write succeeds.
                _appConfigSnapshot = OptionsSettingsComparer.CloneForEdit(previous);

                var hotKeyChanged = (_appConfigSnapshot.MainWindowHotKeyEnabled != false) != form.MainWindowHotKeyEnabled ||
                    MainWindowHotKeyConfig.NormalizeModifiers(_appConfigSnapshot.MainWindowHotKeyModifiers) != form.MainWindowHotKeyModifiers ||
                    MainWindowHotKeyConfig.NormalizeVirtualKey(_appConfigSnapshot.MainWindowHotKeyVirtualKey) != form.MainWindowHotKeyVirtualKey;
                updated = ApplyOptionsFormLocalSettings(form) || hotKeyChanged;
                Action persist = () =>
                {
                    if (!SaveAppConfig())
                    {
                        throw new InvalidOperationException(UiLocalization.Text(
                            "MainForm.Status.SaveConfigFailedPrefix", "Save config failed: "));
                    }
                };
                if (hotKeyChanged)
                {
                    if (!TryUpdateMainWindowHotKey(form.MainWindowHotKeyEnabled,
                        form.MainWindowHotKeyModifiers, form.MainWindowHotKeyVirtualKey, persist, out error))
                    {
                        _appConfigSnapshot = previous;
                        updated = false;
                        return false;
                    }
                }
                else if (updated)
                {
                    persist();
                }
                else
                {
                    _appConfigSnapshot = previous;
                }

                return true;
            }
            catch (Exception ex)
            {
                _appConfigSnapshot = previous;
                updated = false;
                error = ex.Message;
                return false;
            }
        }

        private bool ApplyOptionsFormLocalSettings(OptionsForm form)
        {
            var updated = false;
            var nextThemePreference = UiThemePreference.Normalize(form.UiThemePreference);
            var nextLanguagePreference = UiLocalization.NormalizePreference(form.UiLanguagePreference);
            var themeChanged = !string.Equals(GetConfiguredUiThemePreference(), nextThemePreference, StringComparison.OrdinalIgnoreCase);
            var languageChanged = !string.Equals(GetConfiguredUiLanguagePreference(), nextLanguagePreference, StringComparison.OrdinalIgnoreCase);

            if (_appConfigSnapshot == null)
            {
                _appConfigSnapshot = new AppConfigSnapshot();
            }

            if (form.BrowserControlEnabled.HasValue && _appConfigSnapshot.BrowserControlEnabled != form.BrowserControlEnabled)
            {
                _appConfigSnapshot.BrowserControlEnabled = form.BrowserControlEnabled;
                updated = true;
            }

            if (_appConfigSnapshot.UiFontScalePercent != form.UiFontScalePercent)
            {
                _appConfigSnapshot.UiFontScalePercent = form.UiFontScalePercent;
                updated = true;
            }

            if (themeChanged)
            {
                _appConfigSnapshot.UiThemePreference = nextThemePreference;
                updated = true;
            }

            if (languageChanged)
            {
                _appConfigSnapshot.UiLanguagePreference = nextLanguagePreference;
                updated = true;
            }

            if (_appConfigSnapshot.TurnCompletedNotificationMode != form.TurnCompletedNotificationMode)
            {
                _appConfigSnapshot.TurnCompletedNotificationMode = form.TurnCompletedNotificationMode;
                updated = true;
            }

            if (_appConfigSnapshot.SubAgentTurnCompletedNotificationMode != form.SubAgentTurnCompletedNotificationMode)
            {
                _appConfigSnapshot.SubAgentTurnCompletedNotificationMode = form.SubAgentTurnCompletedNotificationMode;
                updated = true;
            }

            if (_appConfigSnapshot.ApprovalRequestNotificationMode != form.ApprovalRequestNotificationMode)
            {
                _appConfigSnapshot.ApprovalRequestNotificationMode = form.ApprovalRequestNotificationMode;
                updated = true;
            }

            if (_appConfigSnapshot.SendMessageSoundEnabled != form.SendMessageSoundEnabled)
            {
                _appConfigSnapshot.SendMessageSoundEnabled = form.SendMessageSoundEnabled;
                updated = true;
            }

            if (_appConfigSnapshot.CloseSessionWorkbenchOnEscape != form.CloseSessionWorkbenchOnEscape)
            {
                _appConfigSnapshot.CloseSessionWorkbenchOnEscape = form.CloseSessionWorkbenchOnEscape;
                updated = true;
            }

            var nextActiveTurnFollowUpMode = ActiveTurnFollowUpMode.Normalize(form.ActiveTurnFollowUpMode);
            if (!string.Equals(
                    ActiveTurnFollowUpMode.Normalize(_appConfigSnapshot.ActiveTurnFollowUpMode),
                    nextActiveTurnFollowUpMode,
                    StringComparison.OrdinalIgnoreCase))
            {
                _appConfigSnapshot.ActiveTurnFollowUpMode = nextActiveTurnFollowUpMode;
                updated = true;
            }

            var nextSessionListDisplayOrder = SessionListDisplayOrder.Normalize(form.SessionListDisplayOrder);
            if (SessionListDisplayOrder.Normalize(_appConfigSnapshot.SessionListDisplayOrder) != nextSessionListDisplayOrder)
            {
                _appConfigSnapshot.SessionListDisplayOrder = nextSessionListDisplayOrder;
                updated = true;
            }

            var nextMessageDetailPreviewMode = MessageDetailPreviewMode.Normalize(form.MessageDetailPreviewMode);
            if (!string.Equals(
                    MessageDetailPreviewMode.Normalize(_appConfigSnapshot.MessageDetailPreviewMode),
                    nextMessageDetailPreviewMode,
                    StringComparison.OrdinalIgnoreCase))
            {
                _appConfigSnapshot.MessageDetailPreviewMode = nextMessageDetailPreviewMode;
                updated = true;
            }

            var nextSendMessageShortcutMode = SendMessageShortcutMode.Normalize(form.SendMessageShortcutMode);
            if (!string.Equals(
                    SendMessageShortcutMode.Normalize(_appConfigSnapshot.SendMessageShortcutMode),
                    nextSendMessageShortcutMode,
                    StringComparison.OrdinalIgnoreCase))
            {
                _appConfigSnapshot.SendMessageShortcutMode = nextSendMessageShortcutMode;
                updated = true;
            }

            var nextTextFileOpenMode = TextFileMode.Normalize(form.TextFileOpenMode);
            if (!string.Equals(
                    TextFileMode.Normalize(_appConfigSnapshot.TextFileOpenMode),
                    nextTextFileOpenMode,
                    StringComparison.OrdinalIgnoreCase))
            {
                _appConfigSnapshot.TextFileOpenMode = nextTextFileOpenMode;
                updated = true;
            }

            if (!string.Equals(
                    NormalizeOptionalText(_appConfigSnapshot.TextFileExternalEditorPath),
                    NormalizeOptionalText(form.TextFileExternalEditorPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                _appConfigSnapshot.TextFileExternalEditorPath = form.TextFileExternalEditorPath;
                updated = true;
            }

            if (!string.Equals(
                    NormalizeOptionalText(_appConfigSnapshot.TextFileExternalEditorArguments),
                    NormalizeOptionalText(form.TextFileExternalEditorArguments),
                    StringComparison.Ordinal))
            {
                _appConfigSnapshot.TextFileExternalEditorArguments = form.TextFileExternalEditorArguments;
                updated = true;
            }

            if (_appConfigSnapshot.ScreenReaderProvider != form.ScreenReaderProvider)
            {
                _appConfigSnapshot.ScreenReaderProvider = form.ScreenReaderProvider;
                updated = true;
            }

            if (_appConfigSnapshot.EnableAutomaticChatReading != form.EnableAutomaticChatReading)
            {
                _appConfigSnapshot.EnableAutomaticChatReading = form.EnableAutomaticChatReading;
                updated = true;
            }

            if (_appConfigSnapshot.ManualBrowseUseReaderMainChannel != form.ManualBrowseUseReaderMainChannel)
            {
                _appConfigSnapshot.ManualBrowseUseReaderMainChannel = form.ManualBrowseUseReaderMainChannel;
                updated = true;
            }

            if (!string.Equals(
                    NormalizeOptionalText(_appConfigSnapshot.ScreenReaderIndependentChannelName),
                    NormalizeOptionalText(form.ScreenReaderIndependentChannelName),
                    StringComparison.Ordinal))
            {
                _appConfigSnapshot.ScreenReaderIndependentChannelName = form.ScreenReaderIndependentChannelName;
                updated = true;
            }

            if (_appConfigSnapshot.OfficeShowActivityPane != form.OfficeShowActivityPane)
            {
                _appConfigSnapshot.OfficeShowActivityPane = form.OfficeShowActivityPane;
                updated = true;
            }

            updated |= OptionsSettingsComparer.ApplyCustomApprovalChanges(
                _appConfigSnapshot, form.InitialCustomApprovalSettings, form.CustomApprovalSettings);

            if (form.VoiceChat != null && !VoiceChatPreferences.AreEquivalent(_appConfigSnapshot.VoiceChat, form.VoiceChat))
            {
                _appConfigSnapshot.VoiceChat = form.VoiceChat;
                updated = true;
            }

            return updated;
        }

        private TextFileOpenPreference BuildTextFileOpenPreference()
        {
            if (_appConfigSnapshot == null)
            {
                LoadAppConfig();
            }

            var snapshot = _appConfigSnapshot ?? new AppConfigSnapshot();
            return TextFileOpenPreferenceComposer.FromSnapshot(snapshot);
        }
    }
}
