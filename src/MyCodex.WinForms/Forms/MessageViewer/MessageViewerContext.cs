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

namespace MyCodex.WinForms.Forms
{
    internal sealed class MessageViewerContext
    {
        private readonly AppServerFileWindowRuntimeScope _scope;
        private readonly Func<bool> _current;
        private readonly IAppServerClient _client;
        private readonly Action<string> _announce;
        internal IConfigurableScreenReaderService Speech { get; }
        internal IAppServerCommandClient Commands => _client;
        internal string Directory { get; }
        internal string Target { get; }
        internal string Shell { get; }
        internal ApprovalMode Approval { get; }
        internal bool CanRun => _client != null && !string.IsNullOrWhiteSpace(Directory) && _current();

        internal MessageViewerContext(IAppServerClient client, IConfigurableScreenReaderService speech, WorkspaceInfo workspace,
            AppServerFileWindowRuntimeScope scope, Func<AppServerFileWindowRuntimeScope> currentScope,
            Func<ApprovalMode> approval, string target, Func<AppConfigSnapshot> config, Action<string> announce = null)
        {
            _client = client;
            _announce = announce;
            Speech = speech;
            Directory = workspace?.RootPath;
            Target = target;
            _scope = scope;
            Approval = approval();
            Shell = GetShell(config?.Invoke());
            _current = () => AppServerFileWindowManager.RuntimeScopesMatch(scope, currentScope()) &&
                string.Equals(Directory, workspace?.RootPath, StringComparison.Ordinal) && Approval == approval() &&
                string.Equals(Shell, GetShell(config?.Invoke()), StringComparison.Ordinal);
        }

        private string GetShell(AppConfigSnapshot config)
        {
            if (IsWsl) return config?.WslAppServer.ShellCommand ?? WslAppServerConfigSnapshot.DefaultShellCommand;
            if (IsUnix) return config?.GetSelectedRemoteUnixSshConfig()?.ShellCommand ?? RemoteMacSshConfigSnapshot.DefaultShellCommand;
            return config?.WindowsShellPreference == WindowsShellPreferences.PowerShell7 ? "pwsh.exe" :
                config?.WindowsShellPreference == WindowsShellPreferences.WindowsPowerShell ? "powershell.exe" : "cmd.exe";
        }

        private bool IsWsl => string.Equals(_scope.RuntimeSource, CodexRuntimeSources.Wsl, StringComparison.OrdinalIgnoreCase);
        internal bool IsUnix => IsWsl ||
            CodexRuntimeSources.IsRemoteUnixSsh(_scope.RuntimeSource);

        internal string Resolve(string value)
        {
            string path = MessageReference.Resolve(value, Directory, IsUnix);
            if (path == null && IsWsl)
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
            using (var browser = new AppServerFileBrowserForm(_client, directory, null, _announce))
            {
                if (!metadata.IsDirectory) browser.InitialChildName = path.Substring(split + 1);
                return browser.ShowDialog(owner) != DialogResult.Abort;
            }
        }
    }
}
