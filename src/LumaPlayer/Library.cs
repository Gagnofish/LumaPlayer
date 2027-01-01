using Microsoft.UI.Xaml.Markup;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _refreshing;
    private int _pageStart;
    private const int PageSize = 80;
    private readonly HashSet<string> _librarySelection = new(StringComparer.OrdinalIgnoreCase);

    private static IconElement LibraryIcon(string outline, string fallback)
    {
        try
        {
            if (XamlBindingHelper.ConvertValue(typeof(Geometry), outline) is Geometry data)
                return new PathIcon
                {
                    Data = data, Width = 16, Height = 16,
                    VerticalAlignment = V.Center, HorizontalAlignment = H.Center
                };
        }
        catch (Exception) { /* Fall back to the system glyph if path parsing is unavailable. */ }
        return Icon(fallback);
    }

    // Keep the same play mark and three baselines in navigation and nested menus.
    private static IconElement QueueIcon() => LibraryIcon(
        "M0 1L5.4 4L0 7Z M6 3.5H16V4.5H6Z M0 8H16V9.2H0Z M0 12.6H16V13.8H0Z", "\uEA37");

    private static IconElement PlayNextIcon() => LibraryIcon(
        "M2 6V2Q2 .5 3.5 1.2L15.1 7.2Q16.5 8 15.1 8.8L10 11.5V10.3L14.5 8L3.1 2V6Z " +
        "M9 11.5A4.5 4.5 0 1 1 0 11.5A4.5 4.5 0 1 1 9 11.5Z " +
        "M4 9H5V11H7V12H5V14H4V12H2V11H4Z", "\uE893");

    private static IconElement PlaylistIcon() => LibraryIcon(
        "M3 11H1Q0 11 0 10V1Q0 0 1 0H12Q13 0 13 1V2H12V1H3V10H4V11Z " +
        "M1 2V3H2V2Z M1 5V6H2V5Z M1 8V9H2V8Z " +
        "M7 11.5V6L16 3V12.5A2.5 2.5 0 1 1 15 10.5V6.5L8 8.9V13.5A2.5 2.5 0 1 1 7 11.5Z " +
        "M8 6.7V7.8L15 5.5V4.4Z M7 13.5A1.5 1.5 0 1 1 4 13.5A1.5 1.5 0 1 1 7 13.5Z " +
        "M15 12.5A1.5 1.5 0 1 1 12 12.5A1.5 1.5 0 1 1 15 12.5Z", "\uE8D6");

    private NavigationViewItem? PlaylistNavigation()
    {
        // Use NavigationView's own chevron, keyboard navigation and expansion animation.
        // Keep existing item instances when only the tracks or selection have changed.
        var host = _destinations[Location.Playlists];
        var names = _library.Playlists.Keys;
        var children = host.MenuItems;
        if (!children.OfType<NavigationViewItem>().Select(item => item.Tag as string).SequenceEqual(names))
        {
            children.Clear();
            foreach (var name in names)
                children.Add(new NavigationViewItem
                {
                    Content = name, Tag = name, Icon = PlaylistIcon(),
                    ContextFlyout = DynamicMenu(menu => PlaylistCommands(menu, name))
                });
        }
        if (_page != Location.Playlist) return null;
        if (_navigation.DisplayMode == NavigationViewDisplayMode.Expanded) host.IsExpanded = true;
        return children.OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag as string == _detail);
    }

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
        bool library = _page is Location.Music or Location.Videos;
        if (!library) _librarySelection.Clear();
        var heading = _page switch
        {
            Location.Music => "音乐", Location.Videos => "视频",
            Location.Playlist => _detail!, Location.Results => $"“{_detail}”的搜索结果",
            Location.History => "最近播放", _ => _destinations[_page].Content.ToString()!
        };
        if (_page == Location.Music && _library.Music.Count == 0 ||
            _page == Location.Videos && _library.Videos.Count == 0 ||
            _page == Location.Playlists && _library.Playlists.Count == 0)
        {
            _librarySelection.Clear();
            return EmptyLibraryPage(heading);
        }
        var header = Columns(0, -1);
        header.Margin = new(0, 0, 0, 18);
        if (_page == Location.Music)
        {
            var title = header.Place(Columns(-1, 0));
            title.Place(Text(heading, 40)).Margin = new(0, 0, 16, 0);
            title.Place(MusicSelector(), 1);
        }
        else header.Place(Text(heading, 40));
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
        if (library)
            header.Place(CommandButton("添加文件夹", () => PickFolder(music: _page == Location.Music), "\uE8F4"), 1);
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
                    var open = ButtonOf(Row(12, PlaylistIcon(), Text(name), Text($"{items.Count} 项", 12, opacity: .6)),
                        name, () => Navigate(Location.Playlist, name), double.NaN, 48);
                    open.HorizontalAlignment = H.Stretch;
                    open.HorizontalContentAlignment = H.Left;
                    line.Place(open);
                    line.Place(Tool("\uE768", "全部播放", () => Accept(items)), 1).IsEnabled = items.Count > 0;
                    var more = line.Place(Tool("\uE712", "更多选项", () => { }), 2);
                    line.ContextFlyout = more.Flyout = DynamicMenu(menu => PlaylistCommands(menu, name));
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
                Action? updateSelection = null;
                if (_librarySelection.Count > 0) _librarySelection.IntersectWith(files);
                if (_librarySelection.Count > 0)
                    updateSelection = SelectionCommands(commands, files);
                else if (library)
                {
                    if (_page == Location.Music)
                    {
                        var shuffle = ActionButton(Row(8, Icon("\uE8B1", 12), Text("随机播放")), "随机播放", () =>
                        {
                            if (!_random) Shuffle();
                            Accept(files, files[Random.Shared.Next(files.Length)]);
                        }, 116, 32);
                        shuffle.IsEnabled = files.Length > 0;
                        commands.Children.Add(shuffle);
                    }
                    else commands.Children.Add(CommandButton("全部播放", () => Accept(files), "\uE768"));
                    commands.Children.Add(Tool("\uE72C", "刷新媒体库", () => RefreshLibrary()));
                }
                else if (files.Length != 0) commands.Children.Add(CommandButton("全部播放", () => Accept(files), "\uE768"));
                if (_page == Location.Playlist)
                {
                    commands.Children.Add(CommandButton("添加文件", () => Pick(append: true), "\uE710"));
                    var current = _detail!;
                    var more = Tool("\uE712", "更多选项", () => { });
                    more.Flyout = DynamicMenu(menu => PlaylistCommands(menu, current));
                    commands.Children.Add(more);
                }
                if (_page == Location.Queue)
                {
                    commands.Spacing = 16;
                    var clear = CommandButton("清除", StopPlayback, "\uE74D");
                    var save = CommandButton("添加到", null, "\uE710");
                    var localFiles = files.Where(f => !MpvPlayer.IsWebMedia(f)).ToArray();
                    save.Flyout = DynamicMenu(menu => AddPlaylistTargets(menu.Items, localFiles));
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
                    var toolbar = Columns(0, -1);
                    toolbar.Margin = new(0, 0, 0, 10);
                    toolbar.Place(commands);
                    if (library && updateSelection == null) toolbar.Place(SortSelector(), 1);
                    page.Children.Add(toolbar);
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
                foreach (var file in files.Skip(_pageStart).Take(PageSize))
                    page.Children.Add(FileRow(files, file, updateSelection));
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

    private Action SelectionCommands(StackPanel commands, string[] files)
    {
        // Preserve the library order even when checkboxes are chosen out of order.
        string[] Selected() => files.Where(_librarySelection.Contains).ToArray();
        var count = Text("", 14, true);
        commands.Children.Add(count);
        commands.Children.Add(CommandButton("播放", () =>
        {
            var paths = Selected();
            _librarySelection.Clear();
            RenderSelection();
            Accept(paths);
        }, "\uE768"));
        var add = CommandButton("添加到", null, "\uE710");
        add.Flyout = DynamicMenu(menu => AddTargets(menu.Items, Selected()));
        commands.Children.Add(add);
        commands.Children.Add(Tool("\uE711", "取消选择", () =>
        {
            _librarySelection.Clear();
            RenderSelection();
        }));
        void Changed()
        {
            if (_librarySelection.Count == 0) RenderSelection();
            else count.Text = $"已选择 {_librarySelection.Count} 项";
        }
        Changed();
        return Changed;
    }

    private void RenderSelection()
    {
        double offset = (_content.Content as ScrollViewer)?.VerticalOffset ?? 0;
        RenderPage(false);
        if (offset > 0 && _content.Content is ScrollViewer scroll)
            scroll.Loaded += (_, _) => scroll.ChangeView(null, offset, null, true);
    }

    private Grid FileRow(string[] list, string file, Action? updateSelection)
    {
        var row = Columns(0, -1);
        var video = _page == Location.Videos;
        var line = Columns(video ? 94 : updateSelection != null ? 8 : 40, 0, -1);
        if (video) line.Place(VideoThumbnail(file));
        else if (updateSelection == null)
            line.Place(Icon(file == CurrentFile ? "\uE767" : MediaLibrary.IsAudio(file) ? "\uE8D6" : "\uE8B2"));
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
        if (updateSelection != null)
        {
            var choice = row.Place(new CheckBox
            {
                Content = line, Height = video ? 56 : 44, Padding = new(4, 0, 0, 0),
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                IsChecked = _librarySelection.Contains(file)
            });
            Label(choice, FileLabel(file));
            choice.Click += (_, _) =>
            {
                if (choice.IsChecked == true) _librarySelection.Add(file);
                else _librarySelection.Remove(file);
                updateSelection();
            };
            return row;
        }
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
        var source = (_page, _detail, _group);
        var local = !MpvPlayer.IsWebMedia(file);
        var queue = _page == Location.Queue;
        options.Items.Clear();
        options.Items.Add(Menu("播放", play, "\uE768"));
        if (!StringComparer.OrdinalIgnoreCase.Equals(file, CurrentFile))
        {
            var next = Menu("下一首播放", () => PlayNext(file));
            next.Icon = PlayNextIcon();
            options.Items.Add(next);
        }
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
                if (song.Album != "未知专辑" && !(_page == Location.Music && _detail == "专辑"))
                    options.Items.Add(Menu("显示专辑", () => Navigate(Location.Music, "专辑", group: song.Album), "\uE93C"));
                if (song.Artist != "未知艺术家" && !(_page == Location.Music && _detail == "艺术家"))
                    options.Items.Add(Menu("显示艺术家", () => Navigate(Location.Music, "艺术家", group: song.Artist), "\uE77B"));
            }
        }
        if (_page == Location.Results) return;
        options.Items.Add(new MenuFlyoutSeparator());
        if (_page is Location.Music or Location.Videos)
        {
            options.Items.Add(Menu("选择", () =>
            {
                if (source != (_page, _detail, _group)) return;
                _librarySelection.Add(file);
                RenderSelection();
            }, "\uE762"));
        }
        if (queue)
        {
            var i = Array.IndexOf(_files, file);
            if (i > 0) options.Items.Add(Menu("上移", () => MoveInQueue(file, -1), "\uE74A"));
            if (i + 1 < _files.Length) options.Items.Add(Menu("下移", () => MoveInQueue(file, 1), "\uE74B"));
        }
        options.Items.Add(Menu("移除", () =>
        {
            if (source != (_page, _detail, _group)) return;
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

    private void PlaylistCommands(MenuFlyout menu, string name)
    {
        if (!_library.Playlists.TryGetValue(name, out var tracks)) return;
        var items = menu.Items;
        var play = Menu("播放", () => Accept(tracks), "\uE768");
        play.IsEnabled = tracks.Count > 0;
        items.Add(play);
        if (tracks.Count > 0) items.Add(PlaylistMenu(tracks.ToArray()));
        items.Add(new MenuFlyoutSeparator());
        items.Add(Menu("重命名", () => RenamePlaylist(name), "\uE8AC"));
        items.Add(Menu("删除", () => DeletePlaylist(name), "\uE74D"));
    }

    private MenuFlyoutSubItem PlaylistMenu(string file, bool offerQueue = true) =>
        PlaylistMenu([file], offerQueue);

    private MenuFlyoutSubItem PlaylistMenu(string[] files, bool offerQueue = true)
    {
        var saved = Submenu("添加到", "\uE710");
        AddTargets(saved.Items, files, offerQueue);
        return saved;
    }

    private void AddTargets(IList<MenuFlyoutItemBase> items, string[] files, bool offerQueue = true)
    {
        if (offerQueue)
        {
            var queue = Menu("播放队列", () => Append(files));
            queue.Icon = QueueIcon();
            queue.IsEnabled = HasNewTracks(files, _files);
            items.Add(queue);
        }
        var localFiles = files.Where(f => !MpvPlayer.IsWebMedia(f)).ToArray();
        if (localFiles.Length == 0) return;
        if (offerQueue) items.Add(new MenuFlyoutSeparator());
        AddPlaylistTargets(items, localFiles);
    }

    private static bool HasNewTracks(string[] files, IReadOnlyList<string> target) =>
        files.Length == 1
            ? !target.Contains(files[0], StringComparer.OrdinalIgnoreCase)
            : files.Except(target, StringComparer.OrdinalIgnoreCase).Any();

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
            target.IsEnabled = HasNewTracks(files, tracks);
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
        string[] urls = [url];
        if (queue) Append(urls);
        else Accept(urls);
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

    private async void RenamePlaylist(string name)
    {
        var input = new TextBox { Text = name, MaxLength = Math.Max(100, name.Length), MinWidth = 300 };
        input.Loaded += (_, _) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
        if (!await Confirm("重命名播放列表", input, "重命名")) return;
        var replacement = input.Text.Trim();
        if (replacement == name) return;
        if (!_library.RenamePlaylist(name, replacement)) { Notify("请输入有效且不重复的名称。", true); return; }
        if (_page == Location.Playlist && _detail == name) _detail = replacement;
        RenderPage(false);
    }

    private async void DeletePlaylist(string name)
    {
        if (!await Confirm("删除播放列表？", $"将删除“{name}”，本地文件会保留。", "删除")) return;
        _library.DeletePlaylist(name);
        if (_page == Location.Playlist && _detail == name) Navigate(Location.Playlists, remember: false);
        else RenderPage(false);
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
