using System;
using System.Collections.Generic;

namespace MyCodex.Infrastructure.AppServer
{
    public static class AppServerDynamicToolResponseMapper
    {
        /// <summary>Builds the item/tool/call reply for a tool MyCodex does not provide.</summary>
        public static IDictionary<string, object> BuildUnsupported(IDictionary<string, object> parameters)
        {
            var name = AppServerJsonValueReader.GetString(parameters, "tool") ?? string.Empty;
            var toolNamespace = AppServerJsonValueReader.GetString(parameters, "namespace");
            if (!string.IsNullOrWhiteSpace(toolNamespace))
            {
                name = toolNamespace + "/" + name;
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "success", false },
                {
                    "contentItems",
                    new object[]
                    {
                        new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            { "type", "inputText" },
                            { "text", "MyCodex does not provide this dynamic tool: " + name }
                        }
                    }
                }
            };
        }
    }
}
