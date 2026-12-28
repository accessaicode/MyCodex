using System;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    public sealed class WslGitEnvironmentService : IGitEnvironmentService
    {
        private readonly UnixGitEnvironmentService _core;

        public WslGitEnvironmentService(WslAppServerConfigSnapshot config)
            : this(config, new WslCommandExecutor())
        {
        }

        internal WslGitEnvironmentService(WslAppServerConfigSnapshot config, IWslCommandExecutor executor)
        {
            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            _core = new UnixGitEnvironmentService(
                UnixCommandInvokers.ForWslCancellable(config ?? new WslAppServerConfigSnapshot(), executor),
                "mycodex-wsl",
                20000);
        }

        public Task<GitEnvironmentSnapshot> ReadStatusAsync(CancellationToken cancellationToken)
        {
            return _core.ReadStatusAsync(
                SharedLocalization.Text("GitEnvironmentService.Runtime.Wsl", "WSL"),
                cancellationToken);
        }

        public Task SetGlobalUserNameAsync(string value, CancellationToken cancellationToken)
        {
            return _core.SetGlobalConfigAsync("user.name", value, cancellationToken);
        }

        public Task SetGlobalUserEmailAsync(string value, CancellationToken cancellationToken)
        {
            return _core.SetGlobalConfigAsync("user.email", value, cancellationToken);
        }
    }
}
