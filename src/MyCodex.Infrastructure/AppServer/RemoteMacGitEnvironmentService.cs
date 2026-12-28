using System;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.AppServer
{
    public sealed class RemoteMacGitEnvironmentService : IGitEnvironmentService
    {
        private readonly UnixGitEnvironmentService _core;

        public RemoteMacGitEnvironmentService(RemoteMacSshConfigSnapshot config)
            : this(config, new RemoteSshCommandExecutor())
        {
        }

        internal RemoteMacGitEnvironmentService(RemoteMacSshConfigSnapshot config, IRemoteSshCommandExecutor executor)
        {
            if (executor == null)
            {
                throw new ArgumentNullException(nameof(executor));
            }

            _core = new UnixGitEnvironmentService(
                UnixCommandInvokers.ForRemoteCancellable(config ?? new RemoteMacSshConfigSnapshot(), executor),
                "mycodex-remote",
                12000);
        }

        public Task<GitEnvironmentSnapshot> ReadStatusAsync(CancellationToken cancellationToken)
        {
            return _core.ReadStatusAsync(
                SharedLocalization.Text("GitEnvironmentService.Runtime.RemoteUnixSsh", "Remote Unix SSH"),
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
