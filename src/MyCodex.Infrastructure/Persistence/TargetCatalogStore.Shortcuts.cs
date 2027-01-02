using System;
using System.IO;
using System.Runtime.Serialization;
using MyCodex.Shared.Constants;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;

namespace MyCodex.Infrastructure.Persistence
{
    public sealed partial class TargetCatalogStore
    {
        public string ShortcutFilePath => Path.Combine(_sharedRoot, "shortcuts.json");

        public ShortcutSettings LoadShortcuts()
        {
            return WithLock(ReadShortcuts);
        }

        public static void ExportShortcuts(string path, byte[] data)
        {
            AtomicFileWriter.Write(path, stream => stream.Write(data, 0, data.Length));
        }

        public void WithShortcuts(Action<ShortcutSettings> action)
        {
            WithLock(() => { action(ReadShortcuts()); return true; });
        }

        private ShortcutSettings ReadShortcuts()
        {
            string path = ShortcutFilePath;
            RejectReparsePath(path);
            RejectReparsePath(path + ".bak");
            if (!File.Exists(path))
            {
                if (!File.Exists(path + ".bak")) return new ShortcutSettings();
                var backup = Read<ShortcutSettings>(path + ".bak", ShortcutProfiles.Validate);
                WriteAtomic(path, backup);
                return backup;
            }
            return Read<ShortcutSettings>(path, value =>
            {
                try { ShortcutProfiles.Validate(value); }
                // Recover broken profiles from backup, but leave unknown file versions untouched.
                catch (InvalidDataException ex) when (value.Version == 1)
                {
                    throw new SerializationException(ex.Message, ex);
                }
            });
        }

        // All target processes edit the same profiles. Do not overwrite a newer edit from another window.
        public bool TrySaveShortcuts(ShortcutSettings settings, Action<string, int, int, int> validateTargetKeys = null)
        {
            ShortcutProfiles.Validate(settings);
            return WithLock(() =>
            {
                var current = ReadShortcuts();
                // A restored backup can reuse a revision held by an editor in another target.
                if (current.Revision != settings.Revision || current.WriteId != settings.WriteId) return false;
                if (validateTargetKeys != null)
                {
                    foreach (var target in ReadCatalog().Targets)
                    {
                        var paths = CreatePaths(target.Id);
                        RejectReparsePath(paths.GetConfigFilePath());
                        var config = new JsonAppConfigStore(paths).LoadFile(paths.GetConfigFilePath());
                        validateTargetKeys(target.Id, config.MainWindowHotKeyEnabled == false ? 0 :
                            MainWindowHotKeyConfig.NormalizeModifiers(config.MainWindowHotKeyModifiers),
                            MainWindowHotKeyConfig.NormalizeVirtualKey(config.MainWindowHotKeyVirtualKey),
                            VoiceChatPreferences.NormalizeTalkVirtualKey(config.VoiceChat.TalkVirtualKey));
                    }
                }
                settings.Revision = checked(settings.Revision + 1);
                try
                {
                    settings.WriteId = Guid.NewGuid();
                    WriteAtomic(ShortcutFilePath, settings);
                    return true;
                }
                catch
                {
                    settings.Revision = current.Revision;
                    settings.WriteId = current.WriteId;
                    throw;
                }
            });
        }
    }
}
