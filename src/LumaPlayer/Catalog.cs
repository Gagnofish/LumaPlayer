using Microsoft.UI.Xaml.Media.Imaging;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private Dictionary<string, SongMetadata> _songs = new(StringComparer.OrdinalIgnoreCase);
    private int _catalogVersion;
    private string? _group;
    private ImageSource? _fallbackImage;
    private int _musicOrder, _videoOrder, _thumbnailGeneration;
    private readonly SemaphoreSlim _thumbnailSlots = new(3);
    private readonly HashSet<Grid> _videoTiles = [];
    private const int CustomOrder = 4;
    private int _queueOrder;
    private readonly Dictionary<string, DateTimeOffset> _queueAdded = new(MediaLibrary.MediaPaths);
    private readonly Dictionary<string, int> _playlistOrders = new(StringComparer.OrdinalIgnoreCase);
    private int SortOrder => _page switch
    {
        Location.Music => _musicOrder,
        Location.Videos => _videoOrder,
        Location.Queue => _queueOrder,
        Location.Playlist => _playlistOrders.GetValueOrDefault(_detail!),
        _ => 0
    };

    private void ChangeSort(int order)
    {
        if (order == SortOrder) return;
        switch (_page)
        {
            case Location.Music: _musicOrder = order; break;
            case Location.Videos: _videoOrder = order; break;
            case Location.Playlist: _playlistOrders[_detail!] = order; break;
            case Location.Queue:
                _queueOrder = order;
                ReorderQueue(SortQueue(_files));
                FitTransport();
                break;
            default: return;
        }
        _librarySelection.Clear();
        _pageStart = 0;
        RenderPage(false);
    }

    private FrameworkElement SortSelector()
    {
        var scope = (_page, _detail);
        string[] orders = ["A - Z", "Z - A", Pick("Date added", "添加日期"), Pick("Folder", "文件夹")];
        var value = Text(SortOrder == CustomOrder ? Pick("Custom", "自定义") : orders[SortOrder], 13);
        value.Foreground = Accent;
        var sort = SubtleButton(Row(8, Text(Pick("Sort by", "排序依据"), 13), value, Icon("\uE70D", 10)),
            Pick($"Sort by {value.Text}", $"排序依据 {value.Text}"), () => { }, double.NaN, 32);
        sort.Padding = new(8, 0, 8, 0);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(sort, "MediaSort");
        sort.Flyout = DynamicMenu(menu =>
        {
            foreach (var (index, title) in orders.Index())
                menu.Items.Add(Option(title, SortOrder == index, () =>
                {
                    if ((_page, _detail) == scope) ChangeSort(index);
                }));
        });
        return sort;
    }

    private static string? MediaFolder(string path) =>
        MpvPlayer.IsWebMedia(path) ? new Uri(path).Host : Path.GetDirectoryName(path);

    private DateTimeOffset DateAdded(string path) => _page switch
    {
        Location.Playlist => _library.PlaylistAddedAt(_detail!, path),
        Location.Queue => _queueAdded.GetValueOrDefault(path),
        _ => _library.AddedAt(path)
    };

    private string[] SortedPlaylist(string name) => SortFiles(_library.Playlists.GetValueOrDefault(name) ?? [],
        _playlistOrders.GetValueOrDefault(name), path => _library.PlaylistAddedAt(name, path));

    private string[] SortQueue(string[] paths) => _queueOrder == CustomOrder ? paths :
        SortFiles(paths, _queueOrder, path => _queueAdded.GetValueOrDefault(path));

    private string[] SortFiles(IEnumerable<string> paths) => SortFiles(paths, SortOrder, _library.AddedAt);

    private string[] SortFiles(IEnumerable<string> paths, int order, Func<string, DateTimeOffset> added)
    {
        string TitleOf(string path) => _songs.GetValueOrDefault(path)?.Title ?? FileLabel(path);
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        var sorted = order switch
        {
            1 => paths.OrderByDescending(TitleOf, comparer),
            2 => paths.OrderByDescending(added).ThenBy(TitleOf, comparer),
            3 => paths.OrderBy(MediaFolder, comparer).ThenBy(TitleOf, comparer),
            _ => paths.OrderBy(TitleOf, comparer)
        };
        return sorted.ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private const double VideoRowHeight = 56;
    private const double VideoTileWidth = 80;
    private const double VideoRowInset = (VideoRowHeight - VideoTileWidth * 9 / 16) / 2;

    // WinUI rounds the combined vertical margin separately from the left
    // edge. Snap one edge first so 5.5 DIP cannot become 6/6/5 or 8/8/9 px.
    private static void FitVideoTile(Grid tile, double scale)
    {
        var gap = Math.Round(VideoRowInset * scale, MidpointRounding.AwayFromZero) / scale;
        if (tile.Margin.Left != gap) tile.Margin = new(gap, gap, 0, gap);
    }

    private Grid VideoThumbnail(string path)
    {
        var tile = new Grid
        {
            Width = VideoTileWidth, CornerRadius = new(4), Background = Brush(0x21808080),
            HorizontalAlignment = H.Left
        };
        FitVideoTile(tile, _root.XamlRoot?.RasterizationScale ?? 1);
        tile.Loaded += (_, _) =>
        {
            _videoTiles.Add(tile);
            FitVideoTile(tile, tile.XamlRoot.RasterizationScale);
        };
        tile.Unloaded += (_, _) => _videoTiles.Remove(tile);
        var fallback = tile.Place(Icon("\uE8B2", 18));
        var image = tile.Place(new Image { Stretch = Stretch.UniformToFill });
        int generation = _thumbnailGeneration;
        bool Active() => !_closing && !_playingView && _page == Location.Videos && generation == _thumbnailGeneration;
        async void Populate(object sender, RoutedEventArgs args)
        {
            tile.Loaded -= Populate;
            if (!Active() || image.Source != null) return;
            try
            {
                await _thumbnailSlots.WaitAsync(_shutdownToken.Token);
                try
                {
                    if (!Active()) return;
                    var bytes = await ShellMedia.ArtworkAsync(path);
                    if (!Active() || bytes is not { Length: > 0 }) return;
                    using var buffer = new MemoryStream(bytes);
                    using var stream = buffer.AsRandomAccessStream();
                    var source = new BitmapImage { DecodePixelWidth = 160 };
                    await source.SetSourceAsync(stream);
                    if (!Active() || !tile.IsLoaded) return;
                    image.Source = source;
                    fallback.Visibility = Collapsed;
                }
                finally { _thumbnailSlots.Release(); }
            }
            catch (Exception) { /* Keep the movie icon when Windows has no thumbnail provider. */ }
        }
        tile.Loaded += Populate;
        return tile;
    }

    private async void LoadLibrary(bool discover = false)
    {
        if (_closing || StartupLog.Diagnostic) return;
        int version = ++_catalogVersion;
        try
        {
            if (discover) await _library.DiscoverAsync();
            if (_closing || version != _catalogVersion) return;
            var result = await MusicCatalog.ReadAsync(_library.Music);
            if (_closing || version != _catalogVersion) return;
            _songs = result.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(s => s.Path, StringComparer.OrdinalIgnoreCase);
            if (!_playingView && _page is Location.Music or Location.Videos or Location.Results)
                RenderPage(false);
            if (CurrentFile is { } path && _songs.TryGetValue(path, out var playing))
                _audioTitle.Text = _nowPlaying.Text = playing.Title;
        }
        catch (Exception) { StartupLog.Mark("暂时无法读取音乐详细信息"); }
    }

    // Music tabs share _detail with search text and playlist names. Store stable
    // keys here and localize only the displayed tab and accessibility labels.
    private const string Albums = "albums", Artists = "artists", Genres = "genres";
    private static (string? Key, string Title)[] MusicTabs =>
    [
        (null, Pick("Songs", "歌曲")), (Albums, Pick("Albums", "专辑")),
        (Artists, Pick("Artists", "艺术家")), (Genres, Pick("Genres", "流派"))
    ];

    private string GroupName(string path)
    {
        var song = _songs.GetValueOrDefault(path);
        return _detail switch
        {
            Artists => song?.Artist ?? MusicCatalog.UnknownArtist,
            Albums => song?.Album ?? MusicCatalog.UnknownAlbum,
            Genres => song?.Genre ?? MusicCatalog.UnknownGenre,
            _ => ""
        };
    }

    private SelectorBar MusicSelector()
    {
        var selector = new SelectorBar { VerticalAlignment = V.Center };
        foreach (var (key, title) in MusicTabs)
        {
            var item = new SelectorBarItem { Text = title, Tag = key };
            selector.Items.Add(item);
            if (key == _detail) selector.SelectedItem = item;
        }
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is not { } selected || (selected.Tag as string) == _detail) return;
            _group = null;
            Navigate(Location.Music, selected.Tag as string);
        };
        return selector;
    }

    private string[] MusicPage(StackPanel page)
    {
        var files = _library.Music;
        if (_detail == null || files.Count == 0)
            return SortFiles(files);
        var groups = files.Select(GroupName).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!groups.Contains(_group ?? "")) _group = groups.First();
        var combo = new ComboBox
        {
            ItemsSource = groups, SelectedItem = _group, Width = 262,
            IsTextSearchEnabled = true, Margin = new(0, 0, 0, 10)
        };
        Label(combo, MusicTabs.First(tab => tab.Key == _detail).Title);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not string group || group == _group) return;
            _group = group;
            _librarySelection.Clear();
            _pageStart = 0;
            RenderPage(false);
        };
        page.Children.Add(combo);
        return SortFiles(files.Where(f => GroupName(f) == _group));
    }

    private string AudioDetails()
    {
        var p = _player!;
        var channels = p.AudioChannels switch { "stereo" => Pick("Stereo", "立体声"), "mono" => Pick("Mono", "单声道"), _ => p.AudioChannels };
        return Join(p.AudioCodec.ToUpperInvariant(), channels,
            p.SampleRate > 0 ? $"{p.SampleRate / 1000.0:0.##} kHz" : "");
    }

    private static string Join(params string[] parts) =>
        string.Join("   ·   ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));

    private Grid AudioContent()
    {
        // Reserve the measured text first. The cover can
        // then shrink in either dimension without rescaling labels or reloading it.
        var content = new Grid { Margin = new(28, 8, 28, 8), VerticalAlignment = V.Center, RowSpacing = 12 };
        content.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.Place(new Viewbox
        {
            Child = _audioImage, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly
        });
        content.Place(new StackPanel
        {
            Spacing = 12, Children = { _audioTitle, _audioDetail }
        }, row: 1);
        return content;
    }

    private async void LoadArtwork(string path)
    {
        _audioImage.Source = _fallbackImage;
        _audioImage.Height = _audioImage.Width = 160;
        if (MpvPlayer.IsWebMedia(path) || !MediaLibrary.IsAudio(path)) return;
        try
        {
            var bytes = await ShellMedia.ArtworkAsync(path);
            if (bytes is not { Length: > 0 } || _closing || path != CurrentFile) return;
            using var buffer = new MemoryStream(bytes);
            using var stream = buffer.AsRandomAccessStream();
            var source = new BitmapImage();
            await source.SetSourceAsync(stream);
            if (_closing || path != CurrentFile) return;
            _audioImage.Source = source;
            _audioImage.Height = _audioImage.Width = 300;
        }
        catch (Exception) { /* A missing album cover never interrupts playback. */ }
    }

    private static void Describe(SongMetadata? song, TextBlock text)
    {
        if (song == null) return;
        text.Text = Join(song.Title, song.Artist, song.Album);
    }

    private void Properties(string path)
    {
        if (!ShellMedia.ShowProperties(_hwnd, path))
            Notify(Pick("Couldn't show properties for this file.", "无法显示此文件的属性。"), true);
    }
}
