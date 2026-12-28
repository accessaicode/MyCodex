using System;
using System.Collections.Generic;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;

namespace MyCodex.Application.Services
{
    public sealed class RuntimeProfileService
    {
        public const string WindowsRuntimeProfileId = "windows";
        private const string WslRuntimeProfilePrefix = "wsl";
        private const string RemoteUnixRuntimeProfilePrefix = "remote-unix";

        public string GetCurrentRuntimeProfileId(AppConfigSnapshot appConfigSnapshot)
        {
            if (appConfigSnapshot != null &&
                string.Equals(appConfigSnapshot.CodexRuntimeSource, CodexRuntimeSources.Wsl, StringComparison.OrdinalIgnoreCase))
            {
                var wslConfig = appConfigSnapshot.WslAppServer ?? new WslAppServerConfigSnapshot();
                return string.Join(
                    "|",
                    new[]
                    {
                        WslRuntimeProfilePrefix,
                        NormalizeRuntimeProfilePart(wslConfig.DistributionName)
                    });
            }

            if (appConfigSnapshot != null &&
                CodexRuntimeSources.IsRemoteUnixSsh(appConfigSnapshot.CodexRuntimeSource))
            {
                var remoteProfile = appConfigSnapshot.GetSelectedRemoteUnixSshProfile();
                if (remoteProfile != null && !string.IsNullOrWhiteSpace(remoteProfile.Id))
                {
                    return string.Join(
                        "|",
                        new[]
                        {
                            RemoteUnixRuntimeProfilePrefix,
                            NormalizeRuntimeProfilePart(remoteProfile.Id)
                        });
                }

                var remoteConfig = appConfigSnapshot.GetSelectedRemoteUnixSshConfig() ?? new RemoteMacSshConfigSnapshot();
                return string.Join(
                    "|",
                    new[]
                    {
                        RemoteUnixRuntimeProfilePrefix,
                        NormalizeRuntimeProfilePart(remoteConfig.UserName),
                        NormalizeRuntimeProfilePart(remoteConfig.HostName),
                        NormalizeRuntimeProfilePart(remoteConfig.Port.ToString())
                    });
            }

            return WindowsRuntimeProfileId;
        }

        public string NormalizeRuntimeProfileId(string runtimeProfileId)
        {
            return string.IsNullOrWhiteSpace(runtimeProfileId)
                ? WindowsRuntimeProfileId
                : runtimeProfileId.Trim();
        }

        public bool IsSameRuntimeProfile(string left, string right)
        {
            return string.Equals(
                NormalizeRuntimeProfileId(left),
                NormalizeRuntimeProfileId(right),
                StringComparison.OrdinalIgnoreCase);
        }

        public static WslAppServerConfigSnapshot CloneWslAppServerConfig(WslAppServerConfigSnapshot config)
        {
            config = config ?? new WslAppServerConfigSnapshot();
            return new WslAppServerConfigSnapshot
            {
                DistributionName = config.DistributionName,
                CodexCommand = config.CodexCommand,
                ShellCommand = config.ShellCommand
            };
        }

        public static RemoteMacSshConfigSnapshot CloneRemoteMacSshConfig(RemoteMacSshConfigSnapshot config)
        {
            config = config ?? new RemoteMacSshConfigSnapshot();
            return new RemoteMacSshConfigSnapshot
            {
                HostName = config.HostName,
                Port = config.Port,
                UserName = config.UserName,
                AuthenticationMode = config.AuthenticationMode,
                PrivateKeyPath = config.PrivateKeyPath,
                ProtectedPassword = config.ProtectedPassword,
                HostKeyFingerprint = config.HostKeyFingerprint,
                PlinkExecutablePath = config.PlinkExecutablePath,
                ShellCommand = config.ShellCommand,
                CodexCommand = config.CodexCommand
            };
        }

        public static List<RemoteUnixSshProfileConfigSnapshot> CloneRemoteUnixProfiles(IList<RemoteUnixSshProfileConfigSnapshot> profiles)
        {
            var result = new List<RemoteUnixSshProfileConfigSnapshot>();
            if (profiles == null)
            {
                return result;
            }

            for (var i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                if (profile == null)
                {
                    continue;
                }

                result.Add(new RemoteUnixSshProfileConfigSnapshot
                {
                    Id = profile.Id,
                    Name = profile.Name,
                    Ssh = CloneRemoteMacSshConfig(profile.Ssh)
                });
            }

            return result;
        }

        private static string NormalizeRuntimeProfilePart(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? "-"
                : value.Trim().ToLowerInvariant();
        }

    }
}
