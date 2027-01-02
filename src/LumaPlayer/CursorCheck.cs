using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Content;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Hosting;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Send WM_SETCURSOR only to our own XAML island on a non-interactive
    // diagnostic desktop. The physical pointer is never moved or captured.
    private void CheckPointer()
    {
        var desktop = new StringBuilder(128);
        uint thread = GetCurrentThreadId();
        if (!GetUserObjectInformation(GetThreadDesktop(thread), 2, desktop, 256, out _) ||
            !desktop.ToString().StartsWith("LumaCursorTest", StringComparison.Ordinal))
            throw new InvalidOperationException("Isolated cursor desktop required");
        var surface = _surface!;
        var frame = surface.Frame ?? throw new InvalidOperationException("No video frame");
        var point = new Point(frame.X + frame.Width / 2, (frame.Top + frame.Bottom) / 2);
        if (!ClientToScreen(_hwnd, ref point)) throw new InvalidOperationException("No client point");
        var window = WindowFromPoint(point);
        if (window == 0 || window == _hwnd || !IsChild(_hwnd, window) ||
            GetWindowThreadProcessId(window, 0) != thread)
            throw new InvalidOperationException("No XAML input window");

        var original = GetCursor();
        var arrow = LoadCursorW(0, 32512);
        var pointer = surface.Pointer;
        var island = ContentIsland.GetByVisual(ElementCompositionPreview.GetElementVisual(_root));
        var source = InputPointerSource.GetForIsland(island);
        var originalInput = source.Cursor;
        void Expect(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Cursor " + reason);
        }
        void Send() => SendMessageW(window, 0x20, window, 0x02000001); // HTCLIENT, WM_MOUSEMOVE
        try
        {
            pointer.DiagnosticPoint = point;
            foreach (int id in new[] { 32514, 32650, 32644, 32645 }) // wait, starting, horizontal, vertical
            {
                var stale = LoadCursorW(0, id);
                SetCursor(stale);
                Expect(stale != 0 && GetCursor() == stale, "seed");
                Send();
                Expect(GetCursor() == arrow, $"unchanged {id}");
                SetCursor(stale);
                pointer.Update(frame, idle: false);
                Expect(GetCursor() == arrow, $"stationary {id}");
            }
            pointer.Update(frame, idle: true);
            Expect(GetCursor() == 0 && source.Cursor == null, "idle");
            using var reset = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
            source.Cursor = reset;
            pointer.OnPointerMoved();
            Expect(source.Cursor == null, "XAML cursor reset without motion");
            Send();
            Expect(GetCursor() == 0, "spurious move");
            pointer.DiagnosticPoint = new Point(point.X + 1, point.Y);
            Send();
            Expect(GetCursor() == arrow && source.Cursor != null, "move");
            pointer.Update(frame, idle: true);
            pointer.Update(frame, idle: false);
            Expect(GetCursor() == arrow && source.Cursor != null, "pause");
            var text = LoadCursorW(0, 32513);
            var bar = new Point(frame.X + frame.Width / 2, frame.Height - 12);
            ClientToScreen(_hwnd, ref bar);
            pointer.DiagnosticPoint = bar;
            SetCursor(text);
            Send();
            Expect(GetCursor() == text, "transport override");
            pointer.DiagnosticPoint = point;
            pointer.Update(null, idle: false);
            Send();
            Expect(GetCursor() == text, "hidden video override");
            pointer.Update(frame, idle: false);
            StartupLog.Mark("PASS 4 stale shapes on entry and at rest, idle, movement, pause, toolbar and hidden video");
        }
        finally
        {
            pointer.DiagnosticPoint = null;
            source.Cursor = originalInput;
            SetCursor(original);
        }
    }

    [DllImport("user32")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(nint desktop, int prop, StringBuilder name, int bytes, out uint needed);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint wnd, nint pid);
    [DllImport("user32")] private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32")] private static extern nint GetCursor();
    [DllImport("user32")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32")] private static extern nint LoadCursorW(nint inst, nint id);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, int msg, nint wParam, nint lParam);
}
