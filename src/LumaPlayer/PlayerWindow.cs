using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinRT.Interop;

namespace LumaPlayer;

internal sealed partial class PlayerWindow : Window
{
    private static string AppName => Pick("Media Player", "媒体播放器");
    private readonly nint _hwnd;
    private readonly string[] _startupFiles;
    private readonly Border _backing = new();
    private readonly PlayerRoot _root = new() { Background = Clear };
    private readonly Grid _titleBar = Columns(0, 138);
    private readonly Grid _heading = Columns(48, 40, 0);
    private TitleLayout? _titleLayout;
    private readonly TextBlock _title = Text(AppName, 12);
    private readonly Grid _stage = new()
    {
        Background = Brush(0xFF000000), Visibility = Collapsed,
        RequestedTheme = ElementTheme.Dark, IsTabStop = true
    };
    private readonly Grid _transport = new();
    private static readonly TimeSpan PlaybackInterval = TimeSpan.FromMilliseconds(80);
    private readonly DispatcherTimer _timer = new() { Interval = PlaybackInterval };
    private long _fastPollUntil;
    private readonly InfoBar _notice = new() { Margin = new(12, 0, 12, 0) };
    private readonly PlaybackHistory _history = new();
    private readonly Viewbox _brand = TitleMark();
    private Button _back = null!;
    private readonly MediaLibrary _library = new();
    private readonly Windows.UI.ViewManagement.UISettings _accessibility = new();
    private bool _playingView, _mini, _modal;
    private VideoSurface? _surface;
    private MpvPlayer? _player;
    private string[] _files = [];
    private string[] _additionalSubs = [];
    private int _index = -1;
    private bool _pictureFile, _stillImage;
    private bool _closing, _shutdown, _full, _picking, _loading;
    private long _saveAt, _hideNoticeAt, _hideControlsAt;
    private string? CurrentFile => _index >= 0 ? _files[_index] : null;

