using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Invoke the installed player's own controls against the paused test clip.
    private async Task CheckNowPlayingAsync()
    {
        static async Task Wait(Func<bool> done, string step)
        {
            for (int i = 0; i < 100 && !done(); i++) await Task.Delay(32);
            if (!done()) throw new TimeoutException("Now playing " + step);
        }
        void Click()
        {
            if (!_nowButton.IsEnabled || _nowButton.Visibility != Visibility.Visible ||
                FrameworkElementAutomationPeer.CreatePeerForElement(_nowButton)?.GetPattern(PatternInterface.Invoke)
                    is not IInvokeProvider command)
                throw new InvalidOperationException("Missing Now playing button");
            command.Invoke();
        }

        var player = _player ?? throw new InvalidOperationException("Missing test clip");
        var generation = player.FileGeneration;
        var position = player.Position;
        var files = _files;
        var depth = _trail.Count;
        async Task CheckSwitch(bool video)
        {
            await Wait(() => _playingView == video, "change view");
            if (_accessibility.AnimationsEnabled)
            {
                if (_viewSwitch == null) throw new InvalidOperationException("Missing view transition");
                if (_switchBackdrop.Visibility != Visibility.Visible || Grid.GetRow(_switchBackdrop) != 0 ||
                    Grid.GetRowSpan(_switchBackdrop) != _root.RowDefinitions.Count ||
                    _switchHeader.Visibility != Visibility.Visible || _switchFooter.Visibility != Visibility.Visible ||
                    _switchFooterTint.Visibility != Visibility.Visible)
                    throw new InvalidOperationException("View transition leaves an uncovered control row");
                await Wait(() =>
                {
                    if (_surface is { ProjectionPending: true } surface && video &&
                        (GetWindowRgnBox(surface.Handle, out var mask) == 0 || mask.Width > 1 || mask.Height > 1 ||
                         _switchBackdrop.Opacity < .999))
                        throw new InvalidOperationException("Video exposed before the control surface was ready");
                    if (!video && _viewSwitch != null && _nowTile.Visibility == Visibility.Visible &&
                        _nowPlaceholder.Visibility == Visibility.Visible)
                        throw new InvalidOperationException("Placeholder shown during the live preview transition");
                    return _viewSwitch == null;
                }, "finish view transition");
            }
            if (_viewSwitch != null || _surface?.ProjectionPending == true || _switchBackdrop.Visibility != Collapsed ||
                _switchHeader.Visibility != Collapsed || _switchFooter.Visibility != Collapsed ||
                _switchFooterTint.Visibility != Collapsed ||
                !_navigation.IsHitTestVisible || _navigation.Visibility != (video ? Collapsed : Visibility.Visible) ||
                _navigation.Opacity != 1 || _nowTile.Opacity != 1 || _nowButton.RenderTransform is ScaleTransform { ScaleX: not 1 } ||
                _nowPlaying.RenderTransform is TranslateTransform { X: not 0 })
                throw new InvalidOperationException("View transition did not restore layout");
            if (video) await Wait(() => _surface?.Frame != null, "video after transition");
            else if (_surface?.Frame != null) throw new InvalidOperationException("Video still covers browser");
            if (!video && _layout?.Transport >= 680)
            {
                await Wait(() => _surface?.PreviewVisible == true, "live preview");
                double scale = _root.XamlRoot.RasterizationScale;
                var host = new System.Drawing.Point();
                var videoOrigin = new System.Drawing.Point();
                var button = _nowButton.TransformToVisual(_root).TransformPoint(new());
                int Px(double dip) => (int)Math.Round(dip * scale);
                if (!GetClientRect(_surface!.Handle, out var rect) || !GetClientRect(_hwnd, out var client) ||
                    !ClientToScreen(_hwnd, ref host) || !ClientToScreen(_surface.Handle, ref videoOrigin) ||
                    rect.Width != Px(_nowTile.ActualWidth) || rect.Height != Px(_nowTile.ActualHeight))
                    throw new InvalidOperationException("The mpv window does not fill the preview");
                // Measure from the client bottom independently of the XAML
                // origin. An origin mismatch used to pass with 3/5 px padding.
                int left = videoOrigin.X - host.X - Px(button.X);
                int top = videoOrigin.Y - host.Y - (client.Height - Px(_root.ActualHeight - button.Y));
                int bottom = Px(_nowButton.ActualHeight) - rect.Height - top;
                if (left != Px(NowInset) || top != left || bottom != left)
                    throw new InvalidOperationException($"Now playing preview padding {left}/{top}/{bottom}px");
                StartupLog.Mark($"PASS live preview padding {left}/{top}/{bottom}px");
            }
        }
        if (AutomationProperties.GetAcceleratorKey(_nowButton) != "Ctrl+N" ||
            _root.KeyboardAccelerators.Count(key => key.Key == VirtualKey.N &&
                key.Modifiers == VirtualKeyModifiers.Control) != 1)
            throw new InvalidOperationException("Missing Now playing shortcut");

        // Give the search results enough rows to scroll. Only the bundled
        // sample is loaded into mpv, and no files or history are written.
        const string query = "Luma-test";
        _files = [.. files, .. Enumerable.Range(1, 24).Select(n => $"{query}-{n}.mkv")];
        try
        {
            _search.Text = query;
            Navigate(Location.Results, query, remember: false);
            await Wait(() => _pageMotion == null && _content.Content is ScrollViewer { ScrollableHeight: > 100 },
                "search results");
            var list = (ScrollViewer)_content.Content;
            list.ChangeView(null, 100, null, true);
            await Wait(() => Math.Abs(list.VerticalOffset - 100) <= 1, "scroll results");
            if (_layout?.Transport >= 680 && (_nowTile.Visibility != Visibility.Visible ||
                Math.Abs(_nowTile.ActualWidth - 128) > 1 || Math.Abs(_nowTile.ActualHeight - 72) > 1 ||
                _nowPlaying.ActualWidth <= 0 || _nowArtworkPath != CurrentFile))
                throw new InvalidOperationException("Missing Now playing preview or title");
            var box = _nowButton.TransformToVisual(_root).TransformBounds(
                new(0, 0, _nowButton.ActualWidth, _nowButton.ActualHeight));
            Click();
            await CheckSwitch(true);
            var playing = _nowButton.TransformToVisual(_root).TransformBounds(
                new(0, 0, _nowButton.ActualWidth, _nowButton.ActualHeight));
            double inset = _root.ActualHeight - box.Bottom;
            if (Math.Abs(box.X - 4) > .5 || Math.Abs(inset - box.X) * _root.XamlRoot.RasterizationScale > 1.1 ||
                Math.Abs(playing.X - box.X) > 1.5 ||
                Math.Abs(playing.Y - box.Y) > 1.5 || Math.Abs(playing.Height - 80) > 1 || Math.Abs(box.Height - 80) > 1)
                throw new InvalidOperationException($"Now playing target moved: {box} to {playing}");
            if (_nowTile.Visibility != Collapsed) throw new InvalidOperationException("Visible preview over video");
            void CheckTitle(bool trimmed)
            {
                _root.UpdateLayout();
                var x = _nowPlaying.TransformToVisual(_nowButton).TransformPoint(new()).X;
                double right = _nowButton.ActualWidth - _nowPlaying.ActualWidth - x;
                if (_nowPlaying.IsTextTrimmed != trimmed || _nowPlaying.TextAlignment != TextAlignment.Center ||
                    Math.Abs(x - right) * _root.XamlRoot.RasterizationScale > 1.01 || Math.Abs(x - NowTitleInset) > 1 ||
                    (!trimmed && Math.Abs(_nowPlaying.ActualWidth + 2 * NowTitleInset - _nowButton.ActualWidth) > 1.5))
                    throw new InvalidOperationException($"Title insets {x}/{right}, trimmed={_nowPlaying.IsTextTrimmed}");
            }
            var shortTitle = _nowPlaying.Text;
            CheckTitle(false);
            _nowPlaying.Text = new string('W', 90);
            CheckTitle(true);
            _nowPlaying.Text = shortTitle;
            CheckTitle(false);
            Click();
            await CheckSwitch(false);
            await Wait(() => !_playingView && _pageMotion == null && _content.Content is ScrollViewer restored &&
                Math.Abs(restored.VerticalOffset - 100) <= 1, "restore scroll");
            if (_search.Text != query || _page != Location.Results || _detail != query || _trail.Count != depth ||
                !player.Paused || player.FileGeneration != generation || Math.Abs(player.Position - position) > .02)
                throw new InvalidOperationException("Now playing changed navigation or playback");
        }
        finally { _files = files; }
        Navigate(Location.Home, remember: false);
        await Wait(() => _pageMotion == null && ReferenceEquals(_content.Content, _home), "return home");
        ToggleNowPlaying();
        await CheckSwitch(true);
        ToggleNowPlaying();
        await Task.Delay(65);
        ToggleNowPlaying();
        await CheckSwitch(true);
        StartupLog.Mark($"PASS view transition {UiText.LanguageTag}, both directions and reversal, animations={_accessibility.AnimationsEnabled}");
        StartupLog.Mark($"PASS Now playing {UiText.LanguageTag} preview, Ctrl+N, results, scroll and paused position");
    }
}
