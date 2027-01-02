using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI.Content;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Hosting;

namespace LumaPlayer;

// WinUI resolves the nearest ProtectedCursor again after a synthetic move.
// A null ProtectedCursor means "inherit", which would bring back the arrow.
internal sealed partial class PlayerRoot : Grid
{
    internal void SetVideoCursor(InputCursor? cursor) => ProtectedCursor = cursor;
}

// mpv and its STATIC host pass input through to the XAML island underneath.
// Keep WinUI's cursor and the native WM_SETCURSOR response in sync over video.
internal sealed class VideoPointer(nint owner, PlayerRoot root) : IDisposable
{
    private const uint SetCursorMessage = 0x20, DestroyMessage = 0x82;
    private const int Client = 1;
    private readonly nint _arrow = LoadCursorW(0, 32512);
    private readonly bool _diagnostic = StartupLog.Diagnostic;
    private SubclassProc? _callback;
    private nint _island;
    private VideoLayout? _frame;
    private Point? _hiddenAt;
    private InputPointerSource? _source;
    private InputCursor? _previousCursor;
    private InputCursor? _transparent;
    private nint _transparentHandle;
    internal Point? DiagnosticPoint { get; set; }

    private bool Position(out Point screen)
    {
        if (!_diagnostic) return GetCursorPos(out screen);
        screen = DiagnosticPoint.GetValueOrDefault();
        return DiagnosticPoint.HasValue;
    }

    internal bool IsOverVideo => Position(out var point) && OverVideo(point);

    private bool OverVideo(Point screen)
    {
        if (_frame is not { } frame || GetCapture() != 0) return false;
        // The transparent video host and its composition site can be the
        // hit even though the input message goes to the XAML island.
        var hit = WindowFromPoint(screen);
        return (hit == owner || IsChild(owner, hit)) && ScreenToClient(owner, ref screen) &&
            frame.Contains(screen.X, screen.Y);
    }

    internal void Update(VideoLayout? frame, bool idle)
    {
        if (_arrow == 0) return;
        if (frame is { } video && _island == 0)
        {
            // Skip invisible, disabled and transparent children. No dependency
            // on a private WinUI class name, nor on the decoder's window thread.
            var center = new Point(video.X + video.Width / 2, (video.Top + video.Bottom) / 2);
            var child = ChildWindowFromPointEx(owner, center, 1 | 2 | 4);
            _callback ??= OnMessage;
            if (child != 0 && child != owner && GetWindowThreadProcessId(child, 0) == GetCurrentThreadId() &&
                SetWindowSubclass(child, _callback, 1, 0)) _island = child;
        }

        bool wasHidden = _hiddenAt.HasValue;
        // A transition may occur with no mouse message: e.g. the file opened
        // underneath a stationary busy cursor, or playback was paused by key.
        // Never change a background app's pointer, a menu, or a drag cursor.
        if (frame == null && !wasHidden || !_diagnostic && GetForegroundWindow() != owner)
        {
            RestorePointer();
            _frame = frame;
            return;
        }
        // Keep the previous video bounds just long enough to restore the
        // native cursor when we leave playback with a stationary pointer.
        if (frame != null) _frame = frame;
        if (!idle || frame == null) RestorePointer();
        var current = GetCursor();
        if ((idle || wasHidden || current != _arrow) && Position(out var point) && OverVideo(point))
        {
            if (idle && frame.HasValue && !wasHidden)
            {
                _hiddenAt = point;
                if (_transparentHandle == 0) CreateTransparentCursor();
                if (_transparent != null) root.SetVideoCursor(_transparent);
            }
            Apply(point);
        }
        else RestorePointer();
        _frame = frame;
    }

