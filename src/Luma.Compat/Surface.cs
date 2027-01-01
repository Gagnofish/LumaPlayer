using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using LumaPlayer;

namespace Luma.Compat;

public sealed class Surface : HwndHost
{
    private Size _pixels;
    private double _top, _bottom, _progress;
    private VideoLayout? _clip;
    internal event Action<int, int>? ClipChanged;
    internal VideoLayout? Frame => _clip;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        // WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_DISABLED.
        var handle = CreateWindowExW(0, "STATIC", null, 0x4E000000, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new HandleRef(this, handle);
    }
    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _clip = null;
        DestroyWindow(hwnd.Handle);
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        // HwndHost supplies native pixels, including any monitor DPI change.
        _pixels = rcBoundingBox.Size;
        SetInsets(_top, _bottom, _progress);
    }

    // WPF does not composite controls over a child HWND. Clip only the outer
    // STATIC window so the size and aspect ratio seen by mpv stay constant.
    internal void SetInsets(double top, double bottom, double progress)
    {
        (_top, _bottom, _progress) = (top, bottom, progress);
        if (Handle == 0 || _pixels.Width <= 0 || _pixels.Height <= 0 || ActualHeight <= 0) return;
        double scale = _pixels.Height / ActualHeight;
        var clip = VideoLayout.Measure(0, _pixels.Width, _pixels.Height, top * scale, bottom * scale, 1, progress);
        if (_clip == clip) return;
        nint region = 0;
        if (clip.Top > 0 || clip.Bottom != clip.Height)
        {
            region = CreateRectRgn(0, clip.Top, clip.Width, clip.Bottom);
            if (region == 0) return;
        }
        // Windows owns the region only after SetWindowRgn succeeds.
        if (SetWindowRgn(Handle, region, true) != 0)
        {
            _clip = clip;
            ClipChanged?.Invoke(clip.Height, clip.Bottom);
        }
        else if (region != 0) DeleteObject(region);
    }

    [DllImport("gdi32")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32")]
    private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32")]
    private static extern bool DeleteObject(nint handle);

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string? name, uint style, int x, int y,
        int w, int h, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32")]
    private static extern bool DestroyWindow(nint hwnd);
}
