using System.Collections.Generic;
using System.Windows.Forms;

namespace MyCodex.WinForms.Forms
{
    internal enum MainWindowCommand
    {
        None,
        Open,
        New,
        Coding,
        Office,
        Stop,
        Workspaces,
        Sessions,
        Messages,
        Input,
        Insert,
        Activity,
        GlobalFiles,
        Usage,
        WorkspaceFiles,
        Find,
        Next,
        Previous
    }

    internal static class MainWindowShortcuts
    {
        internal static readonly IReadOnlyDictionary<Keys, MainWindowCommand> Defaults =
            new Dictionary<Keys, MainWindowCommand>
            {
                [Keys.Control | Keys.D1] = MainWindowCommand.Coding,
                [Keys.Control | Keys.D2] = MainWindowCommand.Office,
                [Keys.Alt | Keys.Q] = MainWindowCommand.Stop,
                [Keys.Alt | Keys.D1] = MainWindowCommand.Workspaces,
                [Keys.Alt | Keys.D2] = MainWindowCommand.Sessions,
                [Keys.Alt | Keys.M] = MainWindowCommand.Messages,
                [Keys.Alt | Keys.I] = MainWindowCommand.Input,
                [Keys.Control | Keys.Shift | Keys.A] = MainWindowCommand.Insert,
                [Keys.Alt | Keys.L] = MainWindowCommand.Activity,
                [Keys.Alt | Keys.E] = MainWindowCommand.GlobalFiles,
                [Keys.Alt | Keys.U] = MainWindowCommand.Usage,
                [Keys.Control | Keys.E] = MainWindowCommand.WorkspaceFiles,
                [Keys.Control | Keys.F] = MainWindowCommand.Find,
                [Keys.F3] = MainWindowCommand.Next,
                [Keys.Shift | Keys.F3] = MainWindowCommand.Previous,
            };

        internal static MainWindowCommand Resolve(Keys keys, bool enabled)
        {
            if (keys == (Keys.Alt | Keys.NumPad1)) keys = Keys.Alt | Keys.D1;
            if (keys == (Keys.Alt | Keys.NumPad2)) keys = Keys.Alt | Keys.D2;

            var mapped = ShortcutRuntime.Map("Main", keys);
            if (mapped == (Keys.Control | Keys.O) && keys != mapped) return MainWindowCommand.Open;
            if (mapped == (Keys.Control | Keys.N) && keys != mapped) return MainWindowCommand.New;
            if (!Defaults.TryGetValue(mapped, out var command)) return MainWindowCommand.None;
            if (!enabled && (command == MainWindowCommand.Coding || command == MainWindowCommand.Office))
                return MainWindowCommand.None;
            return command;
        }
    }
}
