using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;

namespace LumaPlayer;

/// <summary>A physical-pixel child HWND for mpv's D3D11 swap chain.</summary>
internal sealed class VideoSurface : IDisposable
{
    private const uint Child = 0x40000000, ClipChildren = 0x02000000, ClipSiblings = 0x04000000, Disabled = 0x08000000;
    private const uint Layered = 0x00080000, Transparent = 0x00000020, NoActivateStyle = 0x08000000;
    private const uint LayerAlpha = 2;
    private const uint Show = 0x0040, NoActivate = 0x0010, NoZOrder = 0x0004, NoSize = 0x0001;
    private readonly nint _parent;
    private VideoLayout? _last;
    private (int X, int Y, int Width, int Height, int Radius)? _preview;
    internal bool PreviewVisible => _preview != null;
    private VideoOverlay? _overlay;
    private bool _overlayUnavailable;
    private (double Scale, double Top, double Bottom) _bands;
    internal bool Composited => _overlay != null;
    private bool _projectPage;
    internal bool ProjectionPending { get; private set; }
    internal void ProjectPage(bool show)
    {
        _projectPage = show;
        _overlay?.ProjectPage(show);
    }
    internal VideoPointer Pointer { get; }
    internal VideoLayout? Frame => _last;
    public nint Handle { get; private set; }

