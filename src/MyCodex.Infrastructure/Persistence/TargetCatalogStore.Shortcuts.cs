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

        public void ExportShortcuts(string path, byte[] data)
        {
            var destination = Path.GetFullPath(path);
            if (string.Equals(destination, ShortcutFilePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(destination, ShortcutFilePath + ".bak", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot replace the active shortcut settings with a portable profile.");
            AtomicFileWriter.Write(destination, stream => stream.Write(data, 0, data.Length));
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
        public void ValidateShortcutKeys(Action<string, int, int, int> validate)
        {
            WithLock(() => { ValidateShortcutKeysCore(validate); return true; });
        }

        private void ValidateShortcutKeysCore(Action<string, int, int, int> validate)
        {
            foreach (var target in ReadCatalog().Targets)
            {
                var paths = CreatePaths(target.Id);
                var path = paths.GetConfigFilePath();
                RejectReparsePath(path);
                var store = new JsonAppConfigStore(paths);
                AppConfigSnapshot config;
                try { config = store.LoadFile(path); }
                catch (Exception ex) when (ex is SerializationException || ex is System.Xml.XmlException)
                {
                    // Validation must not repair another target's configuration.
                    RejectReparsePath(path + ".bak");
                    config = store.LoadFile(path + ".bak");
                }
                validate(target.Id, config.MainWindowHotKeyEnabled == false ? 0 :
                    MainWindowHotKeyConfig.NormalizeModifiers(config.MainWindowHotKeyModifiers),
                    MainWindowHotKeyConfig.NormalizeVirtualKey(config.MainWindowHotKeyVirtualKey),
                    VoiceChatPreferences.NormalizeTalkVirtualKey(config.VoiceChat.TalkVirtualKey));
            }
        }

        public bool TrySaveShortcuts(ShortcutSettings settings, Action<string, int, int, int> validateTargetKeys = null)
        {
            ShortcutProfiles.Validate(settings);
            return WithLock(() =>
            {
                var current = ReadShortcuts();
                // A restored backup can reuse a revision held by an editor in another target.
                if (current.Revision != settings.Revision || current.WriteId != settings.WriteId) return false;
                if (validateTargetKeys != null) ValidateShortcutKeysCore(validateTargetKeys);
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
