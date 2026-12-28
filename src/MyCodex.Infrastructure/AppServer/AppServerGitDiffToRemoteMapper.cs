using System.Collections.Generic;
using MyCodex.Application.DTOs;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerGitDiffToRemoteMapper
    {
        internal static AppServerGitDiffToRemoteResult BuildResult(IDictionary<string, object> result)
        {
            return new AppServerGitDiffToRemoteResult
            {
                Sha = AppServerJsonValueReader.GetString(result, "sha") ?? string.Empty,
                Diff = AppServerJsonValueReader.GetString(result, "diff") ?? string.Empty
            };
        }
    }
}
