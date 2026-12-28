using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace MyCodex.Infrastructure.AppServer
{
    internal static class AppServerJsonValue
    {
        internal static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue
            };
        }

        internal static IDictionary<string, object> DeserializeDictionary(string json)
        {
            var serializer = CreateSerializer();
            var result = serializer.DeserializeObject(json) as IDictionary<string, object>;
            return result ?? new Dictionary<string, object>(StringComparer.Ordinal);
        }

        internal static void AddOptionalString(IDictionary<string, object> target, string key, string value)
        {
            if (target == null || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            target[key] = value;
        }
    }
}
