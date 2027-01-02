using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.Windows.Storage.Pickers;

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
        .Distinct(MediaLibrary.MediaPaths)
        .Where(f => FileLabel(f).Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
            (_songs.TryGetValue(f, out var song) && (song.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Album.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Artist.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                song.Genre.Contains(q, StringComparison.CurrentCultureIgnoreCase))));

    private static Button CommandButton(string text, Action? click, string? icon = null)
    {
        var button = new Button { Content = icon == null ? Text(text) : Row(7, Icon(icon, 14), Text(text)) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    private FrameworkElement LibraryPage()
    {
        bool library = _page is Location.Music or Location.Videos;
        if (!library) _librarySelection.Clear();
        var heading = _page switch
        {
            Location.Music => Pick("Music", "音乐"), Location.Videos => Pick("Videos", "视频"),
            Location.Playlist => _detail!, Location.Results => Pick($"Search results for “{_detail}”", $"“{_detail}”的搜索结果"),
            Location.History => Pick("Recently played", "最近播放"), _ => _destinations[_page].Content.ToString()!
        };
        if (_page == Location.Music && _library.Music.Count == 0 ||
            _page == Location.Videos && _library.Videos.Count == 0 ||
            _page == Location.Playlists && _library.Playlists.Count == 0)
        {
            _librarySelection.Clear();
            return EmptyLibraryPage(heading);
        }
        const double compactInset = 20, fullInset = 56, bodyWidth = 600 - 2 * fullInset;
        var page = new StackPanel { Spacing = 6, Margin = new(fullInset, 0, fullInset, 28) };
        var scroll = new ScrollViewer { Content = page };
        scroll.SizeChanged += (sender, args) =>
        {
            // Use the viewport, not the child's previous margins. Let the gutters
            // absorb the first 72 DIP of shrinkage without reflowing the list.
            double scale = ((ScrollViewer)sender).XamlRoot?.RasterizationScale ?? 1;
            double gutters = Math.Clamp(Math.Round(args.NewSize.Width * scale) - Math.Round(bodyWidth * scale),
                Math.Round(2 * compactInset * scale), Math.Round(2 * fullInset * scale));
            // Give an odd spare pixel to the right so the body never pulses by a pixel.
            double left = Math.Floor(gutters / 2);
            double right = gutters - left;
            if (Math.Round(page.Margin.Left * scale) != left || Math.Round(page.Margin.Right * scale) != right)
                page.Margin = new(left / scale, 0, right / scale, 28);
        };
        var header = Columns(0, -1);
        header.Margin = new(0, 0, 0, 18);
        if (_page == Location.Music)
        {
            var title = header.Place(Columns(-1, 0));
            title.Place(Text(heading, 40)).Margin = new(0, 0, 16, 0);
            var selector = title.Place(MusicSelector(), 1);
            title.RowDefinitions.Add(new() { Height = GridLength.Auto });
            title.RowDefinitions.Add(new() { Height = GridLength.Auto });
            title.SizeChanged += (_, args) =>
            {
                bool stacked = Grid.GetRow(selector) == 1;
                bool narrow = StackControls(args.NewSize.Width, IsChinese ? 360 : 458, stacked);
                if (stacked == narrow) return;
                Grid.SetRow(selector, narrow ? 1 : 0);
                Grid.SetColumn(selector, narrow ? 0 : 1);
                Grid.SetColumnSpan(selector, narrow ? 2 : 1);
            };
        }
        else header.Place(Text(heading, 40));
        if (_page is Location.Queue or Location.Playlist)
        {
            var target = _page == Location.Playlist ? new AddTarget(_detail!) : QueueTarget;
            var label = Pick("Add files", "添加文件");
            // One hit target, including the chevron. No default file action.
            var add = new DropDownButton
            {
                Content = Row(7, Icon("\uE838", 14), Text(label)),
                Flyout = OpenCommands(target)
            };
            AutomationProperties.SetName(add, label);
            AutomationProperties.SetAutomationId(add, "AddMedia");
            header.Place(add, 1);
        }
        if (library)
            header.Place(CommandButton(Pick("Add folder", "添加文件夹"), () => PickFolder(music: _page == Location.Music), "\uE8F4"), 1);
        page.Children.Add(header);
        switch (_page)
        {
            case Location.Settings:
                SettingsPage(page);
                break;
            case Location.Playlists:
                page.Children.Add(CommandButton(Pick("New playlist", "新建播放列表"), () => NewPlaylist([]), "\uE710"));
                foreach (var (name, items) in _library.Playlists)
                {
                    var line = Columns(0, -1, -1);
                    var count = Pick(items.Count == 1 ? "1 item" : $"{items.Count} items", $"{items.Count} 项");
                    var open = SubtleButton(Row(12, PlaylistIcon(), Text(name), Text(count, 12, opacity: .6)),
                        name, () => Navigate(Location.Playlist, name), double.NaN, 48);
                    open.HorizontalAlignment = H.Stretch;
                    open.HorizontalContentAlignment = H.Left;
                    line.Place(open);
                    line.Place(Tool("\uE768", Pick("Play all", "全部播放"), () => Accept(SortedPlaylist(name))), 1).IsEnabled = items.Count > 0;
                    var more = line.Place(Tool("\uE712", Pick("More options", "更多选项"), () => { }), 2);
                    line.ContextFlyout = more.Flyout = DynamicMenu(menu => PlaylistCommands(menu, name));
                    page.Children.Add(line);
                }
                break;
            default:
                var files = _page switch
                {
                    Location.Queue => _files,
                    Location.Playlist => SortedPlaylist(_detail!),
                    Location.Music => MusicPage(page),
                    Location.Videos => SortFiles(_library.Videos),
                    Location.Results => SearchFiles(_detail!).ToArray(),
                    _ => _history.Entries.Select(f => f.Path).ToArray()
                };
                var commands = ButtonRow(_page == Location.Queue ? (IsChinese ? 390 : 455) :
                    _librarySelection.Count > 0 ? 345 : library ? 173 : 295);
                Action? updateSelection = null;
                if (_librarySelection.Count > 0) _librarySelection.IntersectWith(files);
                if (_librarySelection.Count > 0)
                    updateSelection = SelectionCommands(commands, files);
                else if (library)
                {
                    if (_page == Location.Music)
                    {
                        var shuffle = ActionButton(Row(8, Icon("\uE8B1", 12), Text(Pick("Shuffle", "随机播放"))), Pick("Shuffle", "随机播放"), () =>
                        {
                            if (!_random) Shuffle();
                            Accept(files, files[Random.Shared.Next(files.Length)]);
                        }, 116, 32);
                        shuffle.IsEnabled = files.Length > 0;
                        commands.Children.Add(shuffle);
                    }
                    else commands.Children.Add(CommandButton(Pick("Play all", "全部播放"), () => Accept(files), "\uE768"));
                    commands.Children.Add(Tool("\uE72C", Pick("Refresh library", "刷新媒体库"), () => RefreshLibrary()));
                }
                else if (files.Length != 0) commands.Children.Add(CommandButton(Pick("Play all", "全部播放"), () => Accept(files), "\uE768"));
                if (_page == Location.Playlist)
                {
                    var current = _detail!;
                    var more = Tool("\uE712", Pick("More options", "更多选项"), () => { });
                    more.Flyout = DynamicMenu(menu => PlaylistCommands(menu, current));
                    commands.Children.Add(more);
                }
                if (_page == Location.Queue)
                {
                    commands.Spacing = 16;
                    var clear = CommandButton(Pick("Clear", "清除"), StopPlayback, "\uE74D");
                    var save = CommandButton(Pick("Add to", "添加到"), null, "\uE710");
                    var tracksToSave = files.Where(CanSaveToPlaylist).ToArray();
                    save.Flyout = DynamicMenu(menu => AddPlaylistTargets(menu.Items, tracksToSave));
                    clear.IsEnabled = files.Length > 0;
                    save.IsEnabled = tracksToSave.Length > 0;
                    clear.Height = save.Height = 36;
                    commands.Children.Add(clear);
                    commands.Children.Add(save);
                    if (_history.Entries.Count > 0)
                        commands.Children.Add(CommandButton(Pick("Recently played", "最近播放"), () => Navigate(Location.History)));
                }
                if (_page == Location.History && files.Length > 0)
                    commands.Children.Add(CommandButton(Pick("Clear history", "清空记录"), ClearHistory, "\uE74D"));
                if (commands.Children.Count > 0)
                {
                    var toolbar = Columns(0, -1);
                    toolbar.Margin = new(0, 0, 0, 10);
                    toolbar.Place(commands);
                    if (updateSelection == null && (library || _page is Location.Queue or Location.Playlist))
                    {
                        var selector = toolbar.Place(SortSelector(), 1);
                        if (_page == Location.Queue)
                        {
                            toolbar.RowDefinitions.Add(new() { Height = GridLength.Auto });
                            toolbar.RowDefinitions.Add(new() { Height = GridLength.Auto });
                            selector.HorizontalAlignment = H.Right;
                            toolbar.SizeChanged += (_, e) =>
                            {
                                bool stacked = Grid.GetRow(selector) == 1;
                                bool narrow = StackControls(e.NewSize.Width, IsChinese ? 540 : 640, stacked);
                                if (stacked == narrow) return;
                                Grid.SetColumnSpan(commands, narrow ? 2 : 1);
                                Grid.SetRow(selector, narrow ? 1 : 0);
                            };
                        }
                    }
                    page.Children.Add(toolbar);
                }
                if (files.Length == 0 && _page != Location.Queue)
                    page.Children.Add(Text(_page switch
                    {
                        Location.Results => Pick("No matching media found.", "找不到匹配的媒体。"),
                        Location.Music => Pick("Add a folder containing music to your Music library.", "将包含音乐的文件夹添加到音乐库。"),
                        Location.Videos => Pick("Add a folder containing videos to your Video library.", "将包含视频的文件夹添加到视频库。"),
                        _ => Pick("There's nothing here yet.", "此处还没有内容。")
                    }, opacity: .68));
                _pageStart = Math.Min(_pageStart, Math.Max(0, files.Length - 1) / PageSize * PageSize);
                foreach (var file in files.Skip(_pageStart).Take(PageSize))
                    page.Children.Add(FileRow(files, file, updateSelection));
                if (files.Length > PageSize)
                {
                    var prev = Tool("\uE76B", Pick("Previous page", "上一页"), () => { _pageStart -= PageSize; RenderPage(false); });
                    prev.IsEnabled = _pageStart > 0;
                    var next = Tool("\uE76C", Pick("Next page", "下一页"), () => { _pageStart += PageSize; RenderPage(false); });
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
        commands.Children.Add(CommandButton(Pick("Play", "播放"), () =>
        {
            var paths = Selected();
            _librarySelection.Clear();
            RenderSelection();
            Accept(paths);
        }, "\uE768"));
        var add = CommandButton(Pick("Add to", "添加到"), null, "\uE710");
        add.Flyout = DynamicMenu(menu => AddTargets(menu.Items, Selected()));
        commands.Children.Add(add);
        commands.Children.Add(Tool("\uE711", Pick("Clear selection", "取消选择"), () =>
        {
            _librarySelection.Clear();
            RenderSelection();
        }));
        void Changed()
        {
            if (_librarySelection.Count == 0) RenderSelection();
            else count.Text = Pick($"{_librarySelection.Count} selected", $"已选择 {_librarySelection.Count} 项");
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
            line.Place(Icon(MediaLibrary.IsPicture(file) ? "\uE8B9" :
                file == CurrentFile ? "\uE767" : MediaLibrary.IsAudio(file) ? "\uE8D6" : "\uE8B2"));
        var labels = line.Place(new StackPanel { VerticalAlignment = V.Center, Spacing = 1 }, 1);
        var name = Text(FileLabel(file), 14, file == CurrentFile);
        labels.Children.Add(name);
        if (SortOrder is 2 or 3)
        {
            var added = DateAdded(file);
            var secondary = SortOrder == 3 ? MediaFolder(file) :
                added == DateTimeOffset.MinValue ? Pick("Date added unknown", "未知添加日期") : added.ToLocalTime().ToString("d");
            labels.Children.Add(Text(secondary ?? "", 12, opacity: .65));
        }
        Describe(_songs.GetValueOrDefault(file), name);
        if (file == CurrentFile) name.Foreground = Accent;
        var history = _history.Entries.FirstOrDefault(entry => entry.Path == file);
        line.Place(Text(history?.Duration > 0 ? $"{Clock(history.Position)} / {Clock(history.Duration)}" :
            Extension(file), 12, opacity: .6), 2).Margin = new(12, 0, video ? VideoRowInset : 10, 0);
        if (updateSelection != null)
        {
            var choice = row.Place(new CheckBox
            {
                Content = line, Height = video ? VideoRowHeight : 44, Padding = new(4, 0, 0, 0),
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                VerticalContentAlignment = video ? V.Stretch : V.Center,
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
            if (MediaLibrary.MediaPaths.Equals(file, CurrentFile) && _player is { Loaded: true } player)
            {
                if (!_stillImage && (player.Paused || player.Ended)) player.SetPaused(false);
                ShowVideo(true);
            }
            else if (_page == Location.Queue && _player != null && ReferenceEquals(list, _files))
                StartAt(Array.IndexOf(list, file));
            else Accept(list, file);
        }
        var play = SubtleButton(line, "", PlayItem, double.NaN, video ? VideoRowHeight : 44);
        AutomationProperties.SetName(play, MpvPlayer.IsWebMedia(file) ? FileLabel(file) : file);
        // A path tooltip can cover the next row as the pointer moves. Only
        // reveal hidden text and keep the actual path in Properties.
        name.IsTextTrimmedChanged += (_, _) =>
            ToolTipService.SetToolTip(play, name.IsTextTrimmed ? name.Text : null);
        play.HorizontalAlignment = play.HorizontalContentAlignment = H.Stretch;
        if (video) play.VerticalContentAlignment = V.Stretch;
        row.Place(play);
        var more = row.Place(Tool("\uE712", Pick("More options", "更多选项"), () => { }), 1);
        row.ContextFlyout = more.Flyout = DynamicMenu(menu => FileCommands(menu, file, PlayItem));
        return row;
    }

    private void FileCommands(MenuFlyout options, string file, Action play)
    {
        var source = (_page, _detail, _group);
        var local = !MpvPlayer.IsWebMedia(file);
        var queue = _page == Location.Queue;
        options.Items.Add(MediaLibrary.IsPicture(file) ? Menu(Pick("Open", "打开"), play, "\uE8B9") :
            Menu(Pick("Play", "播放"), play, "\uE768"));
        if (!MediaLibrary.MediaPaths.Equals(file, CurrentFile))
        {
            var next = Menu(Pick("Play next", "下一首播放"), () => PlayNext(file));
            next.Icon = PlayNextIcon();
            options.Items.Add(next);
        }
        if (!queue || CanSaveToPlaylist(file))
        {
            options.Items.Add(new MenuFlyoutSeparator());
            options.Items.Add(PlaylistMenu(file, offerQueue: !queue));
        }
        if (local)
        {
            options.Items.Add(Menu(Pick("Properties", "属性"), () => Properties(file), "\uE946"));
            if (_songs.TryGetValue(file, out var song) && _library.Music.Contains(file, StringComparer.OrdinalIgnoreCase))
            {
                if (song.Album != MusicCatalog.UnknownAlbum && !(_page == Location.Music && _detail == Albums))
                    options.Items.Add(Menu(Pick("Show album", "显示专辑"), () => Navigate(Location.Music, Albums, group: song.Album), "\uE93C"));
                if (song.Artist != MusicCatalog.UnknownArtist && !(_page == Location.Music && _detail == Artists))
                    options.Items.Add(Menu(Pick("Show artist", "显示艺术家"), () => Navigate(Location.Music, Artists, group: song.Artist), "\uE77B"));
            }
        }
        if (_page == Location.Results) return;
        options.Items.Add(new MenuFlyoutSeparator());
        if (_page is Location.Music or Location.Videos)
        {
            options.Items.Add(Menu(Pick("Select", "选择"), () =>
            {
                if (source != (_page, _detail, _group)) return;
                _librarySelection.Add(file);
                RenderSelection();
            }, "\uE762"));
        }
        if (queue)
        {
            var i = Array.IndexOf(_files, file);
            if (i > 0) options.Items.Add(Menu(Pick("Move up", "上移"), () => MoveInQueue(file, -1), "\uE74A"));
            if (i + 1 < _files.Length) options.Items.Add(Menu(Pick("Move down", "下移"), () => MoveInQueue(file, 1), "\uE74B"));
        }
        options.Items.Add(Menu(Pick("Remove", "移除"), () =>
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

    // Queue order is playback order. Remap the current track and shuffle
    // stacks by identity without restarting the decoder or changing position.
    private void ReorderQueue(string[] files, int next = -1)
    {
        var before = _files;
        var current = CurrentFile;
        _files = files;
        _index = current == null ? -1 : Array.IndexOf(files, current);
        if (!_random || current == null) return;
        var positions = files.Index().ToDictionary(p => p.Item, p => p.Index, MediaLibrary.MediaPaths);
        void Remap(Stack<int> stack)
        {
            var order = stack.Reverse().Select(i => positions[before[i]]).ToArray();
            stack.Clear();
            foreach (var i in order)
                if (i != next) stack.Push(i);
        }
        Remap(_played);
        Remap(_shuffled);
        if (next >= 0) _shuffled.Push(next);
    }

    private void PlayNext(string file)
    {
        var current = CurrentFile;
        if (MediaLibrary.MediaPaths.Equals(file, current)) return;
        var queue = _files.Where(path => !MediaLibrary.MediaPaths.Equals(path, file)).ToList();
        var next = current == null ? 0 : queue.IndexOf(current) + 1;
        queue.Insert(next, file);
        _queueAdded.TryAdd(file, DateTimeOffset.UtcNow);
        _queueOrder = CustomOrder;
        ReorderQueue(queue.ToArray(), next);
        FitTransport();
        if (_page == Location.Queue) RenderPage(false);
        Notify(Pick("Set to play next", "已设为下一首播放"));
    }

    private void MoveInQueue(string file, int step)
    {
        var i = Array.IndexOf(_files, file);
        if (i < 0 || i + step < 0 || i + step >= _files.Length) return;
        var moved = _files.ToArray();
        (moved[i], moved[i + step]) = (moved[i + step], moved[i]);
        _queueOrder = CustomOrder;
        ReorderQueue(moved);
        FitTransport();
        RenderPage(false);
    }

    private void RemoveFromQueue(string file)
    {
        var i = Array.IndexOf(_files, file);
        if (i < 0) return;
        if (_files.Length == 1) { StopPlayback(); return; }
        SavePosition();
        _files = _files.Where(f => f != file).ToArray();
        _queueAdded.Remove(file);
        if (i < _index) _index--;
        else if (i == _index)
        {
            _index = -1;
            StartAt(Math.Min(i, _files.Length - 1), false);
        }
        ShuffleRemaining();
        FitTransport();
    }

    private void Append(IEnumerable<string> paths)
    {
        var items = paths.Where(p => !IsSubtitle(p));
        var added = DateTimeOffset.UtcNow;
        var newItems = items.Except(_files, MediaLibrary.MediaPaths).ToArray();
        if (newItems.Length == 0)
        {
            Notify(Pick("Already in the play queue", "已在播放队列中"));
            return;
        }
        foreach (var path in newItems) _queueAdded[path] = added;
        ReorderQueue(SortQueue([.. _files, .. newItems]));
        if (_random && CurrentFile != null)
        {
            var incoming = newItems.ToHashSet(MediaLibrary.MediaPaths);
            var indices = _files.Index().Where(p => incoming.Contains(p.Item)).Select(p => p.Index).ToArray();
            Random.Shared.Shuffle(indices);
            foreach (var index in indices) _shuffled.Push(index);
        }
        Notify(Pick("Added to play queue", "已添加到播放队列"));
        FitTransport();
        if (!_playingView) RenderPage(false);
    }

    private void PlaylistCommands(MenuFlyout menu, string name)
    {
        if (!_library.Playlists.TryGetValue(name, out var tracks)) return;
        var items = menu.Items;
        var play = Menu(Pick("Play", "播放"), () => Accept(SortedPlaylist(name)), "\uE768");
        play.IsEnabled = tracks.Count > 0;
        items.Add(play);
        if (tracks.Count > 0) items.Add(PlaylistMenu(SortedPlaylist(name)));
        items.Add(new MenuFlyoutSeparator());
        items.Add(Menu(Pick("Rename", "重命名"), () => RenamePlaylist(name), "\uE8AC"));
        items.Add(Menu(Pick("Delete", "删除"), () => DeletePlaylist(name), "\uE74D"));
    }

    private MenuFlyoutSubItem PlaylistMenu(string file, bool offerQueue = true) =>
        PlaylistMenu([file], offerQueue);

    private MenuFlyoutSubItem PlaylistMenu(string[] files, bool offerQueue = true)
    {
        var saved = Submenu(Pick("Add to", "添加到"), "\uE710");
        AddTargets(saved.Items, files, offerQueue);
        return saved;
    }

    private static bool CanSaveToPlaylist(string file) => MpvPlayer.IsWebMedia(file) || MediaLibrary.IsMedia(file);

    private void AddTargets(IList<MenuFlyoutItemBase> items, string[] files, bool offerQueue = true)
    {
        if (offerQueue)
        {
            var queue = Menu(Pick("Play queue", "播放队列"), () => Append(files));
            queue.Icon = QueueIcon();
            queue.IsEnabled = HasNewTracks(files, _files);
            items.Add(queue);
        }
        var tracksToSave = files.Where(CanSaveToPlaylist).ToArray();
        if (tracksToSave.Length == 0) return;
        if (offerQueue) items.Add(new MenuFlyoutSeparator());
        AddPlaylistTargets(items, tracksToSave);
    }

    private static bool HasNewTracks(string[] files, IReadOnlyList<string> target) =>
        files.Length == 1
            ? !target.Contains(files[0], MediaLibrary.MediaPaths)
            : files.Except(target, MediaLibrary.MediaPaths).Any();

    private void AddPlaylistTargets(IList<MenuFlyoutItemBase> items, string[] files)
    {
        items.Add(Menu(Pick("New playlist", "新建播放列表"), () => NewPlaylist(files), "\uE710"));
        foreach (var (name, tracks) in _library.Playlists)
        {
            var target = Menu(name, () =>
            {
                _library.AddToPlaylist(name, files);
                Notify(Pick($"Added to “{name}”", $"已添加到“{name}”"));
                if (!_playingView && _page == Location.Playlist && _detail == name) RenderPage(false);
            });
            target.IsEnabled = HasNewTracks(files, tracks);
            items.Add(target);
        }
    }

    // The transparent grid intercepts clicks without changing the brightness
    // of the title, page or transport. Only the dialog itself should animate.
    private async Task<ContentDialogResult> ShowPageDialogAsync(ContentDialog dialog)
    {
        var host = new Grid { Background = Clear, TabFocusNavigation = Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle };
        Grid.SetRowSpan(host, _root.RowDefinitions.Count);
        // WinUI animates the opacity of the entire dialog layout root.
        // Size it to the panel instead of stretching it over the player.
        dialog.HorizontalAlignment = H.Center;
        dialog.VerticalAlignment = V.Center;
        dialog.Resources["ContentDialogSmokeFill"] = Clear;
        host.Place(dialog);
        _root.Children.Add(host);
        try
        {
            var result = dialog.ShowAsync(ContentDialogPlacement.InPlace);
            // ShowAsync applies the template and puts a large ThemeShadow on
            // its inner border. Remove it before the first frame. WinUI sets
            // it again when the dialog resizes, including during update checks.
            if (VisualTreeHelper.GetChildrenCount(dialog) == 0 ||
                VisualTreeHelper.GetChild(dialog, 0) is not FrameworkElement template ||
                template.FindName("BackgroundElement") is not Border surface)
                return await result;

            surface.Shadow = null;
            var token = surface.RegisterPropertyChangedCallback(UIElement.ShadowProperty, static (sender, _) =>
            {
                if (sender is Border { Shadow: not null } panel) panel.Shadow = null;
            });
            try { return await result; }
            finally { surface.UnregisterPropertyChangedCallback(UIElement.ShadowProperty, token); }
        }
        finally { _root.Children.Remove(host); }
    }

    private async Task<bool> Confirm(string title, object content, string primary, bool accentPrimary = false)
    {
        if (_picking || _closing) return false;
        _picking = true;
        try
        {
            var dialog = new ContentDialog
            {
                Language = UiText.LanguageTag,
                Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = Pick("Cancel", "取消"),
                XamlRoot = _root.XamlRoot, RequestedTheme = _root.RequestedTheme
            };
            if (accentPrimary && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style))
            {
                // Emphasize the action without making Enter automatically
                // accept a change to system defaults.
                dialog.PrimaryButtonStyle = (Style)style;
                foreach (var state in new[] { "", "PointerOver", "Pressed" })
                {
                    dialog.Resources["AccentButtonForeground" + state] = Ink;
                    dialog.Resources["AccentButtonBackground" + state] = state == "" ? Accent : AccentHover;
                }
            }
            _modal = true;
            _surface?.Hide();
            return await ShowPageDialogAsync(dialog) == ContentDialogResult.Primary && !_closing;
        }
        catch (Exception) { Notify(Pick("Couldn't open the dialog. Try again later.", "无法显示对话框，请稍后重试。"), true); return false; }
        finally { _picking = _modal = false; MoveVideo(); }
    }

    // Bind the destination when building the menu. Navigation while a folder
    // is being scanned must not redirect its contents to another playlist.
    private sealed record AddTarget(string? Playlist);
    private static readonly AddTarget QueueTarget = new(Playlist: null);

    private async Task AddSelectionAsync(AddTarget target, IEnumerable<string> selection)
    {
        if (_closing) return;
        string[] paths;
        try
        {
            paths = await MediaLibrary.ResolveSelectionAsync(selection, pictures: target.Playlist == null,
                token: _shutdownToken.Token);
        }
        catch (OperationCanceledException) when (_closing) { return; }
        catch (InvalidDataException)
        {
            Notify(Pick("Choose an available media file.", "请选择可用的媒体文件。"), true);
            return;
        }
        if (_closing) return;
        if (paths.Length == 0)
            Notify(Pick("There are no playable files in this folder.", "此文件夹中没有可播放的文件。"));
        else if (target.Playlist is { } playlist)
        {
            await Task.Run(() => _library.AddToPlaylist(playlist, paths));
            if (!_closing && !_playingView && _page is Location.Playlist or Location.Playlists) RenderPage(false);
        }
        else Append(paths);
    }

    private MenuFlyout OpenCommands(AddTarget? add = null)
    {
        var menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        if (add != null) menu.Placement = FlyoutPlacementMode.BottomEdgeAlignedRight;
        string Keys(string open, string queue) => add == null ? open : add.Playlist == null ? queue : "";
        var file = Command(add == null ? Pick("Open file", "打开文件") : Pick("Files", "文件"),
            () => PickFiles(add: add), "\uE838", Keys("Ctrl+O", "Ctrl+Shift+I"));
        var folder = Command(add == null ? Pick("Open folder", "打开文件夹") : Pick("Folder", "文件夹"),
            () => PickFolder(play: add == null, add: add), "\uE8B7", Keys("Ctrl+Shift+O", "Ctrl+Shift+D"));
        var link = Command(add == null ? Pick("Open URL", "打开 URL") : "URL",
            () => OpenUrl(add), "\uE71B", Keys("Ctrl+U", "Ctrl+Shift+U"));
        foreach (var item in new[] { file, folder, link })
        {
            item.MinHeight = add == null ? 48 : 40;
            menu.Items.Add(item);
        }
        PreparePanel(menu.Items);
        menu.Opening += (sender, _) =>
        {
            // Keep the accelerator gutter, but let a narrow window constrain the list.
            double preferred = add == null ? 322 : add.Playlist == null ? 228 : 160;
            double width = Math.Min(preferred, Math.Max(0, _root.ActualWidth - 28));
            if (sender is MenuFlyout current)
                foreach (var item in current.Items) item.MinWidth = width;
        };
        return menu;
    }

    private async void OpenUrl(AddTarget? add = null)
    {
        var input = new TextBox
        {
            PlaceholderText = add == null ? "https://" : Pick("Paste media URLs, one per line", "粘贴媒体 URL，每行一项"),
            MinWidth = 300, MaxHeight = 128, AcceptsReturn = add != null, IsSpellCheckEnabled = false
        };
        if (!await Confirm(add == null ? Pick("Open URL", "打开 URL") : Pick("Add URL", "添加 URL"), input,
                add == null ? Pick("Open", "打开") : Pick("Add", "添加"))) return;
        var urls = input.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (urls.Length == 0 || !urls.All(MpvPlayer.IsWebMedia))
        {
            Notify(Pick("Enter an HTTP or HTTPS media URL.", "请输入 HTTP 或 HTTPS 媒体地址。"), true);
            return;
        }
        if (add != null) await AddSelectionAsync(add, urls);
        else Accept(urls);
    }

    private async void NewPlaylist(string[] paths)
    {
        var input = new TextBox { PlaceholderText = Pick("Playlist name", "播放列表名称"), MaxLength = 100, MinWidth = 300 };
        if (!await Confirm(Pick("New playlist", "新建播放列表"), input, Pick("Create", "创建"))) return;
        var name = input.Text.Trim();
        if (!_library.CreatePlaylist(name)) { Notify(Pick("Enter a valid name that isn't already in use.", "请输入有效且不重复的名称。"), true); return; }
        if (paths.Length > 0) _library.AddToPlaylist(name, paths);
        if (!_playingView) Navigate(Location.Playlist, name);
    }

    private async void RenamePlaylist(string name)
    {
        var input = new TextBox { Text = name, MaxLength = Math.Max(100, name.Length), MinWidth = 300 };
        input.Loaded += (_, _) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
        if (!await Confirm(Pick("Rename playlist", "重命名播放列表"), input, Pick("Rename", "重命名"))) return;
        var replacement = input.Text.Trim();
        if (replacement == name) return;
        if (!_library.RenamePlaylist(name, replacement)) { Notify(Pick("Enter a valid name that isn't already in use.", "请输入有效且不重复的名称。"), true); return; }
        if (_playlistOrders.Remove(name, out int order)) _playlistOrders[replacement] = order;
        if (_page == Location.Playlist && _detail == name) _detail = replacement;
        RenderPage(false);
    }

    private async void DeletePlaylist(string name)
    {
        if (!await Confirm(Pick("Delete playlist?", "删除播放列表？"), Pick($"“{name}” will be deleted. Your files will stay on this device.", $"将删除“{name}”，本地文件会保留。"), Pick("Delete", "删除"))) return;
        _library.DeletePlaylist(name);
        _playlistOrders.Remove(name);
        if (_page == Location.Playlist && _detail == name) Navigate(Location.Playlists, remember: false);
        else RenderPage(false);
    }

    private async void ClearHistory()
    {
        if (!await Confirm(Pick("Clear recently played history?", "清空最近播放？"), Pick("This will also clear all saved playback positions. Your videos and music will stay on this device.", "所有续播位置会一并清除。本地视频和音乐文件会保留。"), Pick("Clear", "清空"))) return;
        _history.Clear();
        RenderPage(false);
    }

    private async void PickFolder(bool play = false, bool music = false, AddTarget? add = null)
    {
        if (_picking || _closing || _refreshing && add == null) return;
        _picking = true;
        try
        {
            var picker = new FolderPicker(AppWindow.Id)
            {
                CommitButtonText = play ? Pick("Open folder", "打开文件夹") : Pick("Add folder", "添加文件夹"),
                SuggestedStartLocation = music ? PickerLocationId.MusicLibrary : PickerLocationId.VideosLibrary
            };
            var folder = await ShowPickerAsync(() => picker.PickSingleFolderAsync().AsTask());
            if (folder == null || _closing) return;
            if (add != null) await AddSelectionAsync(add, new[] { folder.Path });
            else if (play)
            {
                var paths = await Task.Run(() => Directory.EnumerateFiles(folder.Path)
                    .Where(MediaLibrary.IsMedia).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
                if (paths.Length == 0) Notify(Pick("There are no playable files in this folder.", "此文件夹中没有可播放的文件。"));
                else Accept(paths);
            }
            else RefreshLibrary(folder.Path);
        }
        catch (Exception e) { Notify(Pick("Couldn't open this folder. ", "无法打开文件夹。") + e.Message, true); }
        finally { _picking = false; }
    }

    private string LibrarySummary()
    {
        int songs = _library.Music.Count, videos = _library.Videos.Count;
        if (IsChinese) return $"媒体库中有 {songs} 首音乐和 {videos} 个视频。";
        var music = songs == 1 ? "1 song" : $"{songs} songs";
        var video = videos == 1 ? "1 video" : $"{videos} videos";
        return $"Your library contains {music} and {video}.";
    }

    private async void RefreshLibrary(string? folder = null)
    {
        if (_refreshing || _closing) return;
        _refreshing = true;
        try
        {
            Notify(Pick("Updating your library…", "正在更新媒体库…"));
            if (folder != null) await _library.AddFolderAsync(folder);
            else await _library.RefreshAsync();
            if (_closing) return;
            LoadLibrary();
            if (!_playingView) RenderPage(false);
            Notify(LibrarySummary());
        }
        catch (Exception e) { Notify(Pick("Couldn't refresh the library. ", "无法刷新媒体库。") + e.Message, true); }
        finally { _refreshing = false; }
    }
}
