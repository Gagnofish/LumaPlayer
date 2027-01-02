using Windows.Foundation;
using Windows.Graphics;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Only used by the isolated playback diagnostic. Exercise the installed
    // WinUI tree and native child window, including both sides of each reflow.
    private async Task CheckResizeAsync()
    {
        var original = AppWindow.ClientSize;
        var scale = _root.XamlRoot.RasterizationScale;
        int Pixels(double dip) => (int)Math.Round(dip * scale);
        Point At(FrameworkElement control, double fraction = .5) => control.TransformToVisual(_root)
            .TransformPoint(new(control.ActualWidth * fraction, control.ActualHeight / 2));
        void Near(double actual, double expected, string label)
        {
            if (!double.IsFinite(actual) || Math.Abs(actual - expected) > 1.5)
                throw new InvalidOperationException($"{label} at {_root.ActualWidth}: {actual:F2}, expected {expected:F2}");
        }
        async Task Resize(SizeInt32 size)
        {
            // Use the observed frame insets. ResizeClient can add the standard
            // non-client title even though this window extends into that area.
            var window = AppWindow.Size;
            var client = AppWindow.ClientSize;
            AppWindow.Resize(new(size.Width + window.Width - client.Width,
                size.Height + window.Height - client.Height));
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(32);
                if (Math.Abs(Pixels(_root.ActualWidth) - size.Width) <= 1 &&
                    Math.Abs(Pixels(_root.ActualHeight) - size.Height) <= 1 && !_videoLayoutPending) return;
            }
            throw new TimeoutException($"Resize to {size.Width} x {size.Height}, client " +
                $"{AppWindow.ClientSize.Width} x {AppWindow.ClientSize.Height}, XAML " +
                $"{_root.ActualWidth} x {_root.ActualHeight}, scale {scale}, pending {_videoLayoutPending}");
        }
        async Task ResizePreview(SizeInt32 size)
        {
            // A timer tick must not be needed to catch up after layout. The
            // sample is paused, so test the native child with polling stopped.
            _timer.Stop();
            try
            {
                await Resize(size);
                bool visible = _layout?.Transport >= 680;
                if (_surface == null || _surface.PreviewVisible != visible)
                    throw new InvalidOperationException("Stale preview at compact width");
                if (!visible) return;
                var origin = new System.Drawing.Point();
                var preview = new System.Drawing.Point();
                if (!ClientToScreen(_hwnd, ref origin) || !ClientToScreen(_surface.Handle, ref preview))
                    throw new InvalidOperationException("Missing preview window");
                var tile = _nowTile.TransformToVisual(_root).TransformPoint(new());
                Near(preview.X - origin.X, Pixels(tile.X), "Preview left");
                Near(preview.Y - origin.Y, AppWindow.ClientSize.Height - Pixels(_root.ActualHeight - tile.Y), "Preview top");
            }
            finally { _timer.Start(); }
        }
        int[] widths = [968, 950, 941, 939, 940, 927, 900, 831, 829, 739, 734, 678, 610, 540];
        foreach (bool playback in new[] { true, false })
        {
            if (!playback)
            {
                ShowVideo(false);
                await Task.Delay(400);
            }
            double? buttonWidth = null;
            foreach (var width in widths.Concat(widths.Reverse()))
            {
                int height = Math.Clamp(width * 2 / 3, 380, 620);
                var size = new SizeInt32(Pixels(width), Pixels(height));
                if (playback) await Resize(size);
                else await ResizePreview(size);
                double y = playback ? 16 : 23;
                var arrow = (FrameworkElement)_back.Content;
                Near(At(arrow).X, 24, "Back arrow X");
                Near(At(_back, 0).X, playback ? 0 : 10, "Back left edge");
                Near(At(_back, 1).X, playback ? 48 : 38, "Back right edge");
                Near(At(_back).Y - _back.ActualHeight / 2, playback ? 0 : y - 14, "Back top edge");
                Near(_back.ActualHeight, playback ? _titleBar.ActualHeight : 28, "Back hover height");
                if (!playback) Near(_back.ActualWidth, _back.ActualHeight, "Square Back hover");
                if (!_back.CornerRadius.Equals(playback ? new CornerRadius(0) : _volumeButton.CornerRadius))
                    throw new InvalidOperationException("Unexpected Back hover corners");
                Near(At(_brand).X, 68, "Icon X");
                Near(At(_title, 0).X, 88, "Title X");
                foreach (FrameworkElement item in new FrameworkElement[] { arrow, _brand, _title })
                    Near(At(item).Y, y, "Title row Y");
                Near(At(_play).X, _root.ActualWidth / 2, "Play center");
                Near(At(_play).Y, _root.ActualHeight - 42, "Play bottom inset");
                if (playback)
                {
                    if (_pageBackground.Visibility != Collapsed)
                        throw new InvalidOperationException("Page background visible over video");
                    var frame = _surface?.Frame ?? throw new InvalidOperationException("Missing video frame");
                    Near(frame.Width, AppWindow.ClientSize.Width, "Video width");
                    Near(frame.Height, AppWindow.ClientSize.Height, "Video height");
                    Near(frame.Top, Pixels(32), "Video top");
                    Near(frame.Bottom, AppWindow.ClientSize.Height - Pixels(117), "Video bottom");
                }
                else
                {
                    // The page overlaps the title row in restored windows.
                    // A second translucent fill there creates a horizontal band.
                    if (_pageBackground.Visibility != Visibility.Visible || _pageBackground.Background == null ||
                        _body.Background != null || Grid.GetRowSpan(_pageBackground) != 3)
                        throw new InvalidOperationException("Expected a single page background");
                    Near(At(_pageBackground, 1).X, _root.ActualWidth, "Background right edge");
                    Near(At(_pageBackground).Y - _pageBackground.ActualHeight / 2, 0, "Background top");
                    Near(_pageBackground.ActualHeight, _root.ActualHeight - _transport.ActualHeight, "Background height");
                    var left = At(_openFile, 0).X;
                    var right = At(_openFile, 1).X;
                    buttonWidth ??= right - left;
                    Near(right - left, buttonWidth.Value, "Open file width");
                    if (right > _root.ActualWidth || left < _pageBackground.Margin.Left ||
                        right - left < 132 || At(_openFile).Y + _openFile.ActualHeight / 2 > At(_transport).Y - 57)
                        throw new InvalidOperationException($"Clipped Open file at {width}");
                }
            }
        }
        await CheckAboutAsync();
        await Resize(new(Pixels(540), Pixels(380)));
        await CheckAboutAsync();
        ShowVideo(true);

        // Exercise the audio layout in the installed tree. Suspend the sample
        // poll so its video dimensions don't collapse the artwork mid-test.
        _timer.Stop();
        var before = (_audio.Visibility, _audioImage.Width, _audioImage.Height, _audioDetail.Text);
        try
        {
            _audio.Visibility = Visibility.Visible;
            _audioImage.Width = _audioImage.Height = 300;
            _audioDetail.Text = "FLAC";
            Rect Bounds(FrameworkElement element) => element.TransformToVisual(_audio)
                .TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight));
            foreach (int height in new[] { 620, 380, 620 })
            {
                await Resize(new(Pixels(540), Pixels(height)));
                // The client can reach its new size before the newly visible
                // audio grid has participated in its first arrange pass.
                _root.UpdateLayout();
                if (_audio.Visibility != Visibility.Visible || _audio.ActualWidth == 0)
                    throw new InvalidOperationException("Audio grid was not arranged for the album art check");
                var cover = Bounds(_audioImage);
                var title = Bounds(_audioTitle);
                var detail = Bounds(_audioDetail);
                Near(cover.Width, cover.Height, "Square album art");
                Near(cover.X + cover.Width / 2, _audio.ActualWidth / 2, "Album art center");
                if (height == 620) Near(cover.Width, 300, "Full album art");
                if (cover.Top < 0 || cover.Height <= 0 || cover.Bottom >= title.Top ||
                    title.Height <= 0 || title.Bottom >= detail.Top || detail.Height <= 0 ||
                    detail.Bottom > _audio.ActualHeight || (height == 380 && cover.Height >= 300))
                    throw new InvalidOperationException($"Clipped album art or track labels at {height}");
            }
        }
        finally
        {
            (_audio.Visibility, _audioImage.Width, _audioImage.Height, _audioDetail.Text) = before;
            _timer.Start();
        }
        await Resize(original);
        StartupLog.Mark($"PASS resize, title, transport and video bounds {UiText.LanguageTag}");
    }
}
