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
    private int SortOrder => _page == Location.Music ? _musicOrder : _videoOrder;

    private FrameworkElement SortSelector()
    {
        var scope = _page;
        var sort = new ComboBox
        {
            Items = { "标题 (升序)", "标题 (降序)", "添加日期", "文件夹" },
            Width = 124, SelectedIndex = SortOrder, VerticalAlignment = V.Center
        };
        Label(sort, "排序依据");
        sort.SelectionChanged += (_, _) =>
        {
            if (_page != scope || sort.SelectedIndex < 0 || sort.SelectedIndex == SortOrder) return;
            if (scope == Location.Music) _musicOrder = sort.SelectedIndex;
            else _videoOrder = sort.SelectedIndex;
            _pageStart = 0;
            RenderPage(false);
        };
        return Row(8, Text("排序依据", 13, opacity: .7), sort);
    }

    private string[] SortFiles(IEnumerable<string> paths)
    {
        string TitleOf(string path) => _songs.GetValueOrDefault(path)?.Title ?? FileLabel(path);
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        var sorted = SortOrder switch
        {
            1 => paths.OrderByDescending(TitleOf, comparer),
            2 => paths.OrderByDescending(_library.AddedAt).ThenBy(TitleOf, comparer),
            3 => paths.OrderBy(Path.GetDirectoryName, comparer).ThenBy(TitleOf, comparer),
            _ => paths.OrderBy(TitleOf, comparer)
        };
        return sorted.ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private Grid VideoThumbnail(string path)
    {
        var tile = new Grid
        {
            Width = 80, Height = 45, CornerRadius = new(4), Background = Brush(0x21808080),
            HorizontalAlignment = H.Left
        };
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

    private string GroupName(string path)
    {
        var song = _songs.GetValueOrDefault(path);
        return _detail switch
        {
            "艺术家" => song?.Artist ?? "未知艺术家",
            "专辑" => song?.Album ?? "未知专辑",
            "流派" => song?.Genre ?? "未知流派",
            _ => ""
        };
    }

    private string[] MusicPage(StackPanel page)
    {
        var files = _library.Music;
        var selector = new SelectorBar { Margin = new(0, 0, 0, 12) };
        foreach (var title in new[] { "歌曲", "艺术家", "专辑", "流派" })
        {
            var item = new SelectorBarItem { Text = title };
            selector.Items.Add(item);
            if (title == (_detail ?? "歌曲")) selector.SelectedItem = item;
        }
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is not { } selected || selected.Text == (_detail ?? "歌曲")) return;
            _group = null;
            Navigate(Location.Music, selected.Text == "歌曲" ? null : selected.Text);
        };
        page.Children.Add(selector);
        if (_detail == null || files.Count == 0)
            return SortFiles(files);
        var groups = files.Select(GroupName).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!groups.Contains(_group ?? "")) _group = groups.First();
        var combo = new ComboBox
        {
            ItemsSource = groups, SelectedItem = _group, Width = 262,
            IsTextSearchEnabled = true, Margin = new(0, 0, 0, 10)
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not string group || group == _group) return;
            _group = group;
            _pageStart = 0;
            RenderPage(false);
        };
        page.Children.Add(combo);
        return SortFiles(files.Where(f => GroupName(f) == _group));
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
            _audioImage.Height = _audioImage.Width = Math.Clamp(_root.ActualHeight * .40, 100, 300);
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
            Notify("无法显示此文件的属性。", true);
    }
}
