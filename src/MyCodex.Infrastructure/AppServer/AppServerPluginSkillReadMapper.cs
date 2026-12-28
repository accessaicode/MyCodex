using System.Collections.Generic;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Helpers;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerPluginSkillReadMapper
    {
        public static AppServerPluginSkillReadResult BuildResult(IDictionary<string, object> result)
        {
            var skill = AppServerJsonValueReader.GetDictionary(result, "skill");
            var source = skill.Count == 0 ? result : skill;
            return new AppServerPluginSkillReadResult
            {
                SkillName = TextValueHelper.TrimToEmpty(GetFirstNonEmptyString(source, "skillName", "name", "id")),
                Markdown = TextValueHelper.TrimToEmpty(GetFirstNonEmptyString(source, "contents", "markdown", "content", "text", "description")),
                SourceLabel = TextValueHelper.TrimToEmpty(GetFirstNonEmptyString(source, "sourceLabel", "marketplaceName", "source"))
            };
        }

        private static string GetFirstNonEmptyString(IDictionary<string, object> source, params string[] keys)
        {
            return AppServerJsonValueReader.GetFirstNonEmptyString(source, keys)?.Trim();
        }
    }
}