    // IInputCursorStaticsInterop::CreateFromHCursor from the Windows App SDK.
    // A monochrome cursor with all AND bits set and all XOR bits clear leaves
    // every pixel unchanged, including on high DPI and HDR displays.
    private void CreateTransparentCursor()
    {
        _transparentHandle = CreateCursor(0, 0, 0, 32, 32, Enumerable.Repeat((byte)255, 128).ToArray(), new byte[128]);
        if (_transparentHandle == 0) return;
        try
        {
            using var factory = WinRT.ActivationFactory.Get("Microsoft.UI.Input.InputCursor",
                new Guid("ac6f5065-90c4-46ce-beb7-05e138e54117"));
            var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory.ThisPtr), 6 * IntPtr.Size);
            var create = Marshal.GetDelegateForFunctionPointer<CreateFromHCursor>(method);
            Marshal.ThrowExceptionForHR(create(factory.ThisPtr, _transparentHandle, out var cursor));
            try { _transparent = WinRT.MarshalInspectable<InputCursor>.FromAbi(cursor); }
            finally { Marshal.Release(cursor); }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException)
        {
            // The island cursor can still be hidden on older runtimes.
            StartupLog.Mark($"Cursor interop unavailable ({e.HResult:X8})");
        }
    }

    // WinUI displays the cursor from its input island on a separate thread.
    // SetCursor alone only changes the calling thread's cursor in that case.
    private void HidePointer()
    {
        try
        {
            if (_source == null && ContentIsland.GetByVisual(ElementCompositionPreview.GetElementVisual(root)) is { } island)
                _source = InputPointerSource.GetForIsland(island);
            if (_source?.Cursor is not { } current) return;
            _previousCursor ??= current;
            _source.Cursor = null;
        }
        catch (Exception e) when (e is COMException or ObjectDisposedException) { _source = null; }
    }

    private void RestorePointer()
    {
        if (_hiddenAt.HasValue && _transparent != null) root.SetVideoCursor(null);
        _hiddenAt = null;
        if (_previousCursor == null) return;
        try
        {
            if (_source != null && (_source.Cursor == null || _source.Cursor == _transparent))
                _source.Cursor = _previousCursor == _transparent ? InputSystemCursor.Create(InputSystemCursorShape.Arrow) : _previousCursor;
        }
        catch (Exception e) when (e is COMException or ObjectDisposedException) { _source = null; }
        _previousCursor = null;
    }

    internal void OnPointerMoved()
    {
        if (_hiddenAt == null) return;
        // XAML can reinstate the default arrow during a layout-generated
        // mouse event. Reapply the idle state before the next playback poll.
        if (Position(out var point) && OverVideo(point)) Apply(point);
        else RestorePointer();
    }

    private void Apply(Point point)
    {
        // A real move restores the arrow in WM_SETCURSOR, before the next
        // playback tick. Synthetic moves from clipping do not wake it.
        if (_hiddenAt == point) HidePointer();
        else RestorePointer();
        nint cursor = _hiddenAt.HasValue ? 0 : _arrow;
        if (GetCursor() != cursor) SetCursor(cursor);
    }

    private nint OnMessage(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == DestroyMessage) Dispose();
        else if (msg == SetCursorMessage && hwnd == wParam && (lParam & 0xffff) == Client &&
                 (lParam & 0xffff0000L) != 0 && _frame != null && Position(out var point) && OverVideo(point))
        {
            Apply(point);
            return 1;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        RestorePointer();
        _source = null;
        _transparent?.Dispose();
        _transparent = null;
        if (_transparentHandle != 0) DestroyCursor(_transparentHandle);
        _transparentHandle = 0;
        if (_island != 0 && _callback != null) RemoveWindowSubclass(_island, _callback, 1);
        _island = 0;
        _frame = null;
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data);
    private delegate int CreateFromHCursor(nint factory, nint handle, out nint result);
    [DllImport("user32")] private static extern nint CreateCursor(nint instance, int x, int y, int w, int h, byte[] andMask, byte[] xorMask);
    [DllImport("user32")] private static extern bool DestroyCursor(nint handle);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetCapture();
    [DllImport("user32")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] private static extern bool ScreenToClient(nint hwnd, ref Point point);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32")] private static extern nint ChildWindowFromPointEx(nint parent, Point point, int flags);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, nint pid);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32")] private static extern nint GetCursor();
    [DllImport("user32")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32")] private static extern nint LoadCursorW(nint inst, nint name);
}
