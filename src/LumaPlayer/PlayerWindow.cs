using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinRT.Interop;

namespace LumaPlayer;

internal sealed partial class PlayerWindow : Window
{
    private const string AppName = "Luma 播放器";
    private readonly nint _hwnd;
    private readonly Grid _root = new() { Background = Clear };
    private readonly Grid _main = Columns(0, -1);
    private readonly Grid _titleBar = Columns(-1, 0, -1, 148);
    private readonly TextBlock _title = Text(AppName, 13, true);
    private readonly Grid _stage = new() { Background = Brush(0xFF08080B), Visibility = Collapsed };
    private readonly Grid _transport = new() { Visibility = Collapsed };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly InfoBar _notice = new() { Margin = new(12, 0, 12, 6) };
    private readonly PlaybackHistory _history = new();
    private readonly Image _brand = new() { Height = 21, Width = 21, Margin = new(16, 0, 10, 0) };
    private Button _back = null!;
    private Button _open = null!;
    private VideoSurface? _surface;
    private MpvPlayer? _player;
    private string[] _files = [];
    private string[] _additionalSubs = [];
    private int _index = -1;
    private bool _closing, _shutdown, _full, _picking, _loading;
    private long _saveAt, _hideNoticeAt, _hideControlsAt;
    private string? CurrentFile => _index >= 0 ? _files[_index] : null;

