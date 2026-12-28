using System;
using System.Collections.Generic;
using MyCodex.Application.DTOs;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerMcpResourceMapper
    {
        internal static AppServerMcpResourceReadResult BuildReadResult(IDictionary<string, object> result)
        {
            var readResult = new AppServerMcpResourceReadResult();
            foreach (var item in AppServerJsonValueReader.GetArray(result, "contents"))
            {
                var content = item as IDictionary<string, object>;
                if (content == null)
                {
                    continue;
                }

                var uri = AppServerJsonValueReader.GetString(content, "uri");
                if (string.IsNullOrWhiteSpace(uri))
                {
                    continue;
                }

                readResult.Contents.Add(new AppServerMcpResourceContent
                {
                    Uri = uri,
                    MimeType = AppServerJsonValueReader.GetString(content, "mimeType"),
                    Text = AppServerJsonValueReader.GetString(content, "text"),
                    Blob = AppServerJsonValueReader.GetString(content, "blob"),
                    MetaSummary = BuildMetaSummary(content)
                });
            }

            return readResult;
        }

        private static string BuildMetaSummary(IDictionary<string, object> content)
        {
            object meta;
            if (content == null || !content.TryGetValue("_meta", out meta) || meta == null)
            {
                return null;
            }

            return AppServerJsonValue.CreateSerializer().Serialize(meta);
        }
    }
}
