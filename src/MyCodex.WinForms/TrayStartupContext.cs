using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MyCodex.WinForms
{
    /// <summary>Runs a window that stays hidden until the user opens it from the tray, without ever taking the focus.</summary>
    internal static class TrayStartupContext
    {
        internal static ApplicationContext Start(Form form, Action startup)
        {
            // Running the form itself would show it first.
            var context = new ApplicationContext();
            form.FormClosed += (sender, e) => context.ExitThread();
            var handle = form.Handle;
            form.BeginInvoke(startup);
            return context;
        }

        /// <summary>Completes once the window is on screen, for prompts that must not appear while nobody opened it.</summary>
        internal static Task WhenVisible(Form form)
        {
            if (form.Visible) return Task.CompletedTask;
            var visible = new TaskCompletionSource<bool>();
            EventHandler changed = null;
            changed = (sender, e) =>
            {
                if (!form.Visible) return;
                form.VisibleChanged -= changed;
                form.BeginInvoke(new Action(() => visible.TrySetResult(true)));
            };
            form.VisibleChanged += changed;
            return visible.Task;
        }
    }
}
