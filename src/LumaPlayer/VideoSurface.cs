using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace LumaPlayer;

/// <summary>A physical-pixel child HWND for mpv's D3D11 swap chain.</summary>
internal sealed class VideoSurface : IDisposable
{
    private const uint Child = 0x40000000, ClipChildren = 0x02000000, ClipSiblings = 0x04000000, Disabled = 0x08000000;
    private const uint Show = 0x0040, NoActivate = 0x0010;
    private (int x, int y, int w, int h)? _last;
    public nint Handle { get; private set; }

    public VideoSurface(nint parent)
    {
        // Leave mouse and keyboard handling to the underlying WinUI island.
        Handle = CreateWindowExW(0, "STATIC", null, Child | ClipChildren | ClipSiblings | Disabled,
            0, 0, 1, 1, parent, 0, 0, 0);
        if (Handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Position(FrameworkElement target, FrameworkElement root, int videoWidth, int videoHeight, bool centerVideo)
    {
        if (Handle == 0 || target.XamlRoot == null) return;
        var scale = target.XamlRoot.RasterizationScale;
        var origin = target.TransformToVisual(root).TransformPoint(new Point());
        int Pixel(double value) => (int)Math.Round(value * scale);
        var x = Pixel(origin.X);
        var y = Pixel(origin.Y);
        var w = Pixel(origin.X + target.ActualWidth) - x;
        var h = Pixel(origin.Y + target.ActualHeight) - y;
        if (w < 1 || h < 1) { Hide(); return; }
        if (centerVideo && x == 0 && w == Pixel(root.ActualWidth))
            (y, h) = VideoLayout.CenterWideFrame(Pixel(root.ActualHeight), y, w, h, videoWidth, videoHeight);
        if (_last == (x, y, w, h)) return;
        if (SetWindowPos(Handle, 0, x, y, w, h, NoActivate | Show)) _last = (x, y, w, h);
    }

    public void Hide()
    {
        if (_last is not null) ShowWindow(Handle, 0);
        _last = null;
    }

    public void Dispose()
    {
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
