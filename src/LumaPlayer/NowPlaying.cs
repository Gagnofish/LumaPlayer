using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static string NowPlayingTitle => Pick("Now playing", "正在播放");
    private const double NowInset = 4;
    private const double NowTitleInset = 12;
    private const double NowTileHeight = 72;
    private const double NowHeight = NowTileHeight + 2 * NowInset;
    private readonly TextBlock _nowPlaying = Text("", 20, true);
    private readonly Grid _nowSlot = new();
    private readonly Grid _nowContent = Columns(-1, 0);
    private readonly Grid _nowTile = new()
    {
        Height = NowTileHeight, CornerRadius = new(4), Margin = new(0, 0, 7, 0),
        VerticalAlignment = V.Center
    };
    private readonly Image _nowArtwork = new() { Stretch = Stretch.Uniform };
    private readonly FontIcon _nowPlaceholder = Icon("\uE8B2", 20);
    private string? _nowArtworkPath;
    private (Location Page, string? Detail, string? Group, int Start, double Offset)? _browsePosition;

    private void SetupNowPlaying()
    {
        // Clip moving text at the transport boundary. Its button can resize
        // independently without scaling the glyphs or clipping a short title.
        var group = _nowSlot.Place(new Grid
        {
            HorizontalAlignment = H.Left, VerticalAlignment = V.Bottom,
            Height = NowHeight, Margin = new(0, 0, 0, NowInset)
        });
        var button = _nowButton = group.Place(SubtleButton(new Grid(),
            $"{NowPlayingTitle} (Ctrl+N)", ToggleNowPlaying, double.NaN, NowHeight));
        button.HorizontalAlignment = H.Stretch;
        button.CornerRadius = new(4);
        group.Place(_nowContent);
        _nowContent.IsHitTestVisible = false;
        // The video HWND can be positioned before the next XAML arrange
        // when animations are off. Never move its origin with the title.
        _nowContent.Margin = new(NowInset);
        _nowPlaceholder.Foreground = White;
        _nowTile.Place(_nowPlaceholder);
        _nowTile.Place(_nowArtwork);
        _nowContent.Place(_nowTile);
        _nowContent.Place(_nowPlaying, 1);
        var clip = new RectangleGeometry();
        _nowSlot.Clip = clip;
        _nowSlot.SizeChanged += (_, e) =>
        {
            group.MaxWidth = e.NewSize.Width;
            clip.Rect = new(new(), e.NewSize);
        };
        AutomationProperties.SetName(button, NowPlayingTitle);
        AutomationProperties.SetAcceleratorKey(button, "Ctrl+N");
        AutomationProperties.SetAutomationId(button, "TransportNowPlaying");
        AutomationProperties.SetAutomationId(_nowTile, "NowPlayingPreview");
        _nowTile.SizeChanged += (_, _) => { if (!_playingView && _viewSwitch == null) MoveVideo(); };
        // Reuse the cover already decoded for the audio view.
        _audioImage.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) =>
        {
            if (_nowArtworkPath is { } path && MediaLibrary.IsAudio(path)) SetNowArtwork(_audioImage.Source);
        });
    }

    private void ToggleNowPlaying()
    {
        if (CurrentFile == null || _modal || _closing || _picking || _installing || _scrub.Active) return;
        ShowVideo(!_playingView, transition: true);
    }

    private void FitNowPlaying(int width)
    {
        var file = CurrentFile;
        bool visible = file != null && !_mini && (width >= 490 || _stillImage);
        _nowContent.Visibility = _nowButton.Visibility = visible ? Visibility.Visible : Collapsed;
        // In the browser the centered cluster omits the skip buttons. Keep
        // the same right edge as in playback, including compact spacing.
        int reserve = !_playingView && !_stillImage && width >= 740 ? width < 1000 ? 36 : 44 : 0;
        _nowSlot.Margin = new(0, 0, 2 + reserve, 0);
        _nowPlaying.FontSize = width < 680 ? 16 : 20;
        bool audio = file != null && MediaLibrary.IsAudio(file);
        _nowTile.Width = audio || _pictureFile ? 72 : 128;
        bool preview = visible && !_playingView && width >= 680;
        _nowTile.Visibility = preview ? Visibility.Visible : Collapsed;
        const double extra = NowTitleInset - NowInset;
        _nowPlaying.Margin = preview ? new(0, 0, 2, 0) : new(extra, 0, extra, 0);
        _nowPlaying.TextAlignment = preview ? TextAlignment.Left : TextAlignment.Center;
        if (_nowArtworkPath == file) return;
        _nowArtworkPath = null;
        SetNowArtwork(null);
        if (!preview || file == null) return;

        _nowArtworkPath = file;
        // The live video has its own opaque, rounded HWND. A backing panel
        // or film icon here would flash when that window changes size.
        _nowTile.Background = audio || _pictureFile ? Brush(0xFF141414) : null;
        if (!audio && !_pictureFile) { _nowPlaceholder.Visibility = Collapsed; return; }
        _nowPlaceholder.Glyph = audio ? "\uE8D6" : "\uE8B9";
        if (audio) SetNowArtwork(_audioImage.Source);
        else if (_pictureFile && !MpvPlayer.IsWebMedia(file)) LoadNowArtwork(file);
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
