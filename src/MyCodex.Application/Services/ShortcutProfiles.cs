using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MyCodex.Domain.Entities;
using MyCodex.Shared.Helpers;

namespace MyCodex.Application.Services
{
    public sealed class ShortcutProfiles
    {
        public ShortcutSettings Settings { get; }

        public ShortcutProfiles(ShortcutSettings settings)
        {
            Validate(settings);
            Settings = settings;
        }

        public static void Validate(ShortcutSettings settings)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (settings == null || settings.Version != 1 || settings.Revision < 0 ||
                settings.Profiles == null || settings.Targets == null ||
                settings.Profiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Id) || !ids.Add(p.Id)
                    || p.Keys == null || (p.Id != "default" && !IsValidName(p.Name))) ||
                !ids.Contains("default") ||
                settings.Targets.Any(t => string.IsNullOrWhiteSpace(t.Key) || t.Value?.Overrides == null ||
                    !ids.Contains(t.Value.Profile)))
                throw new InvalidDataException("Invalid shortcut settings.");
        }

        public static bool IsValidName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.Length <= 64 && !name.Any(char.IsControl);
        }

        public ShortcutProfile Assigned(string target)
        {
            string id = Settings.Targets.TryGetValue(target, out var current) ? current.Profile : "default";
            return Settings.Profiles.Single(p => p.Id == id);
        }

        private TargetShortcuts ForTarget(string target)
        {
            if (!Settings.Targets.TryGetValue(target, out var current))
                Settings.Targets.Add(target, current = new TargetShortcuts());
            return current;
        }

        public void Select(string target, string profileId)
        {
            if (!Settings.Profiles.Any(p => p.Id == profileId)) throw new ArgumentException(nameof(profileId));
            ForTarget(target).Profile = profileId;
        }

        public Dictionary<string, int> Overrides(string target)
        {
            return ForTarget(target).Overrides;
        }

        // Absence means inherit. A zero is an explicit unbinding and must survive profile edits.
        public Dictionary<string, int> Effective(string target)
        {
            var keys = new Dictionary<string, int>(Assigned(target).Keys);
            if (Settings.Targets.TryGetValue(target, out var local))
                foreach (var pair in local.Overrides) keys[pair.Key] = pair.Value;
            return keys;
        }

        public ShortcutProfile Add(string name)
        {
            var item = new ShortcutProfile { Id = Guid.NewGuid().ToString("N") };
            Rename(item, name);
            Settings.Profiles.Add(item);
            return item;
        }

        public void Rename(ShortcutProfile profile, string name)
        {
            name = TextValueHelper.TrimToNull(name);
            if (profile.Id == "default" || !IsValidName(name) || Settings.Profiles.Any(p =>
                p != profile && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(nameof(name));
            profile.Name = name;
        }
    }
}