    public PlayerWindow()
    {
        Title = AppName;
        _hwnd = WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        try { SystemBackdrop = new MicaBackdrop(); }
        catch (Exception) { _root.Background = Brush(0xFF232331); _root.RequestedTheme = ElementTheme.Dark; }
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Luma.ico")); }
        catch (Exception) { StartupLog.Mark("保留默认窗口图标"); }
        var bounds = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(_hwnd) / 96.0;
        var width = Math.Min((int)(1080 * scale), bounds.Width - 36);
        var height = Math.Min((int)(710 * scale), bounds.Height - 36);
        AppWindow.MoveAndResize(new RectInt32(bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter normal)
        {
            normal.PreferredMinimumWidth = Math.Min(width, (int)(690 * scale));
            normal.PreferredMinimumHeight = Math.Min(height, (int)(450 * scale));
        }

        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            _root.RowDefinitions.Add(new() { Height = h });
        _root.Place(_titleBar);
        _root.Place(_notice, row: 1);
        _root.Place(_main, row: 2);
        _root.Place(_transport, row: 3);
        _main.Place(_home);
        _main.Place(_stage);
        _main.Place(_panel, 1);
        Content = _root;
        SetupTitle();
        SetupHome();
        SetupTransport();
        SetupInput();

        _root.Loaded += Ready;
        _root.SizeChanged += (_, _) => UpdateLayout();
        _root.ActualThemeChanged += (_, _) => TintCaption();
        _stage.SizeChanged += (_, _) => MoveVideo();
        _timer.Tick += (_, _) => Poll();
        AppWindow.Closing += Closing;
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void SetupTitle()
    {
        _titleBar.Height = 48;
        _back = Tool("\uE72B", "返回首页并停止播放", Home);
        _back.Margin = new(6, 0, 4, 0);
        _back.Visibility = Collapsed;
        _titleBar.Place(Row(0, _brand, _back));
        var drag = _titleBar.Place(new Grid { Background = Clear, Margin = new(0, 0, 10, 0) }, 1);
        drag.Place(_title);
        _open = Tool("\uE8E5", "打开文件  Ctrl+O", () => Pick());
        _open.Visibility = Collapsed;
        _titleBar.Place(Row(4, _open, Tool("\uE765", "快捷键", () => Toggle(PanelKind.Keys)),
            Tool("\uE946", "媒体信息与关于", () => Toggle(PanelKind.Info))), 2);
        SetTitleBar(drag);
        TintCaption();
    }

    private void TintCaption()
    {
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = _root.ActualTheme == ElementTheme.Dark
            ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
    }

    private async void Ready(object sender, RoutedEventArgs args)
    {
        _root.Loaded -= Ready;
        StartupLog.Mark("WinUI 窗口已加载");
        _root.XamlRoot.Changed += (_, _) => MoveVideo();
        UpdateLayout();
        _timer.Start();
        var paths = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (paths.Length > 0) Accept(paths);
        try
        {
            var mark = await LoadAsset("Mark.png");
            _brand.Source = _heroIcon.Source = mark;
            var art = await LoadAsset("Lake.png");
            _heroImage.Source = _audioImage.Source = art;
        }
        catch (Exception) { Notify("未能读取背景图片。请完整解压程序文件夹。", true); }
        StartUpdateCheck();
    }

    private void UpdateLayout()
    {
        if (_root.ActualWidth <= 0) return;
        AdjustHome();
        _volume.Visibility = _root.ActualWidth < 850 ? Collapsed : Visibility.Visible;
        _previous.Visibility = _next.Visibility = _root.ActualWidth < 750 ? Collapsed : Visibility.Visible;
        _panel.Width = Math.Clamp(_root.ActualWidth * .32, 268, 348);
        MoveVideo();
    }

    private void MoveVideo()
    {
        if (_closing) return;
        if (_player is { Loaded: true, Width: > 0, Height: > 0 } && CurrentFile != null)
            _surface?.Position(_stage, _root);
        else _surface?.Hide();
    }

    private void Notify(string text, bool problem = false)
    {
        _notice.Message = text;
        _notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        _notice.IsOpen = true;
        _hideNoticeAt = Environment.TickCount64 + (problem ? 7000 : 3200);
    }

    private bool EnsureEngine()
    {
        try
        {
            if (_player != null) return true;
            _surface ??= new VideoSurface(_hwnd);
            _player = new MpvPlayer(_surface.Handle);
            _player.FileLoaded += Started;
            _player.PlaybackEnded += () =>
            {
                if (_index + 1 < _files.Length) StartAt(_index + 1);
                else
                {
                    SavePosition();
                    RevealControls();
                }
            };
            _player.Error += problem =>
            {
                if (_player.IsDisposed) _player = null;
                if (_player?.Loaded != true && CurrentFile != null) Home();
                Notify(problem, true);
            };
            return true;
        }
        catch (Exception ex)
        {
            Notify(ex is DllNotFoundException or BadImageFormatException
                ? "无法加载播放内核。请完整解压 x64 版，并确认 libmpv-2.dll 位于程序旁。"
                : $"播放器初始化失败。{ex.Message}", true);
            return false;
        }
    }

    private readonly CancellationTokenSource _shutdownToken = new();
    private bool _installing;

    private async Task<bool> PrepareEngine()
    {
        if (_player != null) return true;
        _installing = true;
        try
        {
            if (!await MpvDistribution.VerifyAsync(_shutdownToken.Token))
            {
                if (StartupLog.Diagnostic || _closing) return false;
                var prompt = new ContentDialog
                {
                    XamlRoot = _root.XamlRoot, Title = "准备播放内核",
                    Content = "首次播放需要 libmpv 0.42.0。可以从 mpv 官方 GitHub 下载并校验约 54 MB 的内核，或将现有的 libmpv-2.dll 放在播放器旁边。",
                    PrimaryButtonText = "下载并播放", CloseButtonText = "取消"
                };
                if (await prompt.ShowAsync() != ContentDialogResult.Primary || _closing) return false;
                await MpvDistribution.InstallAsync(new Progress<int>(percent =>
                {
                    if (_installing && !_closing) Notify($"正在准备播放内核   {percent}%");
                }), _shutdownToken.Token);
            }
            return !_closing && EnsureEngine();
        }
        catch (Exception e)
        {
            if (!_closing) Notify($"无法准备播放内核。{e.GetBaseException().Message}", true);
            return false;
        }
        finally { _installing = false; }
    }

    private async void Accept(IEnumerable<string> paths)
    {
        if (_closing || _installing) return;
        var files = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var media = files.Where(p => !IsSubtitle(p)).ToArray();
        var subs = files.Where(IsSubtitle).ToArray();
        if (media.Length == 0)
        {
            if (subs.Length == 0) Notify("找不到文件。请检查路径或磁盘连接。", true);
            else if (_player?.Loaded == true)
            {
                foreach (var file in subs) _player.AddSubtitle(file);
                OpenPanel(PanelKind.Subs);
            }
            else Notify("请先打开视频，再添加字幕。", true);
            return;
        }
        if (!await PrepareEngine()) return;
        SavePosition();
        _index = -1;
        _files = media;
        _additionalSubs = subs;
        OpenPanel(PanelKind.None);
        StartAt(0);
    }

    private void StartAt(int index)
    {
        if (index < 0 || index >= _files.Length || _player == null || _closing) return;
        SavePosition();
        _index = index;
        _loading = true;
        _surface!.Hide();
        _notice.IsOpen = false;
        _home.Visibility = _brand.Visibility = Collapsed;
        _stage.Visibility = _back.Visibility = _open.Visibility = _transport.Visibility = Visibility.Visible;
        _audio.Visibility = _progressRing.Visibility = Visibility.Visible;
        _progressRing.IsActive = true;
        _audioTitle.Text = _title.Text = Path.GetFileName(CurrentFile);
        Title = $"{_title.Text} – {AppName}";
        _audioDetail.Text = "正在打开…";
        _seekDue = _holdSeekUntil = 0;
        _play.IsEnabled = _seek.IsEnabled = false;
        _player.Load(CurrentFile!);
        _player.SetSpeed(1);
        RefreshPanel();
        RevealControls();
    }

    private void Started()
    {
        if (CurrentFile == null || _player == null) return;
        _loading = false;
        _progressRing.Visibility = Collapsed;
        _progressRing.IsActive = false;
        var seconds = _history.ResumePosition(CurrentFile);
        if (seconds > 0)
        {
            _player.Seek(seconds);
            Notify($"已从 {Clock(seconds)} 继续播放");
        }
        _saveAt = Environment.TickCount64 + 1500;
        foreach (var file in _additionalSubs) _player.AddSubtitle(file);
        _additionalSubs = [];
    }

    private void SavePosition()
    {
        if (_player is not { Loaded: true } p || CurrentFile == null || _loading) return;
        _history.Record(CurrentFile, p.Ended ? p.Duration : p.Position, p.Duration);
        _saveAt = Environment.TickCount64 + 10000;
    }

    private void Poll()
    {
        if (_closing) return;
        var now = Environment.TickCount64;
        if (_notice.IsOpen && now >= _hideNoticeAt) _notice.IsOpen = false;
        _player?.Poll();
        if (_player == null || CurrentFile == null) return;
        if (_player.Loaded)
        {
            if (now >= _saveAt)
            {
                var last = _history.Entries.FirstOrDefault();
                if (last?.Path != CurrentFile || Math.Abs(last.Position - _player.Position) > .1)
                    SavePosition();
                else _saveAt = now + 10000;
            }
            bool video = _player.Width > 0 && _player.Height > 0;
            _audio.Visibility = video ? Collapsed : Visibility.Visible;
            if (!video) _audioDetail.Text = AudioDetails();
        }
        UpdateControls(now);
        UpdateFullScreen(now);
        MoveVideo();
        if (_selected != PanelKind.None) RefreshPanel();
    }

    private void Home()
    {
        SavePosition();
        if (_full) SetFullScreen(false);
        _index = -1;
        _loading = false;
        _additionalSubs = _files = [];
        _player?.Stop();
        _surface?.Hide();
        _stage.Visibility = _back.Visibility = _open.Visibility = _transport.Visibility = Collapsed;
        _home.Visibility = _brand.Visibility = Visibility.Visible;
        _progressRing.IsActive = false;
        _title.Text = Title = AppName;
        OpenPanel(PanelKind.None);
        _notice.IsOpen = false;
        ShowHistory();
    }

    private async void Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_shutdown) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        _shutdownToken.Cancel();
        _root.IsHitTestVisible = false;
        _timer.Stop();
        SavePosition();
        _surface?.Hide();
        // Keep pumping Win32 messages while libmpv tears down its child HWND.
        await Task.Yield();
        if (_player != null) await _player.DisposeAsync();
        _surface?.Dispose();
        _shutdown = true;
        Close();
    }
}
