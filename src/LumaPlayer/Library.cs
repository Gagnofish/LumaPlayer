using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _refreshing;
    private int _pageStart;
    private const int PageSize = 80;

    private IEnumerable<string> SearchFiles(string q) =>
        _library.Music.Concat(_library.Videos).Concat(_files).Concat(_history.Entries.Select(e => e.Path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(f => FileLabel(f).Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
            (_songs.TryGetValue(f, out var song) && (song.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Album.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Artist.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Genre.Contains(q, StringComparison.CurrentCultureIgnoreCase))));

    private static Button CommandButton(string text, Action? click, string? icon = null)
    {
        var button = new Button { Content = icon == null ? Text(text) : Row(7, Icon(icon, 14), Text(text)) };
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    private FrameworkElement LibraryPage()
    {
        var page = new StackPanel { Spacing = 6, Margin = new(56, 0, 56, 28) };
        var heading = _page switch
        {
            Location.Music => "音乐", Location.Videos => "视频",
            Location.Playlist => _detail!, Location.Results => $"“{_detail}”的搜索结果",
            Location.History => "最近播放", _ => _destinations[_page].Content.ToString()!
        };
        if (_page == Location.Music && _library.Music.Count == 0 ||
            _page == Location.Videos && _library.Videos.Count == 0 ||
            _page == Location.Playlists && _library.Playlists.Count == 0)
            return EmptyLibraryPage(heading);
        var header = Columns(0, -1);
        header.Margin = new(0, 0, 0, 18);
        header.Place(Text(heading, 40));
        if (_page == Location.Queue)
        {
            var add = new SplitButton
            {
                Content = Row(8, Icon("\uE838", 12), Text("添加文件")),
                Width = 134, Height = 30, Padding = new(9, 3, 9, 4),
                Flyout = OpenCommands(queue: true)
            };
            add.Click += (_, _) => Pick(append: true);
            Label(add, "添加文件");
            header.Place(add, 1);
        }
        if (_page is Location.Music or Location.Videos) header.Place(SortSelector(), 1);
        page.Children.Add(header);
        var scroll = new ScrollViewer { Content = page };
        switch (_page)
        {
            case Location.Settings:
                SettingsPage(page);
                break;
            case Location.Playlists:
                page.Children.Add(CommandButton("新建播放列表", () => NewPlaylist([]), "\uE710"));
                foreach (var (name, items) in _library.Playlists)
                {
                    var line = Columns(0, -1, -1);
                    var open = ButtonOf(Row(12, Icon("\uE93C"), Text(name), Text($"{items.Count} 项", 12, opacity: .6)),
                        name, () => Navigate(Location.Playlist, name), double.NaN, 48);
                    open.HorizontalAlignment = H.Stretch;
                    open.HorizontalContentAlignment = H.Left;
                    line.Place(open);
                    line.Place(Tool("\uE768", "全部播放", () => Accept(items)), 1).IsEnabled = items.Count > 0;
                    line.Place(Tool("\uE74D", "删除播放列表", () => DeletePlaylist(name)), 2);
                    page.Children.Add(line);
                }
                break;
            default:
                var files = _page switch
                {
                    Location.Queue => _files,
                    Location.Playlist => _library.Playlists.GetValueOrDefault(_detail!)?.ToArray() ?? [],
                    Location.Music => MusicPage(page),
                    Location.Videos => SortFiles(_library.Videos),
                    Location.Results => SearchFiles(_detail!).ToArray(),
                    _ => _history.Entries.Select(f => f.Path).ToArray()
                };
                var commands = Row(8);
                if (files.Length != 0) commands.Children.Add(CommandButton("全部播放", () => Accept(files), "\uE768"));
                if (_page is Location.Music or Location.Videos)
                {
                    commands.Children.Add(CommandButton("添加文件夹", () => PickFolder(music: _page == Location.Music), "\uE710"));
                    commands.Children.Add(Tool("\uE72C", "刷新媒体库", () => RefreshLibrary()));
                }
                if (_page == Location.Playlist)
                    commands.Children.Add(CommandButton("添加文件", () => Pick(append: true), "\uE710"));
                if (_page == Location.Queue)
                {
                    commands.Spacing = 16;
                    var clear = CommandButton("清除", StopPlayback, "\uE74D");
                    var save = CommandButton("添加到", null, "\uE710");
                    var localFiles = files.Where(f => !MpvPlayer.IsWebMedia(f)).ToArray();
                    var menu = new MenuFlyout();
                    AddPlaylistTargets(menu.Items, localFiles);
                    save.Flyout = menu;
                    clear.IsEnabled = files.Length > 0;
                    save.IsEnabled = localFiles.Length > 0;
                    clear.Height = save.Height = 36;
                    commands.Children.Add(clear);
                    commands.Children.Add(save);
                    commands.Children.Add(CommandButton("最近播放", () => Navigate(Location.History)));
                }
                if (_page == Location.History && files.Length > 0)
                    commands.Children.Add(CommandButton("清空记录", ClearHistory, "\uE74D"));
                if (commands.Children.Count > 0)
                {
                    commands.Margin = new(0, 0, 0, 10);
                    page.Children.Add(commands);
                }
                if (files.Length == 0 && _page != Location.Queue)
                    page.Children.Add(Text(_page switch
                    {
                        Location.Results => "找不到匹配的媒体。",
                        Location.Music => "将包含音乐的文件夹添加到音乐库。",
                        Location.Videos => "将包含视频的文件夹添加到视频库。",
                        _ => "此处还没有内容。"
                    }, opacity: .68));
                _pageStart = Math.Min(_pageStart, Math.Max(0, files.Length - 1) / PageSize * PageSize);
                foreach (var file in files.Skip(_pageStart).Take(PageSize)) page.Children.Add(FileRow(files, file));
                if (files.Length > PageSize)
                {
                    var prev = Tool("\uE76B", "上一页", () => { _pageStart -= PageSize; RenderPage(false); });
                    prev.IsEnabled = _pageStart > 0;
                    var next = Tool("\uE76C", "下一页", () => { _pageStart += PageSize; RenderPage(false); });
                    next.IsEnabled = _pageStart + PageSize < files.Length;
                    page.Children.Add(Row(12, prev, Text($"{_pageStart + 1} – {Math.Min(files.Length, _pageStart + PageSize)} / {files.Length}"), next));
                }
                break;
        }
        return scroll;
    }

    private Grid FileRow(string[] list, string file)
    {
        var row = Columns(0, -1);
        var video = _page == Location.Videos;
        var line = Columns(video ? 94 : 40, 0, -1);
        if (video) line.Place(VideoThumbnail(file));
        else line.Place(Icon(file == CurrentFile ? "\uE767" : MediaLibrary.IsAudio(file) ? "\uE8D6" : "\uE8B2"));
        var labels = line.Place(new StackPanel { VerticalAlignment = V.Center, Spacing = 1 }, 1);
        var name = Text(FileLabel(file), 14, file == CurrentFile);
        labels.Children.Add(name);
        if (_page is Location.Music or Location.Videos && SortOrder is 2 or 3)
        {
            var added = _library.AddedAt(file);
            var secondary = SortOrder == 3 ? Path.GetDirectoryName(file) :
                added == DateTimeOffset.MinValue ? "未知添加日期" : added.ToLocalTime().ToString("d");
            labels.Children.Add(Text(secondary ?? "", 12, opacity: .65));
        }
        Describe(_songs.GetValueOrDefault(file), name);
        if (file == CurrentFile) name.Foreground = Accent;
        var history = _history.Entries.FirstOrDefault(entry => entry.Path == file);
        line.Place(Text(history?.Duration > 0 ? $"{Clock(history.Position)} / {Clock(history.Duration)}" :
            Extension(file), 12, opacity: .6), 2).Margin = new(12, 0, 10, 0);
        void PlayItem()
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(file, CurrentFile) && _player is { Loaded: true } player)
            {
                if (player.Paused || player.Ended) player.SetPaused(false);
                ShowVideo(true);
            }
            else if (_page == Location.Queue && _player != null && ReferenceEquals(list, _files))
                StartAt(Array.IndexOf(list, file));
            else Accept(list, file);
        }
        var play = ButtonOf(line, MpvPlayer.IsWebMedia(file) ? FileLabel(file) : file, PlayItem, double.NaN, video ? 56 : 44);
        play.HorizontalAlignment = play.HorizontalContentAlignment = H.Stretch;
        row.Place(play);
        var more = row.Place(Tool("\uE712", "更多选项", () => { }), 1);
        var options = new MenuFlyout { ShouldConstrainToRootBounds = false };
        options.Opening += (sender, _) =>
        {
            if (sender is MenuFlyout menu) FileCommands(menu, file, PlayItem);
        };
        row.ContextFlyout = more.Flyout = options;
        return row;
    }

    private void FileCommands(MenuFlyout options, string file, Action play)
    {
        var local = !MpvPlayer.IsWebMedia(file);
        var queue = _page == Location.Queue;
        options.Items.Clear();
        options.Items.Add(Menu("播放", play, "\uE768"));
        if (!StringComparer.OrdinalIgnoreCase.Equals(file, CurrentFile))
            options.Items.Add(Menu("下一首播放", () => PlayNext(file), "\uE893"));
        if (local || !queue)
        {
            options.Items.Add(new MenuFlyoutSeparator());
            options.Items.Add(PlaylistMenu(file, offerQueue: !queue));
        }
        if (local)
        {
            options.Items.Add(Menu("属性", () => Properties(file), "\uE946"));
            if (_songs.TryGetValue(file, out var song) && _library.Music.Contains(file, StringComparer.OrdinalIgnoreCase))
            {
                if (song.Album != "未知专辑")
                    options.Items.Add(Menu("显示专辑", () => Navigate(Location.Music, "专辑", group: song.Album), "\uE93C"));
                if (song.Artist != "未知艺术家")
                    options.Items.Add(Menu("显示艺术家", () => Navigate(Location.Music, "艺术家", group: song.Artist), "\uE77B"));
            }
        }
        if (_page == Location.Results) return;
        options.Items.Add(new MenuFlyoutSeparator());
        if (queue)
        {
            var i = Array.IndexOf(_files, file);
            if (i > 0) options.Items.Add(Menu("上移", () => MoveInQueue(file, -1), "\uE74A"));
            if (i + 1 < _files.Length) options.Items.Add(Menu("下移", () => MoveInQueue(file, 1), "\uE74B"));
        }
        options.Items.Add(Menu("移除", () =>
        {
            switch (_page)
            {
                case Location.Playlist: _library.RemoveFromPlaylist(_detail!, file); break;
                case Location.History: _history.Remove(file); break;
                case Location.Queue: RemoveFromQueue(file); break;
                default: _library.Forget(file); break;
            }
            RenderPage(false);
        }, "\uE711"));
    }

    private void PlayNext(string file)
    {
        var current = CurrentFile;
        if (StringComparer.OrdinalIgnoreCase.Equals(file, current)) return;
        var before = _files;
        var queue = before.Where(path => !StringComparer.OrdinalIgnoreCase.Equals(path, file)).ToList();
        _index = current == null ? -1 : queue.IndexOf(current);
        var next = _index + 1;
        queue.Insert(next, file);
        _files = queue.ToArray();
        if (_random && current != null)
        {
            // Preserve shuffle history and upcoming order while moving only the requested track.
            var positions = _files.Index().ToDictionary(p => p.Item, p => p.Index, StringComparer.OrdinalIgnoreCase);
            void Remap(Stack<int> stack)
            {
                var order = stack.Reverse().Select(i => positions[before[i]]).ToArray();
                stack.Clear();
                foreach (var i in order)
                    if (i != next) stack.Push(i);
            }
            Remap(_played);
            Remap(_shuffled);
            _shuffled.Push(next);
        }
        FitTransport();
        if (_page == Location.Queue) RenderPage(false);
        Notify("已设为下一首播放");
    }

    private void MoveInQueue(string file, int step)
    {
        var i = Array.IndexOf(_files, file);
        if (i < 0 || i + step < 0 || i + step >= _files.Length) return;
        var current = CurrentFile;
        (_files[i], _files[i + step]) = (_files[i + step], _files[i]);
        _index = Array.IndexOf(_files, current);
        ShuffleRemaining();
        RenderPage(false);
    }

    private void RemoveFromQueue(string file)
    {
        var i = Array.IndexOf(_files, file);
        if (i < 0) return;
        if (_files.Length == 1) { StopPlayback(); return; }
        SavePosition();
        _files = _files.Where(f => f != file).ToArray();
        if (i < _index) _index--;
        else if (i == _index)
        {
            _index = -1;
            StartAt(Math.Min(i, _files.Length - 1), false);
        }
        ShuffleRemaining();
        FitTransport();
    }

    private void Append(IEnumerable<string> paths, bool playlist = false)
    {
        var items = paths.Where(p => !IsSubtitle(p)).ToArray();
        if (playlist) _library.AddToPlaylist(_detail!, items.Where(f => !MpvPlayer.IsWebMedia(f)));
        else
        {
            _files = _files.Concat(items).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            ShuffleRemaining();
            Notify("已添加到播放队列");
            FitTransport();
        }
        if (!_playingView) RenderPage(false);
    }

    private MenuFlyoutSubItem PlaylistMenu(string file, bool offerQueue = true)
    {
        var saved = Submenu("添加到", "\uE710");
        if (offerQueue)
        {
            var queue = Menu("播放队列", () => Append([file]), "\uEA37");
            queue.IsEnabled = !_files.Contains(file, StringComparer.OrdinalIgnoreCase);
            saved.Items.Add(queue);
        }
        if (MpvPlayer.IsWebMedia(file)) return saved;
        if (offerQueue) saved.Items.Add(new MenuFlyoutSeparator());
        AddPlaylistTargets(saved.Items, [file]);
        return saved;
    }

    private void AddPlaylistTargets(IList<MenuFlyoutItemBase> items, string[] files)
    {
        items.Add(Menu("新建播放列表", () => NewPlaylist(files), "\uE710"));
        foreach (var (name, tracks) in _library.Playlists)
        {
            var target = Menu(name, () =>
            {
                _library.AddToPlaylist(name, files);
                Notify($"已添加到“{name}”");
                if (!_playingView && _page == Location.Playlist && _detail == name) RenderPage(false);
            });
            if (files.Length == 1) target.IsEnabled = !tracks.Contains(files[0], StringComparer.OrdinalIgnoreCase);
            items.Add(target);
        }
    }

    private async Task<bool> Confirm(string title, object content, string primary)
    {
        if (_picking || _closing) return false;
        _picking = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = "取消",
                XamlRoot = _root.XamlRoot, RequestedTheme = _root.RequestedTheme
            };
            _modal = true;
            _surface?.Hide();
            return await dialog.ShowAsync() == ContentDialogResult.Primary && !_closing;
        }
        catch (Exception) { Notify("无法显示对话框，请稍后重试。", true); return false; }
        finally { _picking = _modal = false; MoveVideo(); }
    }

    private MenuFlyout OpenCommands(bool queue)
    {
        var menu = new MenuFlyout();
        var file = Command(queue ? "添加文件到播放队列" : "打开文件",
            () => Pick(append: queue, forceQueue: queue), "\uE838", queue ? "Ctrl+Shift+I" : "Ctrl+O");
        var folder = Command(queue ? "添加文件夹到播放队列" : "打开文件夹",
            () => PickFolder(play: !queue, append: queue), "\uE8B7", queue ? "Ctrl+Shift+D" : "Ctrl+Shift+O");
        var link = Command(queue ? "从 URL 将媒体添加到播放队列" : "打开 URL",
            () => OpenUrl(queue), "\uE71B", queue ? "Ctrl+Shift+U" : "Ctrl+U");
        foreach (var item in new[] { file, folder, link })
        {
            item.MinHeight = 48;
            menu.Items.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            // Keep the accelerator gutter, but let a narrow window constrain the list.
            double width = Math.Min(queue ? 382 : 322, Math.Max(0, _root.ActualWidth - 28));
            foreach (var item in menu.Items) item.MinWidth = width;
        };
        return menu;
    }

    private async void OpenUrl(bool queue)
    {
        var input = new TextBox { PlaceholderText = "https://", AcceptsReturn = false, MinWidth = 300 };
        if (!await Confirm(queue ? "从 URL 将媒体添加到播放队列" : "打开 URL", input, queue ? "添加" : "打开")) return;
        var url = input.Text.Trim();
        if (!MpvPlayer.IsWebMedia(url)) { Notify("请输入 HTTP 或 HTTPS 媒体地址。", true); return; }
        if (queue) Append([url]);
        else Accept([url]);
    }

    private async void NewPlaylist(string[] paths)
    {
        var input = new TextBox { PlaceholderText = "播放列表名称", MaxLength = 100, MinWidth = 300 };
        if (!await Confirm("新建播放列表", input, "创建")) return;
        var name = input.Text.Trim();
        if (!_library.CreatePlaylist(name)) { Notify("请输入有效且不重复的名称。", true); return; }
        if (paths.Length > 0) _library.AddToPlaylist(name, paths);
        if (!_playingView) Navigate(Location.Playlist, name);
    }

    private async void DeletePlaylist(string name)
    {
        if (!await Confirm("删除播放列表？", $"将删除“{name}”，本地文件会保留。", "删除")) return;
        _library.DeletePlaylist(name);
        RenderPage(false);
    }

    private async void ClearHistory()
    {
        if (!await Confirm("清空最近播放？", "所有续播位置会一并清除。本地视频和音乐文件会保留。", "清空")) return;
        _history.Clear();
        RenderPage(false);
    }

    private async void PickFolder(bool play = false, bool music = false, bool append = false)
    {
        if (_picking || _closing || _refreshing) return;
        _picking = true;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = music ? PickerLocationId.MusicLibrary : PickerLocationId.VideosLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || _closing) return;
            if (play || append)
            {
                var paths = await Task.Run(() => Directory.EnumerateFiles(folder.Path)
                    .Where(MediaLibrary.IsMedia).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
                if (paths.Length == 0) Notify("此文件夹中没有可播放的文件。");
                else if (append) Append(paths);
                else Accept(paths);
            }
            else RefreshLibrary(folder.Path);
        }
        catch (Exception e) { Notify("无法打开文件夹。" + e.Message, true); }
        finally { _picking = false; }
    }

    private async void RefreshLibrary(string? folder = null)
    {
        if (_refreshing || _closing) return;
        _refreshing = true;
        try
        {
            Notify("正在更新媒体库…");
            if (folder != null) await _library.AddFolderAsync(folder);
            else await _library.RefreshAsync();
            if (_closing) return;
            LoadLibrary();
            if (!_playingView) RenderPage(false);
            Notify($"媒体库中有 {_library.Music.Count} 首音乐和 {_library.Videos.Count} 个视频。");
        }
        catch (Exception e) { Notify("无法刷新媒体库。" + e.Message, true); }
        finally { _refreshing = false; }
    }
}
