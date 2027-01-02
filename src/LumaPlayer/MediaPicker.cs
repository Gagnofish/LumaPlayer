using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Markup;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private string? _lastMediaFolder;

    private async void AddMedia(string? playlist)
    {
        if (_closing || _picking) return;
        using var picker = new MediaPicker(playlist == null, _shutdownToken.Token);
        if (!await Confirm(Pick("Add files", "添加文件"), picker.Body, Pick("Add", "添加"), true,
                dialog => picker.Attach(dialog, _lastMediaFolder))) return;
        _lastMediaFolder = picker.Folder;
        if (playlist == null) Append(picker.Files);
        else
        {
            // A large selection can revalidate thousands of files and write
            // the playlist index. Keep those disk accesses off the UI thread.
            var tracks = picker.Files;
            await Task.Run(() => _library.AddToPlaylist(playlist, tracks));
            if (!_closing && !_playingView && _page is Location.Playlist or Location.Playlists) RenderPage(false);
        }
    }
}

// WinUI's file picker and folder picker are mutually exclusive. Keep one
// selection while navigating, and resolve it together with any pasted links.
internal sealed class MediaPicker(bool pictures, CancellationToken shutdown) : IDisposable
{
    public sealed record Entry(string Path, bool Folder, string Name)
    {
        public string Glyph => Folder ? "\uE8B7" : MediaLibrary.IsAudio(Path) ? "\uE8D6" :
            MediaLibrary.IsPicture(Path) ? "\uE8B9" : "\uE8B2";
        public override string ToString() => Name;
    }

