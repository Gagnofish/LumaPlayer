using Microsoft.UI.Xaml.Media.Animation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Border _switchBackdrop = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchHeader = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchFooter = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private readonly Border _switchFooterTint = new() { Visibility = Collapsed, IsHitTestVisible = false };
    private Storyboard? _viewSwitch;

    private void BeginViewSwitch(double from, double backdrop)
    {
        if (_viewSwitch is not { } motion) return;
        // Keep the live video at full resolution. Crossfade the actual browser
        // over it, anchored near the thumbnail. No frame capture or player seek.
        double to = _playingView ? 0 : 1;
        var duration = TimeSpan.FromMilliseconds(Math.Max(90, 300 * Math.Abs(to - from)));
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
            _surface?.ProjectPage(true);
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

            // Only the label and thumbnail travel. The timeline, play button
            // and hit targets keep their final positions throughout the switch.
            if (_layout?.Transport >= 680)
            {
                var title = new TranslateTransform();
                _nowPlaying.RenderTransform = title;
                double offset = _nowTile.Width + _nowTile.Margin.Right;
                Animate(title, "X", (from - to) * offset, 0);
                if (!_playingView)
                {
                    var tile = new ScaleTransform { CenterX = _nowTile.Width / 2, CenterY = _nowTile.Height / 2 };
                    _nowTile.RenderTransform = tile;
                    Animate(tile, "ScaleX", .75 + .25 * from, 1);
                    Animate(tile, "ScaleY", .75 + .25 * from, 1);
                    Animate(_nowTile, "Opacity", from, 1);
                }
            }
            motion.Completed += (_, _) =>
            {
                if (motion == _viewSwitch) EndViewSwitch();
            };
            motion.Begin();
        }
        catch (Exception e)
        {
            StartupLog.Mark($"View transition unavailable ({e.HResult:X8})");
            EndViewSwitch();
        }
    }

    private void EndViewSwitch(bool reversing = false)
    {
        if (_viewSwitch is not { } motion) return;
        _viewSwitch = null;
        motion.Stop();
        _switchHeader.Visibility = _switchFooter.Visibility = _switchBackdrop.Visibility = Collapsed;
        _switchFooterTint.Visibility = Collapsed;
        _navigation.IsHitTestVisible = true;
        _navigation.Visibility = _pageBackground.Visibility = _playingView ? Collapsed : Visibility.Visible;
        _navigation.ClearValue(UIElement.RenderTransformProperty);
        _nowPlaying.ClearValue(UIElement.RenderTransformProperty);
        _nowTile.ClearValue(UIElement.RenderTransformProperty);
        // A second click should reverse the existing full-size projection
        // without first resizing mpv to the thumbnail for a single frame.
        if (reversing) return;
        if (!_playingView && !_closing) MoveVideo();
        _surface?.ProjectPage(false);
        if (!_closing) TintChrome();
    }
}
