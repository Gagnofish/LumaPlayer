using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Hosting;
using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Border _switchBackdrop = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchHeader = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchFooter = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchFooterTint = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private Storyboard? _viewSwitch;

    private void BeginViewSwitch(double from, double backdrop, double highlightWidth)
    {
        if (_viewSwitch is not { } motion) return;
        // Keep the live video at full resolution. Crossfade the actual browser
        // over it, anchored near the thumbnail. No frame capture or player seek.
        double to = _playingView ? 0 : 1;
        bool opening = _playingView && _loading;
        var duration = TimeSpan.FromMilliseconds(opening ? 100 : Math.Max(90, 300 * Math.Abs(to - from)));
        void Animate(DependencyObject target, string property, double start, double end, double fraction = 1)
        {
            var animation = new DoubleAnimation
            {
                From = start, To = end, Duration = duration * fraction,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            motion.Children.Add(animation);
        }

        try
        {
            _switchHeader.Background = _switchFooter.Background = Brush(0xB31D1D1D);
            _switchFooterTint.Background = _pageBackground.Background;
            _switchFooterTint.Visibility = Visibility.Visible;
            _switchBackdrop.Background = Brush(_root.ActualTheme == ElementTheme.Dark ? 0xFF202020u : 0xFFF3F3F3u);
            _switchHeader.Visibility = _switchFooter.Visibility = _switchBackdrop.Visibility = Visibility.Visible;
            _navigation.IsHitTestVisible = !_playingView;
            var zoom = new ScaleTransform { CenterX = 72, CenterY = _root.ActualHeight - _transport.ActualHeight };
            _navigation.RenderTransform = zoom;
            Animate(zoom, "ScaleX", .96 + .04 * from, .96 + .04 * to);
            Animate(zoom, "ScaleY", .96 + .04 * from, .96 + .04 * to);
            // Mask the previous frame early, before the library text settles.
            Animate(_switchBackdrop, "Opacity", backdrop, to, _playingView ? 1 : .45);
            foreach (var layer in new UIElement[] { _navigation, _pageBackground, _switchFooterTint })
                Animate(layer, "Opacity", from, to);
            if (_playingView && _audio.Visibility == Visibility.Visible) Animate(_audio, "Opacity", 1 - from, 1);

            // Slide the label and size its highlight on the same clock. The
            // text and artwork are outside the scaled button so they stay sharp.
            if (_layout?.Transport >= 680)
            {
                _nowContent.Measure(new(_nowSlot.ActualWidth, NowHeight));
                var width = _nowContent.DesiredSize.Width;
                if (highlightWidth > 0 && width > 0 && Math.Abs(highlightWidth - width) > 1)
                {
                    var feedback = new ScaleTransform { ScaleX = highlightWidth / width };
                    _nowButton.RenderTransform = feedback;
                    Animate(feedback, "ScaleX", feedback.ScaleX, 1);
                }
                var offset = _nowTile.Width + _nowTile.Margin.Right + NowInset - NowTitleInset;
                var title = new TranslateTransform { X = (from - to) * offset };
                _nowPlaying.RenderTransform = title;
                Animate(title, "X", title.X, 0);
                if (!_playingView && _nowTile.Background != null)
                {
                    var tile = new ScaleTransform { CenterX = _nowTile.Width / 2, CenterY = _nowTile.Height / 2 };
                    _nowTile.RenderTransform = tile;
                    Animate(tile, "ScaleX", .75 + .25 * from, 1);
                    Animate(tile, "ScaleY", .75 + .25 * from, 1);
                    Animate(_nowTile, "Opacity", from, 1);
                }
            }
            motion.Completed += async (_, _) =>
            {
                if (motion != _viewSwitch) return;
                // The compositor can detach the island before processing an
                // HWND resize. Present the opaque library over a clipped host
                // before releasing the island and moving mpv into the preview.
                if (!_playingView && _surface?.MaskProjection() == true)
                    await Task.Run(DwmFlush);
                if (motion == _viewSwitch) EndViewSwitch();
            };
            if (opening || _playingView && _surface is { Frame: null } or { ProjectionPending: true } &&
                _player is { PlaybackReady: true, Width: > 0, Height: > 0 })
            {
                // Keep the library opaque until the resized island has drawn
                // the same page and controls. The fade clock starts afterwards.
                CompositionTarget.Rendered += OnSwitchRendered;
            }
            else motion.Begin();
        }
        catch (Exception e)
        {
            StartupLog.Mark($"View transition unavailable ({e.HResult:X8})");
            EndViewSwitch();
        }
    }

    [DllImport("dwmapi")]
    private static extern int DwmFlush();

    private async Task CommitOverlayAsync()
    {
        // Rendering callbacks run before presentation. Never block the
        // HWND thread while the decoder is creating or resizing its swap chain.
        await ElementCompositionPreview.GetElementVisual(_root).Compositor.RequestCommitAsync();
        await Task.Run(DwmFlush);
    }

    private async void OnFirstFrameRendered(object? sender, RenderedEventArgs args)
    {
        CompositionTarget.Rendered -= OnFirstFrameRendered;
        if (_surface is not { ProjectionPending: true, Frame: not null } surface || _viewSwitch != null) return;
        var file = _player?.FileGeneration;
        try { await CommitOverlayAsync(); }
        catch (Exception e) { StartupLog.Mark($"First frame commit unavailable ({e.HResult:X8})"); }
        if (_closing || !_playingView || _viewSwitch != null || file != _player?.FileGeneration ||
            surface.Frame == null || !surface.ProjectionPending) return;
        surface.RevealProjection();
        _backing.Background = Brush(0xFF000000);
        // The full XAML layer includes the logo. Let it fade over the
        // stationary first frame before switching back to just the bars.
        if (_launchCover != null) FadeLaunchCover();
        else _player?.ReleaseFirstFrame();
    }

    private async void OnSwitchRendered(object? sender, RenderedEventArgs args)
    {
        if (_videoLayoutPending) return;
        // A playlist click can arrive before the new file has dimensions.
        // Keep the actual page visible through decode and the first commit.
        if (_loading || _player is not { PlaybackReady: true } player ||
            !player.AudioOnly && _surface?.Frame == null) return;
        CompositionTarget.Rendered -= OnSwitchRendered;
        if (_viewSwitch is not { } motion) return;
        try
        {
            if (_surface is { ProjectionPending: true } surface)
            {
                var file = player.FileGeneration;
                await CommitOverlayAsync();
                if (_viewSwitch != motion || _closing) return;
                // Next can replace the file while this commit is in flight.
                // Let the newer file finish its own first frame before reveal.
                if (file != player.FileGeneration)
                {
                    CompositionTarget.Rendered += OnSwitchRendered;
                    return;
                }
                surface.RevealProjection();
            }
            player.ReleaseFirstFrame();
            if (_accessibility.AnimationsEnabled) motion.Begin();
            else EndViewSwitch();
        }
        catch (Exception e)
        {
            if (_viewSwitch != motion) return;
            StartupLog.Mark($"View projection unavailable ({e.HResult:X8})");
            EndViewSwitch();
        }
    }

    private void EndViewSwitch(bool reversing = false)
    {
        if (_viewSwitch is not { } motion) return;
        _viewSwitch = null;
        CompositionTarget.Rendered -= OnSwitchRendered;
        motion.Stop();
        _switchHeader.Visibility = _switchFooter.Visibility = _switchBackdrop.Visibility = Collapsed;
        _switchFooterTint.Visibility = Collapsed;
        _navigation.IsHitTestVisible = true;
        _navigation.Visibility = _pageBackground.Visibility = _playingView ? Collapsed : Visibility.Visible;
        _navigation.ClearValue(UIElement.RenderTransformProperty);
        _nowButton.ClearValue(UIElement.RenderTransformProperty);
        _nowPlaying.ClearValue(UIElement.RenderTransformProperty);
        _nowTile.ClearValue(UIElement.RenderTransformProperty);
        // A second click should reverse the existing full-size projection
        // without first resizing mpv to the thumbnail for a single frame.
        if (reversing) return;
        if (!_playingView && !_closing) MoveVideo();
        _surface?.RevealProjection();
        _surface?.ProjectPage(false);
        if (!_closing) TintChrome();
    }
}
