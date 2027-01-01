using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Luma.Core;
using Microsoft.Win32;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell
{
    private readonly Dictionary<string,(Button Row, Border Marker)> _navigation = [];
    private readonly List<TextBlock> _navLabels = [];
    private string _page = "主页", _group = "歌曲";
    private string? _playlist;
    private bool _editingSearch, _scanning;
    private int _generation, _first, _sort;
    private IReadOnlyList<SongMetadata> _metadata = [];
    private readonly SemaphoreSlim _images = new(3);
    private CancellationTokenSource _thumbnails = new();

    private void BuildNavigation()
    {
        void Item(StackPanel parent, string caption, string glyph)
        {
            var marker = new Border { Width = 3, Height = 16, Background = (Brush)Resources["Accent"], CornerRadius = new(2), Opacity = 0 };
            marker.SetResourceReference(Border.BackgroundProperty, "Accent");
            var icon = new Grid { Width = 34, Children = { CenteredGlyph(glyph) } };
            var text = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center, Margin = new(6,0,0,0) };
            var button = new Button
            {
                Height = 36, Padding = new Thickness(), Margin = new Thickness(3,0,4,4),
                HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = caption,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { marker, icon, text } }
            };
            button.Click += (_, _) => Navigate(caption);
            _navigation.Add(caption, (button, marker));
            _navLabels.Add(text);
            parent.Children.Add(button);
        }
        Item(Nav, "主页", "\uE80F");
        Item(Nav, "音乐库", "\uE8D6");
        Item(Nav, "视频库", "\uE8B2");
        Nav.Children.Add(new Border { Background = Solid("#33888888"), Height = 1, Margin = new(0,1,0,5) });
        Item(Nav, "播放队列", "\uEA37");
        Item(Nav, "播放列表", "\uE93C");
        Item(BottomNav, "设置", "\uE713");
    }

    private void Navigate(string location, string? playlist = null, bool back = false)
    {
        if (_full) ToggleFull();
        if (_mini) ToggleMini();
        _first = 0;
        _page = location;
        _playlist = playlist;
        if (_page != "搜索")
        {
            _editingSearch = true;
            Find.Text = "";
            _editingSearch = false;
        }
        if (_playing) SetView(false);
        else { RenderPage(); Enter(Page, back); }
        Listing.ScrollToTop();
    }

    private void SearchClick(object s, RoutedEventArgs e)
    {
        if (Find.Visibility == Collapsed)
        {
            var text = Prompt("搜索", "搜索音乐库和视频库", "搜索");
            if (!string.IsNullOrEmpty(text)) Find.Text = text;
        }
        else if (Find.Text.Trim().Length > 0) Navigate("搜索");
        else Find.Focus();
    }

    private void SearchChanged(object s, TextChangedEventArgs e)
    {
        if (_editingSearch || !IsLoaded) return;
        Hint.Visibility = Find.Text.Length > 0 || Find.Visibility == Collapsed ? Collapsed : Visible;
        var target = Find.Text.Trim().Length > 0 ? "搜索" : "主页";
        if (_page != target) Navigate(target);
        else { _first = 0; RenderPage(); }
    }

    private TextBlock Head(string label)
    {
        var block = new TextBlock { Text = label, Margin = new(0,16,0,10), FontWeight = FontWeights.SemiBold, FontSize = 17 };
        Rows.Children.Add(block);
        return block;
    }

    private static Button ActionButton(Panel panel, string label, Action act, bool active = false)
    {
        var button = new Button { Content = label, Margin = new(0,0,6,6), MinHeight = 32 };
        button.SetResourceReference(BackgroundProperty, active ? "Accent" : "Hover");
        if (active) button.Foreground = Brushes.Black;
        button.Click += (_, _) => act();
        panel.Children.Add(button);
        return button;
    }

    private WrapPanel Bar()
    {
        var bar = new WrapPanel { Margin = new(0,6,0,4) };
        Rows.Children.Add(bar);
        return bar;
    }

    private void RenderPage()
    {
        int generation = ++_generation;
        _thumbnails.Cancel();
        _thumbnails.Dispose();
        _thumbnails = new();
        Heading.Text = _playlist ?? _page;
        Back.IsEnabled = _playing || _page != "主页";
        foreach (var (name,(button, marker)) in _navigation)
        {
            bool selected = _page == name || _page == "最近播放" && name == "播放队列";
            if (selected) button.SetResourceReference(BackgroundProperty, "Hover");
            else button.Background = Brushes.Transparent;
            if (selected && marker.Opacity == 0) Fade(marker, 0, 1, 167);
            if (!selected && marker.Opacity == 1) Fade(marker, 1, 0, 83);
        }
        Hint.Visibility = Find.Text.Length == 0 && Find.Visibility == Visible ? Visible : Collapsed;
        Welcome.Visibility = _page == "主页" ? Visible : Collapsed;
        Listing.Visibility = _page != "主页" ? Visible : Collapsed;
        Rows.Children.Clear();
        switch (_page)
        {
            case "主页": return;
            case "设置": SettingsPage(); return;
            case "最近播放":
                if (_history.Entries.Count == 0) { Head("没有最近播放的项目"); return; }
                ActionButton(Bar(), "清空历史记录", () => ClearHistory(this, new RoutedEventArgs()));
                foreach (var entry in _history.Entries)
                    MediaRow(entry.Path, Time(entry.Position) + "  /  " + Time(entry.Duration), () => Accept([entry.Path]),
                        () => _history.Remove(entry.Path));
                return;
            case "播放队列":
                var commands = Bar();
                var addFiles = ActionButton(commands, "添加文件", () => Pick(false, append: true));
                addFiles.Margin = new(0, 0, 1, 6);
                var drop = ActionButton(commands, "\uE70D", () => OpenCommands(addFiles, queue: true));
                drop.FontFamily = (FontFamily)Resources["Icons"];
                drop.FontSize = 10;
                drop.ToolTip = "添加选项";
                ActionButton(commands, "最近播放", () => Navigate("最近播放"));
                if (_files.Length > 0)
                {
                    ActionButton(commands, "另存为播放列表", () => NewPlaylist(_files));
                    ActionButton(commands, "清空", () => StopPlayback());
                }
                RenderFiles(_files);
                return;
            case "播放列表":
                if (_playlist == null)
                {
                    ActionButton(Bar(), "＋ 新建播放列表", () => NewPlaylist([]), true);
                    foreach (var (name, entries) in _library.Playlists)
                    {
                        var row = Bar();
                        var label = ActionButton(row, name + $"   ({entries.Count})", () => Navigate("播放列表", name));
                        var more = MoreButton();
                        var menu = NewMenu();
                        var paths = entries.ToArray();
                        Add(menu, "播放", () => Accept(paths), icon: "\uE768").IsEnabled = paths.Length > 0;
                        PlaylistTargets(menu, paths, offerQueue: true, except: name).IsEnabled = paths.Length > 0;
                        menu.Items.Add(new Separator());
                        Add(menu, "重命名", () =>
                        {
                            var replacement = Prompt("重命名播放列表", "播放列表名称", "保存", name);
                            if (replacement == null || replacement == name) return;
                            if (_library.RenamePlaylist(name, replacement)) RenderPage();
                            else ShowMessage("请输入尚未使用的播放列表名称。");
                        }, icon: "\uE8AC");
                        Add(menu, "删除", () =>
                        {
                            if (MessageBox.Show(this, $"删除播放列表“{name}”？媒体文件会保留。", "播放列表",
                                MessageBoxButton.OKCancel) == MessageBoxResult.OK) { _library.DeletePlaylist(name); RenderPage(); }
                        }, icon: "\uE74D");
                        AttachMenu(label, more, menu);
                        row.Children.Add(more);
                    }
                    return;
                }
                if (_library.Playlists.TryGetValue(_playlist, out var files))
                {
                    var name = _playlist;
                    ActionButton(Bar(), "＋ 添加文件", () =>
                    {
                        var choose = new OpenFileDialog { Multiselect = true };
                        if (choose.ShowDialog(this) == true) { _library.AddToPlaylist(name, choose.FileNames); RenderPage(); }
                    });
                    RenderFiles(files);
                }
                return;
            case "搜索":
                string q = Find.Text.Trim();
                bool Match(string text) => text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
                RenderFiles(_library.Music.Concat(_library.Videos).Concat(_history.Entries.Select(i => i.Path))
                    .Where(p => Match(Path.GetFileName(p)))
                    .Concat(_metadata.Where(t => Match(t.Title) || Match(t.Artist) || Match(t.Album) || Match(t.Genre)).Select(t => t.Path))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                return;
            case "音乐库":
            case "视频库":
                var buttons = Bar();
                ActionButton(buttons, "＋ 添加文件夹", () => Scan(true));
                ActionButton(buttons, "刷新", () => Scan(false));
                var order = new ComboBox
                {
                    ItemsSource = new[] { "名称 (A 到 Z)", "名称 (Z 到 A)", "添加日期", "文件夹" },
                    SelectedIndex = _sort, MinWidth = 142, Margin = new(0,0,0,6)
                };
                order.SelectionChanged += (_, _) =>
                {
                    if (order.SelectedIndex < 0 || order.SelectedIndex == _sort) return;
                    _first = 0; _sort = order.SelectedIndex; RenderPage();
                };
                buttons.Children.Add(order);
                if (_page == "视频库") RenderFiles(Sorted(_library.Videos, p => p, TitleOf).ToArray());
                else
                {
                    var tabs = Bar();
                    foreach (var tab in new[] { "歌曲", "专辑", "艺术家", "流派" })
                        ActionButton(tabs, tab, () => { _group = tab; _first = 0; RenderPage(); }, tab == _group);
                    RenderMusic(generation);
                }
                return;
        }
    }

    private IEnumerable<T> Sorted<T>(IEnumerable<T> items, Func<T,string> path, Func<T,string> caption) => _sort switch
    {
        1 => items.OrderByDescending(caption, StringComparer.CurrentCultureIgnoreCase),
        2 => items.OrderByDescending(m => _library.AddedAt(path(m))).ThenBy(caption),
        3 => items.OrderBy(m => Path.GetDirectoryName(path(m))).ThenBy(caption),
        _ => items.OrderBy(caption, StringComparer.CurrentCultureIgnoreCase)
    };

    private async void RenderMusic(int generation)
    {
        var files = _library.Music;
        if (files.Count == 0) { RenderFiles(files); return; }
        var loading = Head("正在加载音乐…");
        var songs = await MusicCatalog.ReadAsync(files);
        if (generation != _generation || _close.IsCancellationRequested) return;
        Rows.Children.Remove(loading);
        string Group(SongMetadata track) => _group switch
        {
            "专辑" => track.Album, "艺术家" => track.Artist, "流派" => track.Genre, _ => ""
        };
        _metadata = songs;
        var sorted = Sorted(songs, m => m.Path, m => m.Title).OrderBy(Group).ToArray();
        RenderFiles(sorted.Select(m => m.Path).ToArray(), sorted, Group);
    }

    private void RenderFiles(IReadOnlyList<string> paths, SongMetadata[]? songs = null, Func<SongMetadata,string>? group = null)
    {
        if (paths.Count == 0) { Head(_page == "搜索" ? "没有找到匹配项" : "这里还没有任何项目"); return; }
        if (_page != "播放队列")
        {
            var actions = Bar();
            ActionButton(actions, "全部播放", () => Accept(paths.ToArray()), true);
            ActionButton(actions, "随机播放", () => Accept(paths.Shuffle().ToArray()));
        }
        const int limit = 100;
        if (_first >= paths.Count) _first = Math.Max(0, (paths.Count - 1) / limit * limit);
        string? last = null;
        for (int i = _first; i < Math.Min(paths.Count, _first + limit); i++)
        {
            int index = i;
            var path = paths[index];
            var caption = Path.GetFileName(path);
            if (songs != null && group != null)
            {
                var metadata = songs[index];
                var header = group(metadata);
                if (last != header && header.Length > 0) Head(header);
                last = header;
                caption = metadata.Artist + "   ·   " + metadata.Album;
            }
            MediaRow(path, MpvPlayer.IsWebMedia(path) ? "网络媒体" : caption, () =>
            {
                if (_page != "播放队列") Accept(paths.ToArray(), index);
                else
                {
                    _randomOrder.Clear();
                    _played.Clear();
                    Start(index, open: true);
                }
            }, () =>
            {
                if (_page == "播放队列") RemoveQueued(index);
                else if (_playlist != null) _library.RemoveFromPlaylist(_playlist, path);
                else _library.Forget(path);
            }, songs?[index].Title, _page == "播放队列" && _index == index, index);
        }
        if (paths.Count > limit)
        {
            var pages = Bar();
            void PageBy(int step) { _first += step; RenderPage(); Listing.ScrollToTop(); }
            if (_first > 0) ActionButton(pages, "上一页", () => PageBy(-limit));
            if (_first + limit < paths.Count) ActionButton(pages, "下一页", () => PageBy(limit));
        }
    }

    private void MediaRow(string path, string info, Action start, Action remove, string? title = null,
        bool active = false, int index = -1)
    {
        var text = new TextBlock { Text = title ?? TitleOf(path), TextTrimming = TextTrimming.CharacterEllipsis };
        if (active) text.SetResourceReference(ForegroundProperty, "Accent");
        var meta = new TextBlock { Text = info, FontSize = 12, Opacity = .65, TextTrimming = TextTrimming.CharacterEllipsis };
        var play = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = MpvPlayer.IsWebMedia(path) ? TitleOf(path) : path,
            Content = new StackPanel { Children = { text, meta } } };
        if (_page == "视频库")
        {
            var details = (StackPanel)play.Content;
            play.Content = null;
            var image = new Image { Height = 48, Width = 84, Stretch = Stretch.UniformToFill };
            var plate = new Border { Width = 84, Height = 48, CornerRadius = new(4),
                Background = (Brush)Resources["Hover"], Child = image, Margin = new Thickness(0,0,14,0) };
            details.VerticalAlignment = VerticalAlignment.Center;
            play.Content = new DockPanel { Children = { plate, details } };
            FillThumbnail(path, image, _thumbnails.Token);
        }
        play.Click += (_, _) => start();
        var more = MoreButton();
        DockPanel.SetDock(more, Dock.Right);
        var menu = NewMenu();
        Add(menu, "播放", start, icon: "\uE768");
        bool queue = _page == "播放队列";
        if (!queue)
        {
            Add(menu, "下一首播放", () => Append([path], next: true), icon: "\uE893")
                .IsEnabled = !_files.Contains(path, StringComparer.OrdinalIgnoreCase);
        }
        menu.Items.Add(new Separator());
        if (!queue || !MpvPlayer.IsWebMedia(path))
            PlaylistTargets(menu, [path], offerQueue: !queue, except: _playlist);
        if (queue)
        {
            if (index > 0) Add(menu, "上移", () => Swap(index, index - 1), icon: "\uE74A");
            if (index < _files.Length - 1) Add(menu, "下移", () => Swap(index, index + 1), icon: "\uE74B");
        }
        if (!MpvPlayer.IsWebMedia(path))
        {
            Add(menu, "属性", () =>
            {
                if (!ShellMedia.ShowProperties(new WindowInteropHelper(this).Handle, path)) ShowMessage("无法打开文件属性。");
            }, icon: "\uE946");
        }
        if (menu.Items[menu.Items.Count - 1] is not Separator) menu.Items.Add(new Separator());
        Add(menu, queue ? "从播放队列中移除" : _playlist != null ? "从播放列表中移除" : "从此处移除",
            () => { remove(); RenderPage(); }, icon: "\uE738");
        AttachMenu(play, more, menu);
        Rows.Children.Add(new DockPanel { Children = { more, play } });
    }

    private Button MoreButton() => new()
    {
        Content = CenteredGlyph("\uE712"), Style = (Style)Resources["Tool"], ToolTip = "更多选项",
        VerticalAlignment = VerticalAlignment.Center
    };

    private void AttachMenu(Button row, Button more, ContextMenu menu)
    {
        // A button flyout must not leave its placement override on the next right click.
        more.Click += (_, _) => Popup(more, menu);
        menu.Closed += (_, _) =>
        {
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.CustomPopupPlacementCallback = null;
        };
        row.ContextMenu = menu;
    }

    private void Append(IEnumerable<string> paths, bool next = false)
    {
        var added = paths.Where(path => MpvPlayer.IsWebMedia(path) ||
                !Subtypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Except(_files, StringComparer.OrdinalIgnoreCase).ToArray();
        if (added.Length == 0) { ShowMessage("没有可添加的新项目。"); return; }
        var at = next ? _index + 1 : _files.Length;
        _files = [.. _files.Take(at), .. added, .. _files.Skip(at)];
        _played.Clear();
        _randomOrder.Clear();
        if (_shuffle && next)
        {
            _randomOrder.AddRange(Enumerable.Range(0, _files.Length)
                .Where(i => i != _index && (i < at || i >= at + added.Length)).Shuffle());
            _randomOrder.AddRange(Enumerable.Range(at, added.Length).Reverse());
        }
        UpdateKeys();
        if (!_playing && _page == "播放队列") RenderPage();
        ShowMessage("已添加到播放队列");
    }

    private MenuItem PlaylistTargets(ItemsControl menu, string[] paths, bool offerQueue, string? except = null)
    {
        var targets = Add(menu, "添加到", icon: "\uE710");
        if (offerQueue)
        {
            var queue = Add(targets, "播放队列", () => Append(paths), icon: "\uEA37");
            queue.IsEnabled = paths.Except(_files, StringComparer.OrdinalIgnoreCase).Any();
        }
        if (paths.Any(MpvPlayer.IsWebMedia)) return targets;
        if (offerQueue) targets.Items.Add(new Separator());
        Add(targets, "新建播放列表", () => NewPlaylist(paths), icon: "\uE710");
        foreach (var (name, entries) in _library.Playlists)
        {
            if (name == except) continue;
            var target = Add(targets, name, () =>
            {
                _library.AddToPlaylist(name, paths);
                if (_page == "播放列表" && !_playing) RenderPage();
                ShowMessage("已添加到 " + name);
            });
            target.IsEnabled = paths.Except(entries, StringComparer.OrdinalIgnoreCase).Any();
        }
        return targets;
    }

    private async void FillThumbnail(string path, Image target, CancellationToken token)
    {
        try
        {
            await _images.WaitAsync(token);
            try
            {
                var data = await ShellMedia.ArtworkAsync(path);
                if (!token.IsCancellationRequested && data != null) target.Source = ReadImage(data, 196);
            }
            finally { _images.Release(); }
        }
        catch (Exception) { /* A video without a preview is still playable. */ }
    }

    private void Swap(int a, int b)
    {
        (_files[a], _files[b]) = (_files[b], _files[a]);
        _index = _index == a ? b : _index == b ? a : _index;
        _played.Clear(); _randomOrder.Clear();
        UpdateKeys(); RenderPage();
    }

    private void RemoveQueued(int i)
    {
        if (_files.Length == 1) { StopPlayback(); return; }
        Save();
        _files = _files.Where((_, index) => index != i).ToArray();
        _played.Clear(); _randomOrder.Clear();
        if (i == _index) { _index = -1; Start(Math.Min(i, _files.Length - 1)); }
        else if (i < _index) _index--;
        UpdateKeys();
    }

    private void NewPlaylist(string[] files)
    {
        var name = Prompt("新建播放列表", "播放列表名称", "创建");
        if (name == null) return;
        if (!_library.CreatePlaylist(name)) { ShowMessage("请输入尚未使用的播放列表名称。"); return; }
        _library.AddToPlaylist(name, files.Where(p => !MpvPlayer.IsWebMedia(p)));
        Navigate("播放列表", name);
    }

    private void SettingsPage()
    {
        Head("外观");
        var themes = Bar();
        foreach (var (key, title) in new[] { ("Light","浅色"), ("Dark","深色"), ("System","使用系统设置") })
            ActionButton(themes, title, () => { _library.Theme = key; ApplyTheme(); RenderPage(); }, key == _library.Theme);
        var accents = Bar();
        foreach (var (useSystem, title) in new[] { (false, "默认橙色"), (true, "Windows 强调色") })
            ActionButton(accents, title, () =>
            {
                _library.UseSystemAccent = useSystem;
                ApplyTheme();
                RenderPage();
            }, _library.UseSystemAccent == useSystem);
        Head("媒体库位置");
        ActionButton(Bar(), "添加文件夹", () => Scan(true));
        foreach (var folder in _library.Folders)
        {
            var panel = Bar();
            panel.Children.Add(new TextBlock { Text = folder, TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Margin = new(0,6,10,0) });
            ActionButton(panel, "移除", () => { _library.RemoveFolder(folder); RenderPage(); });
        }
        Head("播放历史记录");
        ActionButton(Bar(), "最近播放", () => Navigate("最近播放"));
        Head("关于");
        Rows.Children.Add(new TextBlock { Text = $"LumaPlayer   {_updates.Installed}   ·   兼容版   ·   libmpv", Opacity = .72 });
        var updates = Bar();
        ActionButton(updates, "检查更新", () => CheckUpdates(false));
        ActionButton(updates, _updates.Automatic ? "每天自动检查更新  ·  开" : "每天自动检查更新  ·  关", () =>
        {
            if (!_updates.SetAutomatic(!_updates.Automatic)) ShowMessage("无法保存设置。");
            RenderPage();
        });
        ActionButton(updates, "第三方许可", ShowLicenses);
    }

    private async void Scan(bool choose)
    {
        if (_scanning) return;
        var dialog = new OpenFolderDialog { Title = "添加到媒体库" };
        if (choose && dialog.ShowDialog(this) != true) return;
        _scanning = true;
        ShowMessage("正在更新媒体库…", true);
        try
        {
            if (choose) await _library.AddFolderAsync(dialog.FolderName);
            else await _library.RefreshAsync();
            ShowMessage("媒体库已更新");
            RenderPage();
        }
        catch (Exception) { ShowMessage("无法读取媒体库位置。"); }
        finally { _scanning = false; }
    }
}