    public PlayerWindow()
    {
        // Diagnostic launches never import the user's files or play their audio.
        bool testVideo = _checkNavigation || StartupLog.Diagnostic &&
            Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_PLAYBACK") == "1";
        _startupFiles = testVideo ? [Path.Combine(AppContext.BaseDirectory, "Luma-test.mkv")] :
            StartupLog.Diagnostic ? [] : Environment.GetCommandLineArgs().Skip(1).ToArray();
        bool videoLaunch = _startupFiles.FirstOrDefault(f => !IsSubtitle(f)) is { } file &&
            !MediaLibrary.IsAudio(file) && !MediaLibrary.IsPicture(file);
        if (videoLaunch)
        {
            _launchFiles = Task.Run(() => AvailableFiles(_startupFiles));
            _launchEngine = PrepareLaunchEngineAsync(_launchFiles, _shutdownToken.Token);
        }
        _root.Language = UiText.LanguageTag;
        Title = AppName;
        _hwnd = WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        ApplyTheme();
        // WinUI chooses the unpainted client color from the outermost
        // element, even before it attaches the composition backdrop.
        if (_startupFiles.Length != 0) _backing.RequestedTheme = ElementTheme.Dark;
        SetBackdrop(_startupFiles.Length != 0);
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Luma.ico")); }
        catch (Exception) { StartupLog.Mark("保留默认窗口图标"); }
        var bounds = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(_hwnd) / 96.0;
        var frame = AppWindow.Size;
        var client = AppWindow.ClientSize;
        var width = Math.Min((int)((videoLaunch ? 1280 : 1200) * scale) + frame.Width - client.Width, bounds.Width - 36);
        var height = Math.Min((int)((videoLaunch ? 784 : 932) * scale) + frame.Height - client.Height, bounds.Height - 36);
        AppWindow.MoveAndResize(new RectInt32(bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter normal)
        {
            normal.PreferredMinimumWidth = Math.Min(width, (int)(540 * scale));
            normal.PreferredMinimumHeight = Math.Min(height, (int)(380 * scale));
        }

        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            _root.RowDefinitions.Add(new() { Height = h });
        // During a switch the video still fills the host, including the two
        // control rows. Put their playback tint behind one continuous backdrop.
        _root.Place(_switchHeader);
        _root.Place(_switchFooter, row: 3);
        Grid.SetRowSpan(_root.Place(_switchBackdrop), _root.RowDefinitions.Count);
        _root.Place(_switchFooterTint, row: 3);
        // The restored page overlaps the title row to keep its heading fixed.
        // Paint their translucent tint once, including behind notifications.
        Grid.SetRowSpan(_root.Place(_pageBackground), 3);
        _root.Place(_titleBar);
        _root.Place(_notifications, row: 1);
        _notifications.Place(_notice, row: 1);
        SetupResumeNotice();
        _root.Place(_navigation, row: 2);
        _root.Place(_stage, row: 2);
        _root.Place(_transport, row: 3);
        // The overlay samples _root with transparent video pixels. Keep a
        // separate opaque backing below it until the D3D child covers them.
        _backing.Child = _root;
        Content = _backing;
        SetupTitle();
        if (_startupFiles.Length == 0) RenderPage(false);
        SetupTransport();
        SetupInput();
        if (_startupFiles.Length != 0)
        {
            if (videoLaunch) PrepareFileLaunch();
            ShowVideo(true, opening: true);
        }
        else TintChrome();

        _root.Loaded += Ready;
        _root.SizeChanged += (_, _) =>
        {
            EndViewSwitch();
            UpdateLayout(resizing: true);
        };
        _root.ActualThemeChanged += (_, _) => TintChrome();
        _stage.SizeChanged += (_, _) => QueueVideoLayout();
        _timer.Tick += (_, _) => Poll();
        Activated += (_, args) =>
        {
            _windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
            if (!_windowActive) _surface?.Pointer.Update(null, idle: false);
            UpdateCaptionInk();
            if (args.WindowActivationState != WindowActivationState.Deactivated && _playingView && !_closing)
                RevealControls();
        };
        AppWindow.Changed += (_, args) =>
        {
            if (!_closing && (args.DidSizeChange || args.DidPresenterChange)) ArrangeTitle();
        };
        AppWindow.Closing += Closing;
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void SetupTitle()
    {
        _back = SubtleButton(TitleBackIcon(), "", Back, double.NaN, double.NaN);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_back, "WindowBack");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_back, Pick("Back", "返回"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAcceleratorKey(_back, "Alt+Left");
        _back.HorizontalAlignment = H.Stretch;
        _back.VerticalAlignment = V.Stretch;
        _back.MinWidth = _back.MinHeight = 0;
        _back.HorizontalContentAlignment = H.Center;
        _back.VerticalContentAlignment = V.Center;
        _back.IsEnabled = false;
        _titleBar.Place(_heading);
        _heading.Place(_back);
        _heading.Place(_brand, 1);
        var drag = _heading.Place(new Grid { Background = Clear }, 2);
        drag.Place(_title);
        SetTitleBar(drag);
        SetupCaptionButtons();
    }

    private void ArrangeTitle()
    {
        var scale = _root.XamlRoot?.RasterizationScale ?? GetDpiForWindow(_hwnd) / 96d;
        var metrics = TitleLayout.Measure(_playingView, IsMaximized, scale);
        if (_titleLayout != metrics)
        {
            _titleLayout = metrics;
            _titleBar.Height = metrics.Height;
            // The restored inset belongs to the sidebar. Keep the right
            // page heading at the same height in both window states.
            if (!_playingView) _body.Margin = new(1, 34 - metrics.Height, 0, 0);
            _brand.Margin = _title.Margin = new(0, metrics.Top, 0, metrics.Bottom);
            // Fit a square around the arrow without shifting the brand or
            // changing the full caption target over video.
            const int inset = 2;
            const int side = TitleLayout.CaptionHeight - 2 * inset;
            double x = (metrics.Back - side) / 2d;
            _back.Margin = _playingView ? new(0) : new(x, metrics.Top + inset, x, metrics.Bottom + inset);
            _back.CornerRadius = new(_playingView ? 0 : ButtonRadius);
            _heading.ColumnDefinitions[0].Width = new(metrics.Back);
            _heading.ColumnDefinitions[1].Width = new(metrics.Brand);
        }
        ArrangeCaptionButtons();
    }

    private void ApplyTheme() => _backing.RequestedTheme = _root.RequestedTheme = _library.Theme switch
    {
        "Light" => ElementTheme.Light,
        "System" => ElementTheme.Default,
        _ => ElementTheme.Dark
    };

    private void ApplyAccent()
    {
        var color = Brush(0xFFFF8533).Color;
        if (_library.UseSystemAccent)
        {
            try { color = _accessibility.GetColorValue(Windows.UI.ViewManagement.UIColorType.AccentLight2); }
            catch (Exception) { /* Keep the default media color if the OS theme is unavailable. */ }
        }
        Accent.Color = color;
        AccentHover.Color = _library.UseSystemAccent ? color : Brush(0xFFFF964B).Color;
    }

    private void TintChrome()
    {
        ApplyAccent();
        bool dark = _root.ActualTheme == ElementTheme.Dark;
        var foreground = _playingView ? ElementTheme.Dark : ElementTheme.Default;
        _titleBar.RequestedTheme = _transport.RequestedTheme = foreground;
        ArrangeTitle();
        // Let the system tint the surface and supply the inactive-window fallback.
        bool switching = _viewSwitch != null;
        bool overlay = _playingView && _surface?.Composited == true;
        // Only the shell launch logo has a grey background. Preparing the
        // next composition island must not turn a black playing surface grey.
        bool opening = _playingView && (_launchCover != null || _launchProgress != null);
        var backing = Brush(opening ? 0xFF202020u : 0xFF000000u);
        _backing.Background = _playingView ? backing : null;
        var videoBase = overlay ? Clear : backing;
        _root.Background = switching ? Clear : _playingView ? videoBase :
            SystemBackdrop != null ? Clear : Brush(dark ? 0xFF202020 : 0xFFF3F3F3);
        _stage.Background = switching ? Clear : videoBase;
        var layer = Brush(dark ? 0x07FFFFFFu : 0x80FFFFFFu);
        var chrome = Brush(overlay ? 0xB31D1D1Du : opening ? 0xFF1D1D1Du : 0xFF141414u);
        // The caption buttons must stay above the launch cover. Fade the
        // title bar's tint underneath it, on the same layer as the footer.
        if (!switching)
        {
            _switchHeader.Visibility = _launchCover != null ? Visibility.Visible : Collapsed;
            if (_launchCover != null) _switchHeader.Background = chrome;
        }
        _titleBar.Background = !switching && _playingView && _launchCover == null ? chrome : Clear;
        _transport.Background = switching ? Clear : _playingView ? chrome : layer;
        _transport.BorderBrush = _playingView ? Clear : Brush(0x32000000);
        _playCore.Background = _playingView ? Brush(0x0FFFFFFF) : dark ? Brush(0xFF303030) : Brush(0xFFFAFAFA);
        if (_launchProgress == null && _player?.Loaded == true) _ring.Stroke = PlayRing;
        _pageBackground.Background = layer;
        if (_play != null) UpdateTransportInk();
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = dark || _playingView ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        UpdateCaptionInk();
    }

    private bool _libraryStarted;
    private void EnsureLibrary()
    {
        if (_libraryStarted || _closing || StartupLog.Diagnostic) return;
        _libraryStarted = true;
        LoadLibrary(discover: true);
    }

    private async void Ready(object sender, RoutedEventArgs args)
    {
        _root.Loaded -= Ready;
        var scale = _root.XamlRoot.RasterizationScale;
        _root.XamlRoot.Changed += (root, _) =>
        {
            if (scale == root.RasterizationScale) return;
            scale = root.RasterizationScale;
            foreach (var tile in _videoTiles) FitVideoTile(tile, scale);
            ArrangeTitle();
            QueueVideoLayout();
        };
        TintChrome();
        UpdateLayout();
        _timer.Start();
        StartupLog.Mark("WinUI 窗口已加载");
        if (_startupFiles.Length != 0)
        {
            var intro = BeginFileLaunchAsync();
            if (GetForegroundWindow() == _hwnd) _stage.Focus(FocusState.Programmatic);
            await OpenFilesAsync(_startupFiles, null);
            if (_closing) return;
            if (CurrentFile == null) ShowVideo(false);
            await intro;
            if (_closing) return;
        }
        else
        {
            // Use the selected destination, so startup neither puts a caret
            // in Search nor paints a keyboard outline around Open file.
            _destinations[Location.Home].Focus(FocusState.Programmatic);
            EnsureLibrary();
        }
        try
        {
            var mark = await LoadAsset("Mark.png");
            _fallbackImage = mark;
            _audioImage.Source ??= mark;
            _heroImage.Source = await LoadAsset("Welcome.png");
        }
        catch (Exception) { Notify(Pick("Couldn't load the background image. Run the installer again.", "未能读取背景图片，请重新运行安装程序。"), true); }
        if (_checkNavigation)
            await CheckNavigationAsync();
        else if (StartupLog.Diagnostic && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_DEFAULTS") == "1")
            await CheckDefaultAppsAsync();
        else if (StartupLog.Diagnostic && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_VOLUME") == "1")
            await CheckVolumeAsync(_startupFiles.Length != 0);
        else StartUpdateCheck();
    }

    private WindowLayout? _layout;

    private void UpdateLayout(bool resizing = false)
    {
        var width = _root.ActualWidth;
        if (width <= 0 || _closing) return;
        if (resizing && _playingView && CurrentFile != null && _player?.PlaybackReady != true)
            _surface?.Prepare(VideoClientSize());
        UpdateSnapRegion();
        var previous = _layout;
        var layout = WindowLayout.Measure(width, previous);
        _layout = layout;
        if (layout.Expanded != previous?.Expanded)
        {
            _navigation.PaneDisplayMode = layout.Expanded
                ? NavigationViewPaneDisplayMode.Left : NavigationViewPaneDisplayMode.LeftCompact;
            _navigation.IsPaneOpen = layout.Expanded;
            _pageBackground.Margin = new(layout.Expanded ? _navigation.OpenPaneLength : _navigation.CompactPaneLength, 0, 0, 0);
        }
        if (!resizing || layout.Transport != previous?.Transport) FitTransport();
        if (_playingView) QueueVideoLayout();
        // The tile stays 128 x 72 when its row moves. Position the live
        // child in this layout pass, including when the tile collapses.
        else if (resizing && _viewSwitch == null) MoveVideo();
    }

    private bool _videoLayoutPending;

    private SizeInt32 VideoClientSize()
    {
        // Use the same island extent as VideoSurface.Measure. The HWND
        // client height can include one additional pixel above the island.
        if (_root.XamlRoot is not { } root || _root.ActualHeight <= 0 || _root.ActualWidth <= 0)
            return AppWindow.ClientSize;
        return new((int)Math.Round(_root.ActualWidth * root.RasterizationScale),
            (int)Math.Round(_root.ActualHeight * root.RasterizationScale));
    }

    private void QueueVideoLayout()
    {
        if (_closing || !_playingView || _surface == null || _videoLayoutPending) return;
        // SizeChanged events from different rows can refer to different passes.
        // Use one snapshot of the arranged XAML tree for the child HWND.
        _videoLayoutPending = true;
        StartChromeRendering();
    }

    private void MoveVideo()
    {
        if (_closing || _surface == null || (_playingView && _videoLayoutPending)) return;
        // Only stage a clipped first frame under the logo. A fallback
        // child without a region would obscure the running animation.
        if (_launchCover != null && !_surface.ProjectionPending) return;
        if (_playingView && (!_modal || _aboutDialog != null && _surface.Composited) && _stage.XamlRoot is { } root &&
            _player is { PlaybackReady: true, Width: > 0, Height: > 0 } player && CurrentFile != null && !_loading)
        {
            var frame = VideoSurface.Measure(_stage, _root, _motion.Level, NoticeVisible);
            int bottom = frame.Bottom;
            if (_motion.CaptionLevel > _motion.Level)
            {
                int upcoming = VideoLayout.CoveredPixels(_transport.ActualHeight, root.RasterizationScale, _motion.CaptionLevel);
                bottom = Math.Min(bottom, frame.Height - upcoming);
            }
            player.SetSubtitleViewport(frame.Height, bottom);
            bool wasComposited = _surface.Composited;
            if (_launchCover != null && !wasComposited) _surface.ProjectPage(true);
            _surface.Position(frame, _root, _titleBar.ActualHeight + _notifications.ActualHeight, _transport.ActualHeight,
                behindCover: _launchCover != null);
            if (_surface.Composited != wasComposited) TintChrome();
            if (!wasComposited && _surface.Composited && _surface.ProjectionPending && _viewSwitch == null)
                CompositionTarget.Rendered += OnFirstFrameRendered;
            // The clipped fallback has no pending composition callback.
            if (_surface.Frame != null && !_surface.ProjectionPending) player.ReleaseFirstFrame();
            bool busy = _scrub.Active || _picking || _otherFlyouts > 0 || _flyouts.ContainsValue(true);
            _surface.Pointer.Update(busy ? null : _surface.Frame,
                !busy && !_motion.Visible && (_stillImage || !player.Paused && !player.Ended));
        }
        else
        {
            // A new video either has a masked host or reuses the current
            // video surface. Keep both intact across metadata-only events.
            if (_playingView && !_modal && (_surface.ProjectionPending || _surface.Composited) && CurrentFile != null &&
                (_loading || _player?.PlaybackReady == false ||
                    _player is { AudioOnly: false } pending && (pending.Width <= 0 || pending.Height <= 0))) return;
            if (_viewSwitch != null && !_playingView && !_modal && CurrentFile != null) return;
            bool wasComposited = _surface.Composited;
            bool preview = !_playingView && !_modal && !_loading && !_stillImage && CurrentFile != null &&
                _nowTile.Visibility == Visibility.Visible && _nowButton.Visibility == Visibility.Visible &&
                _player is { PlaybackReady: true, Width: > 0, Height: > 0 } && _surface.Preview(_nowTile, _root);
            if (preview) _player!.SetSubtitleViewport(1, 1);
            else _surface.Hide();
            if (wasComposited) TintChrome();
        }
    }

    private void Notify(string text, bool problem = false)
    {
        DismissResumeNotice();
        _notice.Message = text;
        _notice.Severity = problem ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        _notice.IsOpen = true;
        if (_playingView) RevealControls();
        _hideNoticeAt = Environment.TickCount64 + (problem ? 7000 : 3200);
    }

    private bool EnsureEngine()
    {
        try
        {
            if (_player != null) return true;
            _surface ??= new VideoSurface(_hwnd, VideoClientSize(), _root);
            _player = new MpvPlayer(_surface.Handle, headless: _checkNavigation, silent: StartupLog.Diagnostic);
            _player.FileLoaded += Started;
            _player.PlaybackEnded += Ended;
            _player.Error += problem =>
            {
                if (_player?.IsDisposed == true) _player = null;
                if (_player?.Loaded != true && CurrentFile != null)
                    FinishPlayback(keepQueue: _files.Length > 1);
                Notify(problem, true);
            };
            return true;
        }
        catch (Exception ex) when (ex is not (DllNotFoundException or BadImageFormatException))
        {
            Notify(Pick($"Couldn't start the player. {ex.Message}", $"播放器初始化失败。{ex.Message}"), true);
            return false;
        }
    }

    private readonly CancellationTokenSource _shutdownToken = new();
    private bool _installing;

    private async Task<bool> PrepareEngine(Task<bool>? preparation = null)
    {
        if (_player != null) return true;
        _installing = true;
        try
        {
            if (!await (preparation ?? MpvDistribution.PrepareAsync(_shutdownToken.Token)))
            {
                if (StartupLog.Diagnostic || _closing) return false;
                EndFileLaunch();
                var prompt = new ContentDialog
                {
                    Language = UiText.LanguageTag, RequestedTheme = _root.RequestedTheme,
                    XamlRoot = _root.XamlRoot, Title = Pick("Set up the playback engine", "准备播放内核"),
                    Content = Pick("To play media, Luma Player needs mpv. Download and verify libmpv 0.42.0 " +
                        "(about 54 MB) from the official mpv repository on GitHub? You can check for newer versions under Version and updates.",
                        "首次播放需要安装 mpv 内核。是否从 mpv 官方 GitHub 下载并校验 libmpv 0.42.0（约 54 MB）？安装后可在“版本与更新”中检查新版。"),
                    PrimaryButtonText = Pick("Download and play", "下载并播放"), CloseButtonText = Pick("Cancel", "取消")
                };
                if (await prompt.ShowAsync() != ContentDialogResult.Primary || _closing) return false;
                await MpvDistribution.InstallAsync(new Progress<int>(percent =>
                {
                    if (_installing && !_closing) Notify(Pick($"Setting up the playback engine   {percent}%", $"正在准备播放内核   {percent}%"));
                }), _shutdownToken.Token);
                if (!await MpvDistribution.PrepareAsync(_shutdownToken.Token)) throw new DllNotFoundException();
            }
            if (_closing) return false;
            if (_launchCover != null)
            {
                // Present the first layout before initializing the decoder's child window.
                try
                {
                    await Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_root)
                        .Compositor.RequestCommitAsync();
                }
                catch (System.Runtime.InteropServices.COMException) { RemoveLaunchCover(); }
            }
            return !_closing && EnsureEngine();
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException)
        {
            if (!_closing) Notify(Pick("Couldn't load the playback engine. Check your custom engine or check for updates in Settings.", "无法加载播放内核。请检查自定义内核或在设置中检查更新。"), true);
            return false;
        }
        catch (Exception e)
        {
            if (!_closing) Notify(Pick($"Couldn't set up the playback engine. {e.GetBaseException().Message}", $"无法准备播放内核。{e.GetBaseException().Message}"), true);
            return false;
        }
        finally { _installing = false; }
    }

    private async void Accept(IEnumerable<string> paths, string? first = null) => await OpenFilesAsync(paths, first);

    private static string[] AvailableFiles(string[] paths) => paths.Distinct(MediaLibrary.MediaPaths)
        .Where(f => MpvPlayer.IsWebMedia(f) || File.Exists(f)).ToArray();

    private async Task OpenFilesAsync(IEnumerable<string> paths, string? first)
    {
        if (_closing || _installing) return;
        var target = _player?.FileGeneration;
        bool startup = ReferenceEquals(paths, _startupFiles);
        string[] files;
        if (startup && _launchFiles != null) files = await _launchFiles;
        else
        {
            var candidates = paths.ToArray();
            files = candidates.Length > 1 || startup
                ? await Task.Run(() => AvailableFiles(candidates))
                : AvailableFiles(candidates);
        }
        // A slow drive may respond after the user opened a different file.
        if (_closing || _installing || startup && target != _player?.FileGeneration) return;
        if (first != null && !files.Contains(first, MediaLibrary.MediaPaths))
        {
            Notify(Pick("File not found. Check the file path or drive connection.", "找不到该文件。请检查路径或磁盘连接。"), true);
            return;
        }
        var media = files.Where(p => !IsSubtitle(p)).ToArray();
        var subs = files.Where(IsSubtitle).ToArray();
        if (media.Length == 0)
        {
            if (subs.Length == 0) Notify(Pick("File not found. Check the file path or drive connection.", "找不到文件。请检查路径或磁盘连接。"), true);
            else if (target != _player?.FileGeneration) return;
            else if (!_stillImage && _player?.Loaded == true)
            {
                foreach (var file in subs) _player.AddSubtitle(file);
                RevealControls();
            }
            else Notify(Pick("Open a video before adding subtitles.", "请先打开视频，再添加字幕。"), true);
            return;
        }
        if (!await PrepareEngine(startup ? _launchEngine : null)) return;
        SavePosition();
        _index = -1;
        if (!ReferenceEquals(paths, _files))
        {
            _queueAdded.Clear();
            var added = DateTimeOffset.UtcNow;
            foreach (var path in media) _queueAdded[path] = added;
            // Keep an explicit Play all order (for example a Z–A playlist).
            _queueOrder = 0;
            if (media.Length > 1 && !media.SequenceEqual(SortQueue(media))) _queueOrder = CustomOrder;
        }
        _files = media;
        StartAt(Math.Max(0, Array.IndexOf(media, first)), show: !startup || _playingView, subtitles: subs);
    }

    private void StartAt(int index, bool show = true, bool advance = false, string[]? subtitles = null)
    {
        if (index < 0 || index >= _files.Length || _player == null || _closing) return;
        if (_index >= 0) EndFileLaunch();
        _timeEntry?.Hide();
        SavePosition();
        _index = index;
        // A new selection can replace a file before mpv emits FileLoaded.
        // A pending subtitle drop belongs only to the original load.
        _additionalSubs = subtitles ?? [];
        // Keep the explicit queue intact. mpv will tell us if this is an
        // animated picture after its asynchronous track information arrives.
        _pictureFile = _stillImage = MediaLibrary.IsPicture(_files[index]);
        if (!advance) ShuffleRemaining();
        _loading = true;
        bool stageVideo = (show || _playingView) && !_pictureFile &&
            !MpvPlayer.IsWebMedia(CurrentFile) && !MediaLibrary.IsAudio(CurrentFile!);
        // During a video-to-video load, keep the last presented frame and
        // controls in the same host until the replacement reaches playback.
        bool reuse = stageVideo && _playingView && _surface is { Composited: true, ProjectionPending: false };
        if (!reuse)
        {
            bool leavingVideo = _surface!.Composited;
            _surface.Hide();
            if (show || _playingView) _surface.Prepare(VideoClientSize());
            if (leavingVideo) TintChrome();
        }
        DismissResumeNotice();
        _notice.IsOpen = false;
        _audio.Visibility = Collapsed;
        if (show && !_playingView) ShowVideo(true, transition: stageVideo);
        else FitTransport();
        if (!_playingView && _page == Location.Queue) RenderPage(false);
        _audioTitle.Text = _nowPlaying.Text = _songs.GetValueOrDefault(CurrentFile!)?.Title ?? FileLabel(CurrentFile!);
        LoadArtwork(CurrentFile!);
        _nowButton.IsEnabled = true;
        Title = $"{_nowPlaying.Text} – {AppName}";
        ResetSeek();
        _play.IsEnabled = _seek.IsEnabled = false;
        _resumeFrom = StartupLog.Diagnostic || _pictureFile ? 0 : _history.ResumePosition(CurrentFile!);
        _player.Load(CurrentFile!, _resumeFrom, holdFirstFrame: _launchProgress != null || stageVideo);
        if (_index < 0 || _player == null) return;
        if (_player.WaitingForPresentation)
        {
            // FileLoaded and the dimensions can arrive on separate ticks.
            // Bound the higher cadence for slow disks and network sources.
            _fastPollUntil = Environment.TickCount64 + 1500;
            _timer.Interval = TimeSpan.FromMilliseconds(16);
        }
        _player.SetVolume(_volume.Value);
        _player.SetMuted(_muted);
        _player.SetSpeed(1);
        RevealControls();
    }

    private void Started()
    {
        if (CurrentFile == null || _player == null) return;
        _loading = false;
        if (_libraryStarted && !_pictureFile && !MpvPlayer.IsWebMedia(CurrentFile))
        {
            _library.Remember(new[] { CurrentFile });
            if (MediaLibrary.IsAudio(CurrentFile) && !_songs.ContainsKey(CurrentFile)) LoadLibrary();
        }
        _saveAt = Environment.TickCount64 + 1500;
        if (!_pictureFile)
            foreach (var file in _additionalSubs) _player.AddSubtitle(file);
        _additionalSubs = [];
    }

    private void SavePosition()
    {
        if (_pictureFile || StartupLog.Diagnostic || _player is not { PlaybackReady: true } p || CurrentFile == null || _loading) return;
        _history.Record(CurrentFile, p.Ended ? p.Duration : p.Position, p.Duration);
        _saveAt = Environment.TickCount64 + 10000;
    }

    private void Poll()
    {
        // A dispatcher tick can already be queued when Stop is called.
        if (_closing || !_timer.IsEnabled) return;
        var now = Environment.TickCount64;
        if (_notice.IsOpen && now >= _hideNoticeAt) _notice.IsOpen = false;
        // Drain decoder events under the logo so the dimensions and first
        // frame are ready without exposing the paused state to the UI.
        _player?.Poll();
        if (_fastPollUntil != 0 && (now >= _fastPollUntil || _player is not { WaitingForPresentation: true } ||
            _player is { PlaybackReady: true, Width: > 0, Height: > 0 }))
        {
            _fastPollUntil = 0;
            _timer.Interval = PlaybackInterval;
        }
        // A minimized window may receive neither animation completion nor
        // a rendered frame until restored. Audio should still start.
        if (_player is { WaitingForPresentation: true, PlaybackReady: true } &&
            AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        {
            RemoveLaunchCover();
            _player.ReleaseFirstFrame();
        }
        if (_player == null || CurrentFile == null) return;
        if (_launchCover != null && _player is not { PlaybackReady: true, Width: > 0, Height: > 0 }) return;
        // Keep the previous readout until mpv has the new resume point.
        if (_fastPollUntil != 0 && !_player.PlaybackReady) return;
        if (_player.Loaded)
        {
            if (_pictureFile)
            {
                // Still images can have a synthetic duration. Never pause mpv
                // based on a filename; timed GIFs and APNGs play normally.
                bool still = _player.IsStillImage || _player.Duration <= 0 || !double.IsFinite(_player.Duration);
                if (_stillImage != still)
                {
                    _stillImage = still;
                    FitTransport();
                }
            }
            else if (!StartupLog.Diagnostic && now >= _saveAt)
            {
                var last = _history.Entries.FirstOrDefault();
                if (last?.Path != CurrentFile || Math.Abs(last.Position - _player.Position) > .1)
                    SavePosition();
                else _saveAt = now + 10000;
            }
            // FileLoaded precedes dimensions and track selection. A video
            // with pending dimensions must never take the album-art path.
            bool audio = _player.AudioOnly;
            if (audio) _player.ReleaseFirstFrame();
            _audio.Visibility = audio ? Visibility.Visible : Collapsed;
            if (audio) _audioDetail.Text = _songs.TryGetValue(CurrentFile, out var track)
                ? Join(track.Artist, track.Album) : AudioDetails();
            if (_resumeFrom > 0 && _player.PlaybackReady &&
                (audio || _player.Width > 0 && _player.Height > 0)) ShowResumeNotice(_resumeFrom);
        }
        if (_launchProgress == null) UpdateControls(now);
        else if (_player.Loaded &&
            (_player.PlaybackReady || _player.Width > 0 || _player.AudioOnly))
        {
            UpdateControls(now);
            RestoreLaunchControls(animate: true);
        }
        if (_launchCover != null)
        {
            MoveVideo();
            return;
        }
        if (!StartupLog.Diagnostic) SyncSystemControls(now);
        if (!_checkingSubtitles) UpdateChrome(now);
        MoveVideo();
    }

    private void Back()
    {
        if (_aboutDialog != null) _aboutDialog.Hide();
        else if (_mini) MiniMode();
        else if (_full) SetFullScreen(false);
        else if (_playingView) ShowVideo(false, transition: true);
        else if (_trail.TryPop(out var route)) Navigate(route.Page, route.Detail, remember: false);
    }

    private void ShowVideo(bool visible, bool opening = false, bool transition = false)
    {
        if (visible && !opening && CurrentFile == null) return;
        double from = _viewSwitch != null ? _navigation.Opacity : _playingView ? 0 : 1;
        double backdrop = _viewSwitch != null ? _switchBackdrop.Opacity : from;
        double highlightWidth = _nowButton.ActualWidth *
            (_nowButton.RenderTransform is ScaleTransform feedback ? feedback.ScaleX : 1);
        if (!visible && _full) SetFullScreen(false);
        if (!visible && _mini) MiniMode();
        bool returning = _playingView && !visible;
        bool entering = visible && !_playingView;
        bool animate = transition && (entering || returning) && !_closing && !_modal && _root.IsLoaded &&
            (entering && _loading || _accessibility.AnimationsEnabled && _player is { Loaded: true });
        EndViewSwitch(reversing: animate);
        if (animate)
        {
            _viewSwitch = new();
            // Arm the projection before any layout or control visibility
            // change can resize the video child.
            _surface?.ProjectPage(true);
        }
        if (entering) RememberBrowsePage();
        if (visible && _pageMotion != null) ResetPageMotion();
        _playingView = visible;
        if (_updateBar?.IsOpen == true) PlaceUpdateReminder();
        _stage.Visibility = visible ? Visibility.Visible : Collapsed;
        _navigation.Visibility = _pageBackground.Visibility = visible && !animate ? Collapsed : Visibility.Visible;
        if (!visible)
        {
            _player?.ReleaseFirstFrame();
            EndFileLaunch();
            _backing.RequestedTheme = _root.RequestedTheme;
            if (SystemBackdrop is LaunchBackdrop) SetBackdrop(false);
            DismissResumeNotice();
            if (!animate || _surface?.Composited != true) _surface?.Hide();
            else _surface.Pointer.Update(null, idle: false);
            EnsureLibrary();
            RestoreBrowsePage();
            if (!animate && returning && _accessibility.AnimationsEnabled && _content.Content is FrameworkElement page)
            {
                _pageMotion = Motion(entering: true, back: true);
                BeginMotion(_pageMotion, page);
            }
        }
        RevealControls();
        TintChrome();
        UpdateLayout();
        if (animate) BeginViewSwitch(from, backdrop, highlightWidth);
        // A focused WinUI button consumes Space before the playback
        // accelerator. Never leave focus on Back or the Now playing tile.
        if (entering && !_modal && GetForegroundWindow() == _hwnd)
            _stage.Focus(FocusState.Programmatic);
    }

    private void StopPlayback() => FinishPlayback(keepQueue: false);

    private void FinishPlayback(bool keepQueue)
    {
        _timeEntry?.Hide();
        SavePosition();
        _index = -1;
        _loading = false;
        _pictureFile = _stillImage = false;
        _additionalSubs = [];
        if (!keepQueue)
        {
            _files = [];
            _queueAdded.Clear();
            _queueOrder = 0;
        }
        ShuffleRemaining();
        _player?.Stop();
        ReleaseSystemControls();
        DismissResumeNotice();
        _notice.IsOpen = false;
        Title = AppName;
        IdleTransport();
        // With a broken item, let the user retry it or choose another one.
        // Never advance blindly through an all-broken queue with repeat on.
        if (keepQueue && _playingView) Navigate(Location.Queue);
        else ShowVideo(false);
    }

    private async void Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_shutdown) return;
        args.Cancel = true;
        await ShutDownAsync();
    }

    private async Task ShutDownAsync()
    {
        if (_closing) return;
        _closing = true;
        CompositionTarget.Rendered -= OnFirstFrameRendered;
        EndFileLaunch();
        DismissResumeNotice();
        EndViewSwitch();
        _shutdownToken.Cancel();
        _pageMotion?.Stop();
        _aboutDialog?.Hide();
        _root.IsHitTestVisible = false;
        _timer.Stop();
        _frameTimer?.Stop();
        StopChromeAnimation();
        ReleaseSystemControls();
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
