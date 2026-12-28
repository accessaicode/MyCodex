using System;
using MyCodex.Application.DTOs;
using MyCodex.Shared.Helpers;

namespace MyCodex.Application.Services
{
    public sealed class AppServerPluginIdentity
    {
        private AppServerPluginIdentity(string pluginName, string marketplaceName)
        {
            PluginName = pluginName;
            MarketplaceName = marketplaceName;
        }

        public string PluginName { get; private set; }

        public string MarketplaceName { get; private set; }

        public string Key
        {
            get { return PluginName + "@" + MarketplaceName; }
        }

        public static AppServerPluginIdentity FromSummary(AppServerPluginSummary plugin)
        {
            if (plugin == null)
            {
                return null;
            }

            var pluginName = TextValueHelper.TrimToNull(plugin.RemotePluginId) ?? TextValueHelper.TrimToNull(plugin.Name);
            var marketplaceName = TextValueHelper.TrimToNull(plugin.MarketplaceId);
            ParseQualifiedKey(plugin.PluginId, ref pluginName, ref marketplaceName);
            return Create(pluginName, marketplaceName);
        }

        public static AppServerPluginIdentity Create(string pluginName, string marketplaceName)
        {
            pluginName = TextValueHelper.TrimToNull(pluginName);
            marketplaceName = TextValueHelper.TrimToNull(marketplaceName);
            ParseQualifiedKey(pluginName, ref pluginName, ref marketplaceName);
            return string.IsNullOrWhiteSpace(pluginName) || string.IsNullOrWhiteSpace(marketplaceName)
                ? null
                : new AppServerPluginIdentity(pluginName, marketplaceName);
        }

        // A plugin ID is "name@marketplace"; the last '@' separates them so scoped names such as
        // "@scope/pkg@market" keep their leading '@'.
        public static string GetBaseName(string pluginId)
        {
            var text = TextValueHelper.TrimToNull(pluginId);
            if (text == null)
            {
                return null;
            }

            var separatorIndex = text.LastIndexOf('@');
            return separatorIndex > 0 ? text.Substring(0, separatorIndex) : text;
        }

        public static bool HasMarketplaceQualifier(string pluginId)
        {
            var text = TextValueHelper.TrimToNull(pluginId);
            var separatorIndex = text == null ? -1 : text.LastIndexOf('@');
            return separatorIndex > 0 && separatorIndex < text.Length - 1;
        }

        private static void ParseQualifiedKey(string key, ref string pluginName, ref string marketplaceName)
        {
            key = TextValueHelper.TrimToNull(key);
            var separatorIndex = string.IsNullOrWhiteSpace(key) ? -1 : key.LastIndexOf('@');
            if (separatorIndex <= 0 || separatorIndex >= key.Length - 1)
            {
                return;
            }

            pluginName = key.Substring(0, separatorIndex);
            marketplaceName = key.Substring(separatorIndex + 1);
        }
    }
}
