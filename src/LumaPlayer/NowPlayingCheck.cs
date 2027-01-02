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
            Click();
            await Wait(() => _playingView && _nowTile.Visibility == Collapsed && _surface?.Frame != null, "open");
            Click();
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
        await Wait(() => _playingView && _surface?.Frame != null, "return to clip");
        StartupLog.Mark($"PASS Now playing {UiText.LanguageTag} preview, Ctrl+N, results, scroll and paused position");
    }
}
