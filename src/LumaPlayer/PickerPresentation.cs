using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // The shell can show an unpainted white client before its dark list is
    // ready. Only the native picker owned by this window may be held back.
    private async Task<T> ShowPickerAsync<T>(Func<Task<T>> show)
    {
        const int cloak = 13; // DWMWA_CLOAK keeps the window composed.
        nint pending = 0;
        bool finished = false;
        bool IsPicker(nint window)
        {
            if (window == 0 || GetWindow(window, 4 /* GW_OWNER */) != _hwnd ||
                GetClassLongW(window, -32 /* GCW_ATOM */) != 32770) return false;
            GetWindowThreadProcessId(window, out int pid);
            return pid == Environment.ProcessId;
        }

        void Reveal()
        {
            var dialog = pending;
            pending = 0;
            if (IsPicker(dialog)) DwmSetWindowAttribute(dialog, cloak, 0, sizeof(int));
        }

        async void Opening(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) return;
            Activated -= Opening;
            // WM_ACTIVATE is delivered to the owner before the shell's
            // dialog has become the foreground window on its own thread.
            await Task.Yield();
            var dialog = GetForegroundWindow();
            for (int i = 0; !finished && i < 6 && (dialog == 0 || dialog == _hwnd); i++)
            {
                await Task.Delay(5);
                dialog = GetForegroundWindow();
            }
            if (finished) return;
            if (!IsPicker(dialog)) return;
            if (DwmSetWindowAttribute(dialog, cloak, 1, sizeof(int)) < 0) return;
            pending = dialog;
            try
            {
                // Let the shell finish initializing and paint its children.
                // Do not leave a slow network location invisible indefinitely.
                var paint = Task.Run(() =>
                {
                    if (!IsPicker(dialog)) return;
                    RedrawWindow(dialog, 0, 0, 0x180); // RDW_ALLCHILDREN | RDW_UPDATENOW
                    DwmFlush();
                    DwmFlush();
                });
                await Task.WhenAny(paint, Task.Delay(600));
            }
            finally { Reveal(); }
        }

        Activated += Opening;
        try { return await show(); }
        finally
        {
            finished = true;
            Activated -= Opening;
            Reveal();
        }
    }

    [DllImport("user32")] private static extern nint GetWindow(nint window, int command);
    [DllImport("user32")] private static extern bool RedrawWindow(nint window, nint rect, nint region, int flags);
    [DllImport("user32")] private static extern uint GetClassLongW(nint window, int index);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
