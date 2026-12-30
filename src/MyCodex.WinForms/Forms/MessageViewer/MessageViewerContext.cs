using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageViewerContext
    {
        private readonly AppServerFileWindowRuntimeScope _scope;
        private readonly Func<bool> _current;
        private readonly IAppServerClient _client;
        internal IConfigurableScreenReaderService Speech { get; }
        internal IAppServerCommandClient Commands => _client;
        internal string Directory { get; }
        internal string Target { get; }
        internal string Shell { get; }
        internal ApprovalMode Approval { get; }
        internal bool CanRun => _client != null && !string.IsNullOrWhiteSpace(Directory) && _current();

        internal MessageViewerContext(IAppServerClient client, IConfigurableScreenReaderService speech, WorkspaceInfo workspace,
            AppServerFileWindowRuntimeScope scope, Func<AppServerFileWindowRuntimeScope> currentScope,
            Func<ApprovalMode> approval, string target, string windowsShell)
        {
            _client = client;
            Speech = speech;
            Directory = workspace?.RootPath;
            Target = target;
            _scope = scope;
            Approval = approval();
            _current = () => AppServerFileWindowManager.RuntimeScopesMatch(scope, currentScope()) &&
                string.Equals(Directory, workspace?.RootPath, StringComparison.Ordinal) && Approval == approval();
            windowsShell = WindowsShellPreferences.Normalize(windowsShell);
            Shell = IsUnix ? UiLocalization.Text("MessageText.UnixShell", "Target shell") :
                windowsShell == WindowsShellPreferences.PowerShell7 ? "pwsh.exe" :
                windowsShell == WindowsShellPreferences.WindowsPowerShell ? "powershell.exe" : "cmd.exe";
        }

        private bool IsUnix => string.Equals(_scope.RuntimeSource, CodexRuntimeSources.Wsl, StringComparison.OrdinalIgnoreCase) ||
            CodexRuntimeSources.IsRemoteUnixSsh(_scope.RuntimeSource);

        internal string Resolve(string value)
        {
            string path = MessageReference.Resolve(value, Directory, IsUnix);
            if (path == null && string.Equals(_scope.RuntimeSource, CodexRuntimeSources.Wsl, StringComparison.OrdinalIgnoreCase))
                path = MessageReference.Resolve(value, Directory, false);
            return path;
        }

        internal async Task<byte[]> ReadImageAsync(string path, CancellationToken cancellation)
        {
            if (!_current()) throw new InvalidOperationException();
            if (AppServerFileWindowLocalPathPolicy.TryGetLocalWindowsFilePath(_scope, path, out var local))
                return await MessageImageLoader.ReadLocalAsync(local, cancellation);
            if (!IsUnix || _client == null) throw new InvalidOperationException();
            var result = await _client.ReadFileAsync(path);
            cancellation.ThrowIfCancellationRequested();
            if (!_current()) throw new InvalidOperationException();
            return MessageImageLoader.DecodeBase64(result?.DataBase64);
        }

        internal async Task<bool> LocateAsync(Form owner, string value)
        {
            string path = Resolve(value);
            if (path == null || !_current()) return false;
            if (AppServerFileWindowLocalPathPolicy.TryGetLocalWindowsFilePath(_scope, path, out var local))
                return WindowsMessageFileLocator.Reveal(local);
            if (!IsUnix || _client == null) return false;
            var metadata = await _client.GetMetadataAsync(path);
            if (metadata == null || owner.IsDisposed || !_current() || (!metadata.IsDirectory && !metadata.IsFile)) return false;

            int split = path.LastIndexOf('/');
            var directory = metadata.IsDirectory ? path : split == 0 ? "/" : path.Substring(0, split);
            using (var browser = new AppServerFileBrowserForm(_client, directory, null, null))
            {
                if (!metadata.IsDirectory) browser.InitialChildName = path.Substring(split + 1);
                browser.ShowDialog(owner);
            }
            return true;
        }
    }
}
