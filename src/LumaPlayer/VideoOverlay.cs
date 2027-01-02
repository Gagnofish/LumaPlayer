using Microsoft.UI.Composition;
using Microsoft.UI.Content;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace LumaPlayer;

// mpv owns a D3D child HWND. A sibling XAML window cannot blend over that
// swap chain. Put a non-interactive composition island inside the same host
// and project just the two control rows. Input stays on the original XAML.
internal sealed class VideoOverlay : IDisposable
{
    private readonly ContainerVisual _scene;
    private readonly ContentIsland _island;
    private readonly DesktopChildSiteBridge _bridge;
    private readonly Band _header, _footer;
    private float _headerHeight, _footerTop;
    private bool _projectPage;

    private sealed class Band
    {
        private readonly CompositionVisualSurface _image;
        private readonly SpriteVisual _sprite;

        public Band(ContainerVisual scene, Visual source)
        {
            var c = scene.Compositor;
            _image = c.CreateVisualSurface();
            _image.SourceVisual = source;
            _sprite = c.CreateSpriteVisual();
            _sprite.Brush = c.CreateSurfaceBrush(_image);
            scene.Children.InsertAtTop(_sprite);
        }

        public void SetBounds(float y, float width, float height)
        {
            _sprite.IsVisible = height > 0;
            if (height <= 0) return;
            _image.SourceOffset = new Vector2(0, y);
            _sprite.Offset = new Vector3(0, y, 0);
            _sprite.Size = _image.SourceSize = new Vector2(width, height);
        }

        public void Detach() => _image.SourceVisual = null;
    }

    public VideoOverlay(nint host, FrameworkElement root)
    {
        var source = ElementCompositionPreview.GetElementVisual(root);
        var c = source.Compositor;
        _scene = c.CreateContainerVisual();
        // The projected bars are only pixels. Disable hit testing on the
        // complete mirror tree, leaving the original XAML controls interactive.
        _scene.IsHitTestVisible = false;
        _header = new Band(_scene, source);
        _footer = new Band(_scene, source);
        _island = ContentIsland.Create(_scene);
        try
        {
            _island.IsIslandEnabled = false;
            _island.IsHitTestVisibleWhenTransparent = false;
            _bridge = DesktopChildSiteBridge.Create(c, Microsoft.UI.Win32Interop.GetWindowIdFromWindow(host));
            _bridge.Connect(_island);
            _bridge.Disable();
        }
        catch
        {
            _bridge?.Dispose();
            _island.Dispose();
            throw;
        }
    }

    public void Arrange(VideoLayout frame, double scale, double top, double bottom)
    {
        // The site takes physical pixels, the visual tree takes logical pixels.
        float width = (float)(frame.Width / scale), height = (float)(frame.Height / scale);
        _scene.Size = new Vector2(width, height);
        _headerHeight = (float)top;
        _footerTop = height - (float)bottom;
        UpdateBands();
        _bridge.MoveAndResize(new Windows.Graphics.RectInt32(0, 0, frame.Width, frame.Height));
        _bridge.MoveInZOrderAtTop();
        if (!_bridge.IsVisible) _bridge.Show();
    }

    // Only during a view change, project the live library between the bars
    // as well. The decoder's swap chain stays at exactly the same size.
    public void ProjectPage(bool show)
    {
        if (show == _projectPage) return;
        _projectPage = show;
        UpdateBands();
    }

    private void UpdateBands()
    {
        // Sample a single surface during a transition. Two independently
        // rounded captures can leave a seam at the top of the transport.
        var size = _scene.Size;
        _footer.SetBounds(_footerTop, size.X, _projectPage ? 0 : size.Y - _footerTop);
        _header.SetBounds(0, size.X, _projectPage ? size.Y : _headerHeight);
    }

    public void Dispose()
    {
        _header.Detach();
        _footer.Detach();
        _bridge.Dispose();
        _island.Dispose();
    }
}
