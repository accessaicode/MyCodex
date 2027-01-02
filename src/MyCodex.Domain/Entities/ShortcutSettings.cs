using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace MyCodex.Domain.Entities
{
    [DataContract]
    public sealed class ShortcutSettings
    {
        [DataMember] public int Version { get; set; } = 1;
        [DataMember] public long Revision { get; set; }
        [DataMember] public Guid WriteId { get; set; }
        [DataMember] public List<ShortcutProfile> Profiles { get; set; } =
            new List<ShortcutProfile> { new ShortcutProfile { Id = "default", Name = string.Empty } };
        [DataMember] public Dictionary<string, TargetShortcuts> Targets { get; set; } =
            new Dictionary<string, TargetShortcuts>();
    }

    [DataContract]
    public sealed class ShortcutProfile
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public Dictionary<string, int> Keys { get; set; } = new Dictionary<string, int>();
    }

    [DataContract]
    public sealed class TargetShortcuts
    {
        [DataMember] public string Profile { get; set; } = "default";
        [DataMember] public Dictionary<string, int> Overrides { get; set; } = new Dictionary<string, int>();
    }
}
