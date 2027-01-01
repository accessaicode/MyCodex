using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace MyCodex.WinForms.Forms
{
    // The portable format deliberately has no profile names, target IDs or application settings.
    [DataContract]
    internal sealed class ShortcutExchange
    {
        [DataMember(IsRequired = true)] public int Version = 1;
        [DataMember(IsRequired = true)] public Dictionary<string, int> Keys;

        private static DataContractJsonSerializer Serializer()
        {
            return new DataContractJsonSerializer(typeof(ShortcutExchange),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true, MaxItemsInObjectGraph = 10000 });
        }

        internal static byte[] Export(ShortcutCatalog catalog, Dictionary<string, int> keys)
        {
            if (!catalog.Valid(keys)) throw new InvalidDataException();
            using (var stream = new MemoryStream())
            {
                Serializer().WriteObject(stream, new ShortcutExchange { Keys = keys });
                return stream.ToArray();
            }
        }

        internal static Dictionary<string, int> Import(ShortcutCatalog catalog, Stream stream)
        {
            if (stream.Length > 256 * 1024) throw new InvalidDataException();
            try
            {
                var profile = Serializer().ReadObject(stream) as ShortcutExchange;
                if (profile?.Version != 1 || !catalog.Valid(profile.Keys)) throw new InvalidDataException();
                return profile.Keys;
            }
            catch (Exception ex) when (ex is SerializationException || ex is XmlException || ex is ArgumentException ||
                ex is FormatException || ex is OverflowException)
            {
                throw new InvalidDataException("Invalid shortcut profile.", ex);
            }
        }
    }
}
