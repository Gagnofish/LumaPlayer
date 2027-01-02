using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace LumaPlayer;

/// <summary>A physical-pixel child HWND for mpv's D3D11 swap chain.</summary>
internal sealed class VideoSurface : IDisposable
{
    private const uint Child = 0x40000000, ClipChildren = 0x02000000, ClipSiblings = 0x04000000, Disabled = 0x08000000;
    private const uint Show = 0x0040, NoActivate = 0x0010, NoZOrder = 0x0004;
    private VideoLayout? _last;
    internal VideoPointer Pointer { get; }
    internal VideoLayout? Frame => _last;
    public nint Handle { get; private set; }

    public VideoSurface(nint parent)
    {
        Pointer = new VideoPointer(parent);
        // Leave mouse and keyboard handling to the underlying WinUI island.
        Handle = CreateWindowExW(0, "STATIC", null, Child | ClipChildren | ClipSiblings | Disabled,
            0, 0, 1, 1, parent, 0, 0, 0);
        if (Handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static VideoLayout Measure(FrameworkElement target, FrameworkElement root, double visible, bool notice)
    {
        var origin = target.TransformToVisual(root).TransformPoint(new Point());
        return VideoLayout.Measure(origin.X, target.ActualWidth, root.ActualHeight,
            origin.Y, root.ActualHeight - origin.Y - target.ActualHeight, target.XamlRoot.RasterizationScale, visible, notice);
    }

    public void Position(VideoLayout frame)
    {
        if (Handle == 0) return;
        if (frame.Width < 1 || frame.Bottom <= frame.Top) { Hide(); return; }
        if (_last == frame) return;

        // Clip only the outer STATIC, never resize mpv's D3D swap chain for
        // chrome. Windows takes ownership of the region on success.
        bool resize = _last is not { } old || old.X != frame.X || old.Width != frame.Width || old.Height != frame.Height;
        bool clipped = frame.Top != 0 || frame.Bottom != frame.Height;
        if (clipped || _last is not { } prior || prior.Top != 0 || prior.Bottom != prior.Height)
        {
            nint region = clipped ? CreateRectRgn(0, frame.Top, frame.Width, frame.Bottom) : 0;
            // SetWindowPos will repaint the resized surface. Redrawing the old
            // extent here as well briefly exposes a second, stale video edge.
            if ((clipped && region == 0) || SetWindowRgn(Handle, region, !resize) == 0)
            {
                if (region != 0) DeleteObject(region);
                return;
            }
        }
        if (resize)
        {
            var flags = NoActivate | (_last == null ? Show : NoZOrder);
            if (!SetWindowPos(Handle, 0, frame.X, 0, frame.Width, frame.Height, flags))
            {
                Hide();
                return;
            }
        }
        _last = frame;
    }

    [DllImport("gdi32")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")]
    private static extern bool DeleteObject(nint obj);
    [DllImport("user32")]
    private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    public void Hide()
    {
        Pointer.Update(null, idle: false);
        if (_last is not null) ShowWindow(Handle, 0);
        _last = null;
    }

    public void Dispose()
    {
        Pointer.Dispose();
        if (Handle != 0) DestroyWindow(Handle);
        Handle = 0;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string? name, uint style, int x, int y,
        int w, int h, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")]
    private static extern bool ShowWindow(nint window, int state);
    [DllImport("user32")]
    private static extern bool DestroyWindow(nint window);
}