    private readonly CancellationTokenSource _lifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
    private readonly HashSet<string> _checked = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBox _location = new();
    private readonly TextBox _links = new()
    {
        AcceptsReturn = true, MaxHeight = 68, IsSpellCheckEnabled = false,
        PlaceholderText = Pick("Paste media URLs or full paths, one per line", "可粘贴媒体 URL 或完整路径，每行一项")
    };
    private readonly TextBlock _status = WrappedText("", 12, opacity: .8);
    private readonly CheckBox _current = new()
    {
        Content = Text(Pick("This folder", "当前文件夹"), 13), MinWidth = 0, MinHeight = 28, IsEnabled = false
    };
    private readonly ListView _list = new()
    {
        SelectionMode = ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled = true,
        ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid ColumnSpacing="10">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="20" />
                        <ColumnDefinition Width="*" />
                    </Grid.ColumnDefinitions>
                    <FontIcon FontFamily="Segoe Fluent Icons" FontSize="16" Glyph="{Binding Glyph}"/>
                    <TextBlock Grid.Column="1" Text="{Binding Name}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
                </Grid>
            </DataTemplate>
            """)
    };
    private ContentDialog _dialog = null!;
    private Button _clear = null!, _up = null!;
    private int _request;
    private bool _refreshing;
    public StackPanel Body { get; } = new() { Spacing = 8, Width = 548 };
    public string? Folder { get; private set; }
    public string[] Files { get; private set; } = [];

    public void Attach(ContentDialog dialog, string? initial)
    {
        _dialog = dialog;
        dialog.Resources["ContentDialogMaxWidth"] = 608d;
        dialog.PrimaryButtonClick += Add;
        dialog.Closing += (_, _) => _lifetime.Cancel();
        var root = dialog.XamlRoot;
        _location.PlaceholderText = Pick("This PC", "此电脑");
        AutomationProperties.SetName(_location, Pick("Folder path", "文件夹路径"));
        AutomationProperties.SetName(_links, _links.PlaceholderText);
        AutomationProperties.SetName(_list, Pick("Files and folders", "文件和文件夹"));
        AutomationProperties.SetAutomationId(_list, "MediaEntries");
        AutomationProperties.SetAutomationId(_links, "MediaAddresses");
        _location.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            Go();
        };
        _location.TextChanged += (_, _) => Update();
        _links.TextChanged += (_, _) => Update();

        var bar = Columns(-1, -1, 0, -1);
        bar.ColumnSpacing = 4;
        bar.Place(ButtonOf(Icon("\uE7F8"), _location.PlaceholderText, () => Browse(null), 32, 32));
        _up = bar.Place(ButtonOf(Icon("\uE74A"), Pick("Up one level", "上一级"),
            () => Browse(Folder == null ? null : Path.GetDirectoryName(Folder)), 32, 32), 1);
        bar.Place(_location, 2);
        bar.Place(ButtonOf(Icon("\uE72A"), Pick("Go to folder", "转到文件夹"), Go, 32, 32), 3);
        Body.Children.Add(bar);

        var shortcuts = new Grid { ColumnSpacing = 4 };
        var icons = new List<FontIcon>();
        void Shortcut(string title, string glyph, string path)
        {
            if (path.Length == 0) return;
            var icon = Icon(glyph, 14);
            icons.Add(icon);
            shortcuts.ColumnDefinitions.Add(new());
            var button = ButtonOf(Row(6, icon, Text(title, 13)), title, () => Browse(path), double.NaN, 32);
            button.HorizontalAlignment = H.Stretch;
            shortcuts.Place(button, shortcuts.Children.Count);
        }
        string Special(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        var home = Special(Environment.SpecialFolder.UserProfile);
        var videos = Special(Environment.SpecialFolder.MyVideos);
        Shortcut(Pick("Home", "用户目录"), "\uE80F", home);
        Shortcut(Pick("Desktop", "桌面"), "\uE770", Special(Environment.SpecialFolder.DesktopDirectory));
        Shortcut(Pick("Downloads", "下载"), "\uE896", Path.Combine(home, "Downloads"));
        Shortcut(Pick("Music", "音乐"), "\uE8D6", Special(Environment.SpecialFolder.MyMusic));
        Shortcut(Pick("Videos", "视频"), "\uE8B2", videos);
        Body.Children.Add(shortcuts);
        var fields = Columns(0, -1, -1);
        for (int i = 0; i < 4; i++) fields.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var hint = fields.Place(WrappedText(Pick("Check items. Double-click a folder to open it.", "勾选文件或文件夹，双击文件夹进入。"), 13));
        Grid.SetColumnSpan(hint, 2);
        fields.Place(_current, 2);
        _current.Click += (_, _) =>
        {
            if (Folder == null) return;
            if (_current.IsChecked == true) _checked.Add(Folder);
            else _checked.Remove(Folder);
            Update();
        };
        Body.Children.Add(fields);

        _list.SelectionChanged += (_, e) =>
        {
            if (_refreshing) return;
            foreach (var item in e.RemovedItems.OfType<Entry>()) _checked.Remove(item.Path);
            foreach (var item in e.AddedItems.OfType<Entry>()) _checked.Add(item.Path);
            Update();
        };
        _list.DoubleTapped += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject element) EnterFolder(element);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && e.OriginalSource is DependencyObject element)
                e.Handled = EnterFolder(element);
        };
        Grid.SetColumnSpan(fields.Place(new Border
        {
            BorderThickness = new(1), CornerRadius = new(6), BorderBrush = Brush(0x35808080), Child = _list
        }, row: 1), 3);
        Grid.SetColumnSpan(fields.Place(_links, row: 2), 3);
        fields.Place(_status, row: 3);
        _clear = fields.Place(ButtonOf(Text(Pick("Clear", "清空"), 12), Pick("Clear selection", "清空选择"), () =>
        {
            _checked.Clear();
            _current.IsChecked = false;
            _list.SelectedItems.Clear();
            _links.Text = "";
            _location.Text = Folder ?? "";
            Update();
        }, 48, 28), 1, 3);
        void Fit(XamlRoot window, XamlRootChangedEventArgs? _)
        {
            var compact = window.Size.Height < 510;
            // Keep validation visible above the dialog buttons even when
            // the user shrinks the player with a selection already made.
            bool shortWindow = window.Size.Height < 450;
            Body.MaxWidth = Math.Max(210, window.Size.Width - 84);
            Body.Spacing = fields.RowSpacing = shortWindow ? 4 : 8;
            hint.Visibility = shortWindow ? Collapsed : Visibility.Visible;
            Grid.SetRow(_current, shortWindow ? 3 : 0);
            Grid.SetColumn(_clear, shortWindow ? 1 : 2);
            _clear.HorizontalAlignment = H.Right;
            Grid.SetColumnSpan(_status, shortWindow ? 1 : 2);
            _links.MaxHeight = compact ? 32 : 68;
            shortcuts.Visibility = compact ? Collapsed : Visibility.Visible;
            foreach (var icon in icons) icon.Visibility = Body.MaxWidth < 500 && !IsChinese ? Collapsed : Visibility.Visible;
            _list.Height = Math.Clamp(window.Size.Height - (shortWindow ? 314 : compact ? 381 : 422), 70, 270);
        }
        Fit(root, null);
        dialog.Opened += (_, _) => root.Changed += Fit;
        dialog.Closed += (_, _) => root.Changed -= Fit;
        Browse(initial ?? (videos.Length > 0 ? videos : home), home);
    }

    private void Go()
    {
        var path = _location.Text.Trim().Trim('"');
        if (!MpvPlayer.IsWebMedia(path)) { Browse(path); return; }
        _links.Text = string.IsNullOrWhiteSpace(_links.Text) ? path : _links.Text.TrimEnd() + "\r\n" + path;
        _location.Text = Folder ?? "";
    }

    private bool EnterFolder(DependencyObject element)
    {
        DependencyObject? node = element;
        while (node != null && node != _list && node is not ListViewItem) node = VisualTreeHelper.GetParent(node);
        if (node is not ListViewItem container || _list.ItemFromContainer(container) is not Entry { Folder: true } entry)
            return false;
        _list.SelectedItems.Remove(entry);
        Browse(entry.Path);
        return true;
    }

    private Entry[] Entries(string? path, CancellationToken token)
    {
        if (path == null) return Directory.GetLogicalDrives().Select(d => new Entry(d, true, d)).ToArray();
        var options = new EnumerationOptions { IgnoreInaccessible = false };
        var entries = new List<Entry>();
        foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
        {
            token.ThrowIfCancellationRequested();
            if (item is DirectoryInfo || MediaLibrary.IsMedia(item.Name) || pictures && MediaLibrary.IsPicture(item.Name))
                entries.Add(new(item.FullName, item is DirectoryInfo, item.Name));
        }
        return entries.OrderByDescending(e => e.Folder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private async void Browse(string? path, string? fallback = null)
    {
        int request = ++_request;
        var token = _lifetime.Token;
        try
        {
            path = string.IsNullOrWhiteSpace(path) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Trim('"')));
            _list.IsEnabled = false;
            Update(Pick("Loading…", "正在读取…"));
            var entries = await Task.Run(() => Entries(path, token), token);
            if (request != _request || token.IsCancellationRequested) return;
            _refreshing = true;
            Folder = path;
            _up.IsEnabled = _current.IsEnabled = path != null;
            _current.IsChecked = path != null && _checked.Contains(path);
            _location.Text = path ?? "";
            _list.ItemsSource = entries;
            foreach (var entry in entries)
                if (_checked.Contains(entry.Path)) _list.SelectedItems.Add(entry);
            if (entries.Length > 0) _list.ScrollIntoView(entries[0]);
            _refreshing = false;
            Update(entries.Length == 0 ? Pick("No media here.", "此处没有可添加的媒体。") : null);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (request != _request || token.IsCancellationRequested) return;
            if (fallback != null && path != fallback) { Browse(fallback); return; }
            _location.Text = Folder ?? "";
            Update(Pick("Can't open this folder. Try another location.", "无法打开此文件夹，请换个位置。"));
        }
        finally { if (request == _request && !token.IsCancellationRequested) _list.IsEnabled = true; }
    }

    private bool TypedPath => !string.IsNullOrWhiteSpace(_location.Text) &&
        !StringComparer.OrdinalIgnoreCase.Equals(_location.Text, Folder);

    private IEnumerable<string> Selection()
    {
        var paths = _links.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Trim('"')).Concat(_checked);
        return TypedPath ? paths.Append(_location.Text.Trim().Trim('"')) : paths;
    }

    private void Update(string? message = null)
    {
        if (_refreshing || _clear == null) return;
        int count = Selection().Distinct(MediaLibrary.MediaPaths).Count();
        _dialog.IsPrimaryButtonEnabled = _clear.IsEnabled = count > 0;
        _status.Text = message ?? (count > 0 ? Pick($"{count} selected", $"已选择 {count} 项") :
            Pick("Folders include media in subfolders.", "添加文件夹时也会包含子文件夹中的音视频。"));
    }

    private async void Add(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        var token = _lifetime.Token;
        args.Cancel = true;
        try
        {
            _status.Text = Pick("Reading selection…", "正在读取所选内容…");
            Files = await MediaLibrary.ResolveSelectionAsync(Selection(), pictures, token);
            if (token.IsCancellationRequested) return;
            if (Files.Length > 0) args.Cancel = false;
            else Update(Pick("No playable files found.", "没有找到可播放的文件。"));
        }
        catch (OperationCanceledException) { }
        catch (InvalidDataException)
        {
            Update(Pick("Check the file paths and HTTP or HTTPS media URLs.", "请检查文件路径和 HTTP 或 HTTPS 媒体地址。"));
        }
        finally { deferral.Complete(); }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
