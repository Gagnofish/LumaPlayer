using System.Runtime.InteropServices;
using System.Text;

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
            if (finished || !IsPicker(dialog)) return;
            if (DwmSetWindowAttribute(dialog, cloak, 1, sizeof(int)) < 0) return;
            pending = dialog;
            try
            {
                // Let the shell finish initializing and paint its children.
                // Do not leave a slow network location invisible indefinitely.
                var paint = Task.Run(async () =>
                {
                    // DWM can finish a frame for the empty dialog before
                    // Explorer creates its file view. Wait for the view itself.
                    long deadline = Environment.TickCount64 + 1100;
                    while (Environment.TickCount64 < deadline && IsPicker(dialog) && !HasFileView(dialog))
                        await Task.Delay(12).ConfigureAwait(false);
                    if (!IsPicker(dialog)) return;
                    RedrawWindow(dialog, 0, 0, 0x181); // RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW
                    DwmFlush();
                    DwmFlush();
                });
                await Task.WhenAny(paint, Task.Delay(1250));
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

    private static bool HasFileView(nint dialog)
    {
        bool ready = false;
        var name = new StringBuilder(64);
        EnumChildWindows(dialog, (child, _) =>
        {
            if (IsWindowVisible(child) && GetClassNameW(child, name, name.Capacity) > 0 &&
                name.ToString() == "SHELLDLL_DefView") ready = true;
            return !ready;
        }, 0);
        return ready;
    }

    private delegate bool EnumPickerChild(nint window, nint data);
    [DllImport("user32")] private static extern bool EnumChildWindows(nint parent, EnumPickerChild visit, nint data);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int size);
    [DllImport("user32")] private static extern nint GetWindow(nint window, int command);
    [DllImport("user32")] private static extern bool RedrawWindow(nint window, nint rect, nint region, int flags);
    [DllImport("user32")] private static extern uint GetClassLongW(nint window, int index);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