    public VideoSurface(nint parent, SizeInt32 size, FrameworkElement root)
    {
        _parent = parent;
        Pointer = new VideoPointer(parent, root);
        // A plain STATIC paints with the system dialog brush before the
        // swap chain arrives. Use the dark rectangle style even in light mode.
        const uint BlackRect = 0x00000004;
        nint CreateHost(uint style) => CreateWindowExW(style, "STATIC", null,
            Child | ClipChildren | ClipSiblings | Disabled | BlackRect, 0, 0,
            size.Width, size.Height, parent, 0, 0, 0);

        // WS_DISABLED alone still blocks pointer delivery to the real XAML
        // controls behind a full-size child. A layered WS_EX_TRANSPARENT host
        // passes mouse input through the entire video, including both bars.
        Handle = CreateHost(Layered | Transparent | NoActivateStyle);
        if (Handle == 0 || !SetLayeredWindowAttributes(Handle, 0, 255, LayerAlpha))
        {
            if (Handle != 0) DestroyWindow(Handle);
            // Never place a non-pass-through window over the buttons.
            _overlayUnavailable = true;
            Handle = CreateHost(0);
            if (Handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    // Size the *hidden* host before loadfile, including after thumbnail playback.
    // Otherwise DWM stretches mpv's first tiny back buffer across the client
    // while the decoder is allocating its full-size replacement.
    internal void Prepare(SizeInt32 size)
    {
        if (Handle == 0 || _last != null || PreviewVisible || size.Width <= 0 || size.Height <= 0) return;
        // mpv can show its parent before PlaybackRestart. Clip the visible
        // region only, so the decoder still renders at the real resolution.
        if (!_overlayUnavailable) MaskSurface();
        SetWindowPos(Handle, 0, 0, 0, size.Width, size.Height, NoActivate | NoZOrder);
    }

    public static VideoLayout Measure(FrameworkElement target, FrameworkElement root, double visible, bool notice)
    {
        var origin = target.TransformToVisual(root).TransformPoint(new Point());
        return VideoLayout.Measure(origin.X, target.ActualWidth, root.ActualHeight,
            origin.Y, root.ActualHeight - origin.Y - target.ActualHeight, target.XamlRoot.RasterizationScale, visible, notice);
    }

    public void Position(VideoLayout frame, FrameworkElement root, double top, double bottom, bool behindCover = false)
    {
        if (Handle == 0) return;
        if (PreviewVisible) Hide();
        if (frame.Width < 1 || frame.Bottom <= frame.Top) { Hide(); return; }
        bool resize = _last is not { } old || old.X != frame.X || old.Width != frame.Width || old.Height != frame.Height;
        var bands = (root.XamlRoot.RasterizationScale, top, bottom);
        if (!resize && _bands == bands && (_overlay != null || _last == frame))
        {
            // Keep hit testing and subtitle bounds current without sending
            // any HWND resize or region messages during the animation.
            _last = frame;
            return;
        }
        _bands = bands;
        if (!_overlayUnavailable)
        {
            try
            {
                _overlay ??= new VideoOverlay(Handle, root);
                _overlay.Arrange(frame, _bands.Scale, top, bottom);
                _overlay.ProjectPage(_projectPage);
            }
            catch (Exception error)
            {
                _overlayUnavailable = true;
                if (behindCover) ShowWindow(Handle, 0);
                ReleaseOverlay();
                StartupLog.Mark($"Using clipped video controls ({error.HResult:X8})");
                if (behindCover) return;
            }
        }

        // Keep an opaque, clipped fallback for unavailable composition sites.
        // Windows takes ownership of the region on success.
        bool clipped = frame.Top != 0 || frame.Bottom != frame.Height;
        if (_overlay == null && (clipped || _last is not { } prior || prior.Top != 0 || prior.Bottom != prior.Height))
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
            // A child swap chain can appear before its newly created XAML
            // island. Clip the HWND *before* enlarging it. Keep one pixel at
            // the window corner so the island can actually render.
            if (_last == null && _projectPage && _overlay != null && !MaskProjection())
            {
                ReleaseOverlay();
                return;
            }
            var flags = NoActivate | (_last == null ? Show : NoZOrder);
            if (!SetWindowPos(Handle, 0, frame.X, 0, frame.Width, frame.Height, flags))
            {
                Hide();
                return;
            }
        }
        _last = frame;
    }

    internal bool MaskProjection() => _overlay != null && MaskSurface();

    private bool MaskSurface()
    {
        if (ProjectionPending) return true;
        if (Handle == 0) return false;
        nint mask = CreateRectRgn(0, 0, 1, 1);
        if (mask == 0) return false;
        if (SetWindowRgn(Handle, mask, false) == 0)
        {
            DeleteObject(mask);
            return false;
        }
        ProjectionPending = true;
        return true;
    }

    internal void RevealProjection()
    {
        if (!ProjectionPending) return;
        ProjectionPending = false;
        SetWindowRgn(Handle, 0, false);
    }

    // Reuse the decoder's actual child window for the thumbnail. mpv keeps
    // playing, seeking and drawing subtitles on the very same swap chain.
    public bool Preview(FrameworkElement tile, FrameworkElement root)
    {
        if (Handle == 0 || !tile.IsLoaded || tile.ActualWidth <= 0 || tile.ActualHeight <= 0 ||
            tile.XamlRoot is not { } xamlRoot) return false;
        double scale = xamlRoot.RasterizationScale;
        int Px(double dip) => (int)Math.Round(dip * scale);
        var origin = tile.TransformToVisual(root).TransformPoint(new Point());
        // The XAML island in a restored window can start one physical pixel
        // below the HWND client origin. Map that origin before placing mpv.
        var offset = xamlRoot.CoordinateConverter.ConvertLocalToScreen(new Point());
        if (!ScreenToClient(_parent, ref offset)) return false;
        int x = offset.X + Px(origin.X), y = offset.Y + Px(origin.Y);
        // Rounding the two ends independently can stretch the video by one
        // pixel when a fractional origin straddles a half-pixel boundary.
        int w = Px(tile.ActualWidth), h = Px(tile.ActualHeight);
        int radius = Px(4);
        if (w < 1 || h < 1 || x < 0 || y < 0 ||
            x + w > offset.X + Px(root.ActualWidth) || y + h > offset.Y + Px(root.ActualHeight))
            return false;
        if (_preview == (x, y, w, h, radius)) return true;
        if (_last != null) Hide();
        bool moveOnly = _preview is { } previous && previous.Width == w && previous.Height == h && previous.Radius == radius;
        if (!moveOnly)
        {
            nint region = CreateRoundRectRgn(0, 0, w + 1, h + 1, radius * 2, radius * 2);
            if (region == 0) return false;
            if (SetWindowRgn(Handle, region, false) == 0)
            {
                DeleteObject(region);
                return false;
            }
        }
        // A height drag only changes the origin. Leave mpv's swap chain,
        // rounded region and stacking order alone until the tile changes size.
        var flags = NoActivate | (moveOnly ? NoSize | NoZOrder : Show);
        if (!SetWindowPos(Handle, 0, x, y, w, h, flags))
        {
            if (!moveOnly) SetWindowRgn(Handle, 0, false);
            return false;
        }
        _preview = (x, y, w, h, radius);
        return true;
    }

    [DllImport("user32")]
    private static extern bool ScreenToClient(nint window, ref Windows.Graphics.PointInt32 point);
    [DllImport("gdi32")]
    private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")]
    private static extern bool DeleteObject(nint obj);
    [DllImport("user32")]
    private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    private void ReleaseOverlay()
    {
        RevealProjection();
        var overlay = _overlay;
        _overlay = null;
        try { overlay?.Dispose(); }
        catch (COMException) { /* The site's HWND may already have closed. */ }
    }

    public void Hide()
    {
        Pointer.Update(null, idle: false);
        if (_last is not null || PreviewVisible || ProjectionPending) ShowWindow(Handle, 0);
        if (PreviewVisible)
        {
            SetWindowRgn(Handle, 0, false);
            _preview = null;
        }
        ReleaseOverlay();
        _last = null;
    }

    public void Dispose()
    {
        Pointer.Dispose();
        ReleaseOverlay();
        if (Handle != 0) DestroyWindow(Handle);
        Handle = 0;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string? name, uint style, int x, int y,
        int w, int h, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);
    [DllImport("user32")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")]
    private static extern bool ShowWindow(nint window, int state);
    [DllImport("user32")]
    private static extern bool DestroyWindow(nint window);
}
