using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;

namespace MyCodex.WinForms.Forms
{
    internal enum ShortcutConflict { Cancel, Replace, Swap }
    internal enum ShortcutKind { Command, Access, Menu, Navigation }

    internal sealed class ShortcutEntry
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly string Scope;
        internal readonly Keys Default;
        internal readonly ShortcutKind Kind;
        internal readonly Keys Alternate;

        internal ShortcutEntry(string id, string name, string scope, Keys key, ShortcutKind kind, Keys alternate = Keys.None)
        {
            Id = id;
            Name = name;
            Scope = scope;
            Default = key;
            Alternate = alternate == Keys.None ? key : alternate;
            Kind = kind;
        }

        internal Keys Read(Dictionary<string, int> values)
        {
            return values.TryGetValue(Id, out int key) ? (Keys)key : Default;
        }

        internal bool Accepts(Keys keys)
        {
            if (keys == Keys.None) return true;
            var code = keys & Keys.KeyCode;
            var modifiers = keys & Keys.Modifiers;
            bool letter = code >= Keys.A && code <= Keys.Z;
            bool digit = code >= Keys.D0 && code <= Keys.D9;
            if (Kind == ShortcutKind.Menu) return modifiers == Keys.None && (letter || digit);
            if (Kind == ShortcutKind.Access) return modifiers == Keys.Alt && (letter || digit);
            if (Kind == ShortcutKind.Navigation)
                return modifiers == Keys.None && (letter || digit || code == Keys.Oemcomma);

            if (keys == Default) return true;
            if ((modifiers & Keys.Control) != 0 && (code == Keys.Up || code == Keys.Down ||
                code == Keys.Home || code == Keys.End || code == Keys.Space)) return false;
            if (keys == (Keys.Alt | Keys.Space) || keys == (Keys.Control | Keys.Enter) ||
                keys == (Keys.Control | Keys.Shift | Keys.Escape) || keys == (Keys.Control | Keys.Alt | Keys.Delete) ||
                keys == (Keys.Alt | Keys.NumPad1) || keys == (Keys.Alt | Keys.NumPad2)) return false;
            if (modifiers == Keys.Control && (code == Keys.A || code == Keys.C || code == Keys.V ||
                code == Keys.X || code == Keys.Z || code == Keys.Y || code == Keys.Back ||
                code == Keys.Left || code == Keys.Right || code == Keys.Home || code == Keys.End))
                return false;
            if (code < Keys.Back || (int)code > 0xFE || code == Keys.LControlKey || code == Keys.RControlKey ||
                code == Keys.LShiftKey || code == Keys.RShiftKey || code == Keys.LMenu || code == Keys.RMenu ||
                code == Keys.ProcessKey || code == Keys.Packet) return false;
            if ((Id == "Providers.Up" || Id == "Providers.Down") && !Enum.IsDefined(typeof(Shortcut), (Shortcut)keys))
                return false;
            if ((modifiers & ~(Keys.Control | Keys.Alt | Keys.Shift)) != 0 ||
                !Enum.IsDefined(typeof(Keys), code) || code == Keys.None || code == Keys.ControlKey ||
                code == Keys.Menu || code == Keys.ShiftKey || code == Keys.LWin || code == Keys.RWin ||
                code == Keys.Tab || code == Keys.Escape || code == Keys.Apps ||
                keys == (Keys.Alt | Keys.F4) || keys == (Keys.Shift | Keys.F10)) return false;
            return (modifiers & (Keys.Alt | Keys.Control)) != 0 ||
                (code >= Keys.F1 && code <= Keys.F24);
        }
    }

    internal sealed partial class ShortcutCatalog
    {
        internal readonly Dictionary<string, ShortcutEntry> Entries = new Dictionary<string, ShortcutEntry>(StringComparer.Ordinal);

        internal List<string> Conflicts(string id, Keys keys, Dictionary<string, int> values)
        {
            var entry = Entries[id];
            if (keys == Keys.None) return new List<string>();
            bool Matches(ShortcutEntry other, Keys current)
            {
                if (entry.Kind != other.Kind && (entry.Kind == ShortcutKind.Menu || other.Kind == ShortcutKind.Menu))
                    // A caption reused on the toolbar has the same access key with Alt.
                    return current != Keys.None && (entry.Kind == ShortcutKind.Menu
                        ? (keys | Keys.Alt) == current : keys == (current | Keys.Alt));
                return current == keys;
            }
            return Entries.Values.Where(other => other.Id != id && Overlaps(entry, other) &&
                (Matches(other, other.Read(values)) || (!values.ContainsKey(other.Id) && Matches(other, other.Alternate))) &&
                !(keys == entry.Default && keys == other.Default && entry.Alternate == other.Alternate))
                .Select(other => other.Id).ToList();
        }

        private static readonly HashSet<string> ConfirmForms = new HashSet<string>
        {
            "CustomCommandPrefixEditForm",
            "CredentialVaultForm", "WslAppServerSettingsForm", "WorkspaceDirectories", "AutomationEditForm",
            "SessionTitleForm", "AuthenticationSessionHistoryConfirmForm", "StartupModeOnboardingForm", "ScreenReaderSettingsForm",
            "McpManagementForm", "OptionsForm", "OfficialCodexSettingsForm", "NotificationSettingsForm", "ModelSettingsForm", "ActivitySettingsForm", "HookEditForm"
        };

        private static readonly HashSet<string> CancelForms = new HashSet<string>
        {
            "CustomCommandPrefixEditForm",
            "TargetExitAllForm", "CredentialVaultForm", "GitRemoteRepositoriesForm", "WslAppServerSettingsForm",
            "WorkspaceDirectories", "AutomationEditForm", "GuardianDeniedActionApprovalForm", "AuthenticationSessionHistoryConfirmForm",
            "ScreenReaderSettingsForm", "McpManagementForm", "OptionsForm", "OfficialCodexSettingsForm",
            "NotificationSettingsForm", "ModelSettingsForm", "LocalSessionDeleteConfirmationForm", "Aggregation", "ActivitySettingsForm", "HookEditForm"
        };

        private static bool CommonIn(string id, string scope)
        {
            switch (id)
            {
                case "Common.OK": return ConfirmForms.Contains(scope);
                case "Common.Cancel": return CancelForms.Contains(scope) ||
                    scope.StartsWith("GitRemoteRepositoriesForm.", StringComparison.Ordinal);
                case "AppServerFileBrowserForm.Menu.NewFile":
                case "AppServerFileBrowserForm.Menu.NewFolder":
                case "AppServerFileBrowserForm.Menu.Delete": return scope == "AppServerFileBrowserForm";
                case "AppServerFileBrowserForm.Button.Preview":
                case "AppServerFileBrowserForm.Button.Copy":
                case "AppServerFileBrowserForm.Button.CopyPath":
                case "AppServerFileBrowserForm.Button.Attach":
                case "AppServerFileBrowserForm.Button.Refresh": return scope == "Menu.AppServerFileBrowserForm";
                case "AuthenticationCenter.Button.Refresh": return scope == "AuthenticationAccountsForm";
                case "Common.Browse": return scope == "OptionsForm";
                case "MainForm.Button.Send":
                case "MainForm.Button.Attach":
                case "MainForm.Button.Stop":
                case "MainForm.Label.Input": return scope == "SubAgentWorkbenchForm";
                case "MainForm.Attachment.Plugin": return scope == "Menu.ChatWorkbenchControl";
                default: return false;
            }
        }

        private static bool Overlaps(ShortcutEntry first, ShortcutEntry second)
        {
            string left = first.Scope, right = second.Scope;
            if (first.Id == "Refresh.SubAgentWorkbenchForm" && (second.Id == "Reading.Enter" || second.Scope == "Attachment") ||
                second.Id == "Refresh.SubAgentWorkbenchForm" && (first.Id == "Reading.Enter" || first.Scope == "Attachment")) return true;
            if (CommonIn(first.Id, right) || CommonIn(second.Id, left)) return true;
            if (first.Id == "MainForm.ImportSync.Menu" && right == "Menu.Workspace" ||
                second.Id == "MainForm.ImportSync.Menu" && left == "Menu.Workspace" ||
                first.Id == "MainForm.ExitAll.Menu" && right == "Menu.Tray" ||
                second.Id == "MainForm.ExitAll.Menu" && left == "Menu.Tray") return true;
            if (left == right) return true;
            if (left == "SessionWindow" || right == "SessionWindow")
                return left == "Main" || right == "Main" || left == "Reading" || right == "Reading" ||
                    left == "Attachment" || right == "Attachment";
            if (left == "Main" || right == "Main")
            {
                string other = left == "Main" ? right : left;
                return other == "Composer" || other == "WorkspaceList" || other == "SessionList" ||
                    other == "History" || other == "Reading" || other == "Attachment";
            }
            return (left == "Reading" || right == "Reading") &&
                (left == "CommandTerminalForm" || right == "CommandTerminalForm" || left == "SessionList" ||
                 right == "SessionList" || left == "WorkspaceList" || right == "WorkspaceList" ||
                 left == "Attachment" || right == "Attachment");
        }

        internal bool Valid(Dictionary<string, int> values)
        {
            return values != null && values.All(pair => Entries.TryGetValue(pair.Key, out var entry) &&
                entry.Accepts((Keys)pair.Value) && Conflicts(pair.Key, (Keys)pair.Value, values).Count == 0);
        }

        internal ShortcutEntry TalkConflict(Dictionary<string, int> keys, int talk)
        {
            foreach (var pair in keys)
            {
                if ((pair.Value & (int)Keys.KeyCode) != talk || !Entries.TryGetValue(pair.Key, out var action)) continue;
                if (action.Scope == "Main" || action.Scope == "Reading" || action.Scope == "Attachment" ||
                    action.Scope == "SessionList" || action.Scope == "WorkspaceList") return action;
            }
            return null;
        }

        internal bool ValidProfile(ShortcutProfile profile)
        {
            // New targets start with the default profile and default talk key, without local overrides.
            return Valid(profile.Keys) && (profile.Id != "default" ||
                TalkConflict(profile.Keys, VoiceChatPreferences.DefaultTalkVirtualKey) == null);
        }

        internal bool CanApply(ShortcutProfiles profiles, string target, bool shared)
        {
            if (!shared) return Valid(profiles.Effective(target));
            var profile = profiles.Assigned(target);
            return ValidProfile(profile) && profiles.Settings.Targets
                .Where(pair => pair.Value.Profile == profile.Id).All(pair => Valid(profiles.Effective(pair.Key)));
        }

        internal bool CanSwap(ShortcutEntry entry, Keys desired, string other, Dictionary<string, int> active)
        {
            var proposed = new Dictionary<string, int>(active)
            {
                [entry.Id] = (int)desired, [other] = (int)entry.Read(active)
            };
            return Valid(proposed);
        }

        internal bool TryChange(ShortcutProfiles profiles, string target, bool shared, string id,
            Keys? requested, ShortcutConflict resolution)
        {
            var profile = profiles.Assigned(target);
            var layer = shared ? profile.Keys : profiles.Overrides(target);
            var effective = shared ? profile.Keys : profiles.Effective(target);
            var entry = Entries[id];
            var next = requested ?? (shared ? entry.Default : entry.Read(profile.Keys));
            if (!entry.Accepts(next)) return false;
            if (!requested.HasValue && layer.TryGetValue(id, out int previous))
            {
                layer.Remove(id);
                if (CanApply(profiles, target, shared)) return true;
                layer[id] = previous;
            }
            var conflicts = Conflicts(id, next, effective);
            if (conflicts.Count > 0 && (resolution == ShortcutConflict.Cancel ||
                (resolution == ShortcutConflict.Swap && conflicts.Count != 1))) return false;

            var before = new Dictionary<string, int>(layer);
            var old = entry.Read(effective);
            foreach (string conflict in conflicts)
                layer[conflict] = resolution == ShortcutConflict.Swap ? (int)old : 0;
            if (requested.HasValue) layer[id] = (int)next;
            else layer.Remove(id);

            if (CanApply(profiles, target, shared)) return true;
            layer.Clear();
            foreach (var pair in before) layer.Add(pair.Key, pair.Value);
            return false;
        }
    }
}
