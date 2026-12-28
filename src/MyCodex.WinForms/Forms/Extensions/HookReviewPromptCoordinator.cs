using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Services;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    /// <summary>
    /// Checks for hooks that need review at connect, thread start, and window activation, and prompts once per
    /// exact set of key and hash. In the background it only announces; the dialog opens when the window is active.
    /// </summary>
    internal sealed class HookReviewPromptCoordinator
    {
        // Activation fires often; a repeated discovery within this window adds nothing.
        private static readonly TimeSpan ActivationCheckInterval = TimeSpan.FromSeconds(15);

        private readonly Form _owner;
        private readonly Func<HookManagementService> _createService;
        private readonly Func<string> _getWorkspacePath;
        private readonly Func<string> _getThreadId;
        private readonly Action<string> _announce;
        private readonly HookReviewPromptState _state = new HookReviewPromptState();
        private readonly HookReviewPromptState _projectPrompts = new HookReviewPromptState();
        private bool _openManagementRequested;
        private bool _creatingSession;

        public async Task DuringSessionCreationAsync(Func<Task> create)
        {
            if (_creatingSession) return;
            _creatingSession = true;
            try { await create(); }
            finally
            {
                _creatingSession = false;
                _ = CheckAsync(true);
            }
        }
        private DateTime _lastCheckUtc = DateTime.MinValue;
        private bool _isChecking;
        private bool _recheckRequested;

        public HookReviewPromptCoordinator(
            Form owner,
            Func<HookManagementService> createService,
            Func<string> getWorkspacePath,
            Func<string> getThreadId,
            Action<string> announce)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _createService = createService ?? throw new ArgumentNullException(nameof(createService));
            _getWorkspacePath = getWorkspacePath ?? throw new ArgumentNullException(nameof(getWorkspacePath));
            _getThreadId = getThreadId ?? throw new ArgumentNullException(nameof(getThreadId));
            _announce = announce ?? throw new ArgumentNullException(nameof(announce));
        }

        public Task CheckAfterConnectAsync()
        {
            _state.ResetThreadViews();
            return CheckAsync(true);
        }

        /// <summary>Called whenever the main window redraws its header; checks only when the workspace or session changed.</summary>
        public void NotifyContextChanged()
        {
            if (_state.EnterContext(_getWorkspacePath(), _getThreadId()))
            {
                _ = CheckAsync(true);
            }
        }

        public async void NotifyTurnStarted(string threadId)
        {
            if (_state.NeedsThreadViewCheck(threadId, _getThreadId()) && await CheckAsync(true))
            {
                _state.MarkThreadViewChecked(threadId);
            }
        }

        /// <summary>
        /// Activation checks are throttled unless a prompt is waiting for the window to come forward. A forced check
        /// that arrives while another runs is queued, so a context change is never lost. True when the list was read.
        /// </summary>
        public async Task<bool> CheckAsync(bool force)
        {
            if (_creatingSession || _owner.IsDisposed) return false;
            if (_isChecking)
            {
                _recheckRequested |= force;
                return false;
            }

            if (!force && !_state.HasDeferredPrompt && !_projectPrompts.HasDeferredPrompt && DateTime.UtcNow - _lastCheckUtc < ActivationCheckInterval)
            {
                return false;
            }

            _isChecking = true;
            try
            {
                _lastCheckUtc = DateTime.UtcNow;
                var workspacePath = _getWorkspacePath();
                var threadId = _getThreadId();
                var service = _createService();
                var manual = _openManagementRequested;
                _openManagementRequested = false;
                var reviewThread = threadId;
                var projectConfig = await ReadProjectAsync(service, workspacePath);
                var project = manual ? projectConfig?.ProjectToTrust : projectConfig?.UntrustedProjectPath;
                if (!manual && projectConfig?.ProjectExplicitlyUntrusted == true) project = null;
                if (!IsCurrentContext(workspacePath, threadId)) return false;
                var canShow = CanShowDialog();
                var projectDecision = _projectPrompts.Decide(project, canShow);
                var showProject = projectDecision == HookReviewPromptDecision.Show || (manual && canShow && project != null);
                if (showProject || projectDecision == HookReviewPromptDecision.Announce)
                    _announce(ProjectTrustForm.Question(project));
                if (showProject)
                {
                    using (var form = new ProjectTrustForm(project))
                    {
                        if (form.ShowDialog(_owner) == DialogResult.OK && IsCurrentContext(workspacePath, threadId) &&
                            await SaveProjectTrustAsync(service, workspacePath, project))
                        {
                            // A loaded thread can retain its previous configuration. Review the reloaded workspace.
                            reviewThread = null;
                        }
                    }
                }

                if (!IsCurrentContext(workspacePath, threadId)) return false;
                if (manual)
                {
                    OpenManagement(service, workspacePath, reviewThread);
                    return true;
                }
                var pending = HookReviewPromptState.GetPending(await service.ListAsync(workspacePath, reviewThread));
                if (!IsCurrentContext(workspacePath, threadId)) return false;

                var decision = _state.Decide(HookReviewPromptState.GetSignature(pending), CanShowDialog());
                if (decision != HookReviewPromptDecision.None)
                {
                    // Like other dialog requests: the sound always, speech only while this target is in the background.
                    _announce(string.Format(
                        CultureInfo.CurrentCulture,
                        UiLocalization.Text("HookReviewForm.Notice.Pending", "{0} hooks need review and will not run until trusted."),
                        pending.Count));
                }

                if (decision == HookReviewPromptDecision.Show)
                {
                    bool openManagement;
                    using (var form = new HookReviewForm(service, workspacePath, reviewThread, pending))
                    {
                        form.ShowDialog(_owner);
                        openManagement = form.OpenManagementRequested;
                    }

                    if (openManagement)
                    {
                        OpenManagement(service, workspacePath, reviewThread);
                    }
                }

                return true;
            }
            catch (Exception)
            {
                // Runtimes without hooks/list, or a dropped connection, simply mean no prompt; management still reports errors.
                return false;
            }
            finally
            {
                _isChecking = false;
                if (_recheckRequested)
                {
                    _recheckRequested = false;
                    _ = CheckAsync(true);
                }
            }
        }

        private bool IsCurrentContext(string workspacePath, string threadId)
        {
            return !_creatingSession && !_owner.IsDisposed &&
                string.Equals(workspacePath, _getWorkspacePath(), StringComparison.Ordinal) &&
                string.Equals(threadId, _getThreadId(), StringComparison.Ordinal);
        }

        private static async Task<AppServerConfigSnapshot> ReadProjectAsync(HookManagementService service, string workspacePath)
        {
            try { return await service.GetProjectConfigAsync(workspacePath); }
            catch (Exception) { return null; } // Hook review still works with runtimes lacking config layers.
        }

        public async Task<string> GetNewSessionProjectAsync(string workspacePath)
        {
            var config = await ReadProjectAsync(_createService(), workspacePath);
            var path = config?.ProjectToTrust;
            return path != null && !config.ProjectExplicitlyUntrusted && !_projectPrompts.WasHandled(path) ? path : null;
        }

        public async Task CompleteNewSessionChoiceAsync(string workspacePath, string project, bool trust)
        {
            if (project == null) return;
            if (!trust || await SaveProjectTrustAsync(_createService(), workspacePath, project))
                _projectPrompts.Decide(project, true);
        }

        public async Task TrustSelectedFolderAsync(string workspacePath)
        {
            var service = _createService();
            var config = await ReadProjectAsync(service, workspacePath);
            var project = config?.ProjectToTrust;
            if (project == null || config.ProjectExplicitlyUntrusted ||
                !string.Equals(workspacePath, _getWorkspacePath(), StringComparison.Ordinal)) return;
            if (!config.TrustMatchesRequestedWorkspace)
            {
                // A selected subfolder does not authorize trusting the entire repository.
                var decision = _projectPrompts.Decide(project, CanShowDialog());
                if (decision != HookReviewPromptDecision.None) _announce(ProjectTrustForm.Question(project));
                if (decision != HookReviewPromptDecision.Show) return;
                using (var form = new ProjectTrustForm(project))
                    if (form.ShowDialog(_owner) != DialogResult.OK) return;
            }
            await SaveProjectTrustAsync(service, workspacePath, project, config.TrustMatchesRequestedWorkspace);
        }

        private async Task<bool> SaveProjectTrustAsync(HookManagementService service, string workspacePath, string project,
            bool selectedFolderOnly = false)
        {
            string details = null;
            try
            {
                if (await service.TrustProjectAsync(workspacePath, project, selectedFolderOnly)) return true;
            }
            catch (Exception ex) { details = ex.Message; }
            var message = UiLocalization.Text("ProjectTrust.SaveFailed", "Project trust could not be confirmed. You can retry in Hooks Management.");
            if (!_owner.IsDisposed)
                MessageBox.Show(_owner, details == null ? message : message + Environment.NewLine + details,
                    ProjectTrustForm.TitleText, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        public Task OpenManagementAsync()
        {
            _openManagementRequested = true;
            return CheckAsync(true);
        }

        private void OpenManagement(HookManagementService service, string workspacePath, string threadId)
        {
            using (var form = new HooksManagementForm(service, workspacePath, threadId))
            {
                form.ShowDialog(_owner);
            }
        }

        /// <summary>Only an active, enabled main window may open the dialog; otherwise another dialog or app has the user.</summary>
        private bool CanShowDialog()
        {
            return _owner.Visible && _owner.CanFocus && Form.ActiveForm == _owner &&
                ForegroundApplicationWindow.BelongsToCurrentProcess();
        }
    }
}
