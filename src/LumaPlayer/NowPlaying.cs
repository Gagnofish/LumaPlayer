using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static string NowPlayingTitle => Pick("Now playing", "正在播放");
    private readonly TextBlock _nowPlaying = Text("", 20, true);
    private readonly Grid _nowTile = new()
    {
        Height = 72, CornerRadius = new(4), Margin = new(0, 0, 7, 0),
        Background = Brush(0xFF141414), VerticalAlignment = V.Center
    };
    private readonly Image _nowArtwork = new() { Stretch = Stretch.Uniform };
    private readonly FontIcon _nowPlaceholder = Icon("\uE8B2", 20);
    private string? _nowArtworkPath;
    private (Location Page, string? Detail, string? Group, int Start, double Offset)? _browsePosition;

    private Button NowPlayingButton()
    {
        var row = Columns(-1, 0);
        _nowPlaceholder.Foreground = White;
        _nowTile.Place(_nowPlaceholder);
        _nowTile.Place(_nowArtwork);
        row.Place(_nowTile);
        row.Place(_nowPlaying, 1);
        var button = ButtonOf(row, $"{NowPlayingTitle} (Ctrl+N)", ToggleNowPlaying, double.NaN, 80);
        button.HorizontalContentAlignment = button.HorizontalAlignment = H.Left;
        button.VerticalContentAlignment = V.Center;
        button.CornerRadius = new(4);
        button.Padding = new(4, 0, 6, 0);
        AutomationProperties.SetName(button, NowPlayingTitle);
        AutomationProperties.SetAcceleratorKey(button, "Ctrl+N");
        AutomationProperties.SetAutomationId(button, "TransportNowPlaying");
        // Reuse the cover already decoded for the audio view.
        _audioImage.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) =>
        {
            if (_nowArtworkPath is { } path && MediaLibrary.IsAudio(path)) SetNowArtwork(_audioImage.Source);
        });
        return button;
    }

    private void ToggleNowPlaying()
    {
        if (CurrentFile == null || _modal || _closing || _picking || _installing || _scrub.Active) return;
        ShowVideo(!_playingView);
    }

    private void FitNowPlaying(int width)
    {
        var file = CurrentFile;
        bool visible = file != null && !_mini && (width >= 490 || _stillImage);
        _nowButton.Visibility = visible ? Visibility.Visible : Collapsed;
        _nowButton.Margin = new(_playingView ? -4 : -9, 0, 12, 0);
        _nowButton.Height = _playingView ? 44 : 80;
        _nowPlaying.FontSize = width < 680 ? 16 : 20;
        bool preview = visible && !_playingView && width >= 680;
        _nowTile.Visibility = preview ? Visibility.Visible : Collapsed;
        if (_nowArtworkPath == file) return;
        _nowArtworkPath = null;
        SetNowArtwork(null);
        if (!preview || file == null) return;

        _nowArtworkPath = file;
        var audio = MediaLibrary.IsAudio(file);
        _nowTile.Width = audio || _pictureFile ? 72 : 128;
        _nowPlaceholder.Glyph = audio ? "\uE8D6" : _pictureFile ? "\uE8B9" : "\uE8B2";
        if (audio) SetNowArtwork(_audioImage.Source);
        else if (!MpvPlayer.IsWebMedia(file)) LoadNowArtwork(file);
    }

    private void SetNowArtwork(ImageSource? source)
    {
        _nowArtwork.Source = source;
        _nowPlaceholder.Visibility = source == null ? Visibility.Visible : Collapsed;
    }

    private async void LoadNowArtwork(string file)
    {
        // Share the library's worker limit. A quick skip may change the
        // current item while a thumbnail provider is still reading a file.
        bool Current() => !_closing && file == _nowArtworkPath && file == CurrentFile;
        try
        {
            await _thumbnailSlots.WaitAsync(_shutdownToken.Token);
            try
            {
                if (!Current()) return;
                var bytes = await ShellMedia.ArtworkAsync(file);
                if (!Current() || bytes is not { Length: > 0 }) return;
                using var buffer = new MemoryStream(bytes);
                using var stream = buffer.AsRandomAccessStream();
                var source = new BitmapImage { DecodePixelWidth = 256 };
                await source.SetSourceAsync(stream);
                if (Current()) SetNowArtwork(source);
            }
            finally { _thumbnailSlots.Release(); }
        }
        catch (Exception) { /* Keep the media icon if the shell has no preview. */ }
    }

    private void RememberBrowsePage()
    {
        _browsePosition = _content.IsHitTestVisible && _content.Content is ScrollViewer page
            ? (_page, _detail, _group, _pageStart, page.VerticalOffset) : null;
    }

    private void RestoreBrowsePage()
    {
        var saved = _browsePosition;
        _browsePosition = null;
        if (saved is not { } position || position.Page != _page || position.Detail != _detail ||
            position.Group != _group || position.Start != _pageStart)
        {
            RenderPage(false);
            return;
        }
        // Settings keeps its expanded cards. Media lists need fresh rows
        // because the queue or current track may have changed during playback.
        if (_page == Location.Settings) return;
        RenderPage(false);
        if (position.Offset <= 0 || _content.Content is not ScrollViewer page) return;
        void Restore(object sender, RoutedEventArgs? args)
        {
            page.Loaded -= Restore;
            if (!_closing && !_playingView && ReferenceEquals(_content.Content, page))
                page.ChangeView(null, Math.Min(position.Offset, page.ScrollableHeight), null, true);
        }
        if (page.IsLoaded) Restore(page, null);
        else page.Loaded += Restore;
    }
}
