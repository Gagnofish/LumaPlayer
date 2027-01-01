using Luma.Controls;
using System.ComponentModel;
using System.Windows.Media;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Luma.Core;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell : Window
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly MediaLibrary _library = new();
    private readonly PlaybackHistory _history = new();
    private readonly ReleaseCheck _updates = new(typeof(PlayerShell).Assembly.GetName().Version!);
    private readonly CancellationTokenSource _close = new();
    private static readonly string[] Subtypes = [".srt", ".ass", ".ssa", ".vtt", ".sup", ".sub", ".idx", ".smi", ".lrc"];
    private string[] _files = [], _subs = [];
    private int _index = -1;
    private MpvPlayer? _mpv;
    private bool _busy, _updating, _done, _full, _mini, _playing, _shuffle, _muted;
    private int _repeat;
    private readonly List<int> _randomOrder = [];
    private readonly Stack<int> _played = new();
    private double _loudness = 100, _lastAudible = 100;
    private Rect _bounds;
    private long _saveAt, _seekAt, _holdUntil, _hideAt, _messageUntil, _volumeDue;
    private WindowState _state;

    public PlayerShell()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        BuildNavigation();
        SetupTransportIcons();
        ApplyTheme();
        SizeChanged += (_, _) => Adapt();
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            MaxButton.Content = max ? "\uE923" : "\uE922";
            MaxButton.ToolTip = max ? "向下还原" : "最大化";
            var inset = max && !_full ? SystemParameters.WindowResizeBorderThickness : new Thickness();
            FrameRoot.Margin = inset;
        };
        SourceInitialized += (_, _) => ApplyTheme();
        _clock.Tick += (_, _) => Tick();
        Closing += OnClosing;
        Loaded += OnReady;
        HeaderPanel.SizeChanged += (_, _) => ArrangeChrome();
        Messages.SizeChanged += (_, _) => ArrangeChrome();
        Controls.SizeChanged += (_, _) => ArrangeChrome();
        Sound.CustomPopupPlacementCallback = (popup, target, _) =>
        {
            double left = (target.Width - popup.Width) / 2;
            return
            [
                new CustomPopupPlacement(new Point(left, -popup.Height - 4), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(left, target.Height + 4), PopupPrimaryAxis.Horizontal)
            ];
        };
        Sound.Closed += (_, _) => { if (_playing) Reveal(); };
        MouseMove += (_, _) =>
        {
            // Re-clipping the HWND can itself generate a move at the old point.
            if (_playing && (!_hidden || GetCursorPos(out var point) && point != _lastCursor)) Reveal();
        };
        MouseWheel += (_, e) =>
        {
            if (_mpv?.Loaded == true && (_playing || Controls.IsMouseOver))
                Volume.Value += 5 * Math.Sign(e.Delta);
        };
    }

    [DllImport("dwmapi")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private async void OnReady(object sender, RoutedEventArgs args)
    {
        Loaded -= OnReady;
        StartupLog.Mark("兼容版窗口已加载");
        Adapt();
        _clock.Start();
        if (StartupLog.Diagnostic)
        {
            Navigate("主页");
            bool checkVolume = Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_VOLUME") == "1";
            if (checkVolume || Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_MENUS") == "1")
            {
                try
                {
                    await CheckMenuRenderingAsync();
                    if (checkVolume) Close();
                }
                catch (Exception error)
                {
                    StartupLog.Report(error);
                    Application.Current.Shutdown(1);
                }
            }
            return;
        }
        var paths = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (paths.Length > 0)
        {
            // Explorer's "Open with" should go straight to the movie. Do not
            // scan another music library just to open a single unsupported file.
            SetView(true);
            Track.Text = "正在打开…";
            Accept(paths);
        }
        else
        {
            Navigate("主页");
            EnsureLibrary();
        }
        await Task.Delay(3000);
        if (!_close.IsCancellationRequested) CheckUpdates(true);
    }

    private bool _libraryStarted;
    private void EnsureLibrary()
    {
        if (_libraryStarted || StartupLog.Diagnostic || _close.IsCancellationRequested) return;
        _libraryStarted = true;
        _ = DiscoverLibrary();
    }

    private async Task DiscoverLibrary()
    {
        try
        {
            await _library.DiscoverAsync();
            _metadata = await MusicCatalog.ReadAsync(_library.Music);
            if (!_close.IsCancellationRequested && _page is "音乐库" or "视频库" or "设置") RenderPage();
        }
        catch (Exception) { StartupLog.Mark("无法索引系统媒体目录"); }
    }

    private void ClearHistory(object sender, RoutedEventArgs args)
    {
        if (MessageBox.Show(this, "清空播放记录和续播位置？本地媒体文件会保留。", "最近播放",
            MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _history.Clear();
        RenderPage();
    }

    private void ShowMessage(string value, bool hold = false)
    {
        Status.Text = value;
        Status.Visibility = value.Length > 0 ? Visible : Collapsed;
        _messageUntil = hold ? long.MaxValue : Environment.TickCount64 + 6000;
    }

    private void Open(object sender, RoutedEventArgs e) => Pick(false);
    private void Pick(bool subtitles, bool append = false)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog { Multiselect = true, Filter = subtitles
            ? $"字幕文件|{string.Join(';', Subtypes.Select(ext => "*" + ext))}" : "媒体文件|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        if (append) Append(dialog.FileNames);
        else Accept(dialog.FileNames);
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Accept(files);
    }

    private async void Accept(string[] paths, int initial = 0)
    {
        if (_busy || _close.IsCancellationRequested) return;
        _busy = true;
        try
        {
            var valid = await Task.Run(() => paths.Where(p => File.Exists(p) || MpvPlayer.IsWebMedia(p)).ToArray());
            if (_close.IsCancellationRequested) return;
            if (paths.Length > 1 && !valid.Contains(paths[initial], StringComparer.OrdinalIgnoreCase))
            {
                ShowMessage("找不到所选的媒体文件，请检查路径。");
                return;
            }
            var subs = valid.Where(p => !MpvPlayer.IsWebMedia(p) && Subtypes.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)).ToArray();
            var media = valid.Except(subs, StringComparer.OrdinalIgnoreCase).ToArray();
            if (media.Length == 0)
            {
                if (subs.Length == 0) ShowMessage("找不到媒体文件，请检查文件路径。");
                else if (_mpv?.Loaded != true) ShowMessage("请先打开媒体文件。");
                else foreach (var sub in subs) _mpv.AddSubtitle(sub);
                return;
            }
            if (_mpv == null)
            {
                if (!await MpvDistribution.VerifyAsync(_close.Token))
                {
                    if (StartupLog.Diagnostic || MessageBox.Show(this,
                        "首次播放需要 libmpv 0.42.0。是否从 mpv 官方 GitHub 下载并校验约 54 MB 的播放内核？\n\n也可以取消并将已有的 libmpv-2.dll 放在程序旁。", "安装播放内核",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    await MpvDistribution.InstallAsync(new Progress<int>(n =>
                    {
                        if (_busy && !_close.IsCancellationRequested) ShowMessage($"正在准备播放内核   {n}%", true);
                    }), _close.Token);
                }
                if (_close.IsCancellationRequested) return;
                SetupPlayer();
            }
            Save();
            _index = -1;
            _files = media;
            _subs = subs;

            _played.Clear();
            _randomOrder.Clear();
            var selected = initial < paths.Length ? Array.IndexOf(media, paths[initial]) : 0;
            Start(Math.Max(0, selected), open: true);
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested) { }
        catch (Exception ex) { ShowMessage("打开失败。"+ ex.GetBaseException().Message); }
        finally
        {
            _busy = false;
            if (!_close.IsCancellationRequested && _playing && _index < 0) SetView(false);
        }
    }

    private void SetupPlayer()
    {
        // Defer all native playback handles until the first file, including HwndHost.
        if (Video.Children.Count == 0)
        {
            var surface = new Surface { Focusable = false };
            surface.ClipChanged += (height, bottom) => _mpv?.SetSubtitleViewport(height, bottom);
            Video.Children.Add(surface);
        }
        var host = (Surface)Video.Children[0];
        if (host.Handle == 0) throw new InvalidOperationException("未能创建视频区域。");
        ArrangeChrome();
        _mpv = new MpvPlayer(host.Handle, silent: StartupLog.Diagnostic);
        if (host.Frame is { } frame) _mpv.SetSubtitleViewport(frame.Height, frame.Bottom);
        _fill = false;
        _subtitleStyle = 0;
        _mpv.SetVolume(_loudness);
        _mpv.SetMuted(_muted);
        _mpv.FileLoaded += () =>
        {
            if (_index < 0) return;
            var path = _files[_index];
            if (_libraryStarted && !MpvPlayer.IsWebMedia(path)) _library.Remember([path]);
            var resume = _history.ResumePosition(path);
            if (resume > 0)
            {
                _mpv.Seek(resume);
                ShowMessage($"已从 {Time(resume)} 继续播放");
            }
            foreach (var sub in _subs) _mpv.AddSubtitle(sub);
            _subs = [];
            _saveAt = Environment.TickCount64 + 1500;
        };
        _mpv.Error += error =>
        {
            if (_mpv.IsDisposed) _mpv = null;
            if (_index >= 0 && _mpv?.Loaded != true) StopPlayback(false);
            ShowMessage(error);
        };
        _mpv.PlaybackEnded += () =>
        {
            if (_repeat == 2) { _mpv.SetPaused(false); return; }
            if (!Advance()) { Save(); Reveal(); }
        };
    }

    private static string TitleOf(string path) => MpvPlayer.IsWebMedia(path)
        ? new Uri(path).Host : Path.GetFileNameWithoutExtension(path);

    private void Start(int index, bool open = false)
    {
        if (index < 0 || index >= _files.Length) return;
        if (_mpv == null) { Accept(_files, index); return; }
        Save();
        _index = index;
        _seekAt = _holdUntil = 0;
        Status.Visibility = Collapsed;
        Video.Visibility = Hidden;
        Song.Text = NowTitle.Text = _metadata.FirstOrDefault(s => s.Path == _files[index])?.Title ?? TitleOf(_files[index]);
        Track.Text = "正在打开…";
        CoverFor(_files[index]);
        Seek.IsEnabled = false;
        Seek.Value = 0;
        Duration.Text = "";
        Position.Text = Time(0);
        _mpv.Load(_files[index]);
        if (_index < 0 || _mpv == null) return;
        if (open || _playing) SetView(true);
        else
        {
            UpdateKeys();
            if (_page == "播放队列") RenderPage();
        }
        Reveal();
    }

    private void UpdateKeys()
    {
        var active = _index >= 0;
        Now.Visibility = active ? Visible : Collapsed;
        Play.IsEnabled = active || _files.Length > 0;
        Shuffle.IsEnabled = _files.Length > 0;
        Prev.IsEnabled = active && (_shuffle ? _played.Count > 0 : _index > 0 || _repeat == 1);
        Next.IsEnabled = active && (_shuffle ? _randomOrder.Count > 0 || _played.Count == 0 && _files.Length > 1 || _repeat == 1
                                            : _index + 1 < _files.Length || _repeat == 1);
        if (active) PlayRing.SetResourceReference(BackgroundProperty, "Ring");
        else PlayRing.Background = new SolidColorBrush(Color.FromArgb(82, 160, 160, 160));
        Full.IsEnabled = Mini.IsEnabled = active;
        Adapt();
    }

    private void SetView(bool playing)
    {
        _playing = playing;
        Browser.Visibility = playing ? Collapsed : Visible;
        Stage.Visibility = playing ? Visible : Hidden;
        Video.Visibility = playing && _mpv is { Width: > 0, Height: > 0 } ? Visible : Hidden;
        HeaderPanel.Height = playing ? 30 : 36;
        HeaderPanel.Background = playing ? (Brush)Resources["Player"] : Brushes.Transparent;
        Controls.SetResourceReference(BackgroundProperty, playing ? "Player" : "Rest");
        PlayDisc.SetResourceReference(BackgroundProperty, playing ? "Disc" : "Rest");
        Back.IsEnabled = playing || _page != "主页";
        ApplyTheme();
        UpdateKeys();
        if (!playing)
        {
            EnsureLibrary();
            RenderPage();
        }
        Reveal();
        Enter(playing ? Lower : Page, back: !playing);
        Keyboard.ClearFocus();
    }

    private void StopPlayback(bool stop = true)
    {
        Save();
        if (_full) ToggleFull();
        if (_mini) ToggleMini();
        _index = -1;
        _files = _subs = [];
        _randomOrder.Clear();
        _played.Clear();
        if (stop) _mpv?.Stop();
        if (_paused == false) SetPlayIcon(true);
        Position.Text = Time(0);
        Duration.Text = "";
        Seek.Value = 0;
        Seek.IsEnabled = false;
        SetView(false);
    }

    private void Save()
    {
        if (!StartupLog.Diagnostic && _index >= 0 && _mpv is { Loaded: true } p)
            _history.Record(_files[_index], p.Ended ? p.Duration : p.Position, p.Duration);
        _saveAt = Environment.TickCount64 + 10000;
    }

    private void ShowNow(object sender, RoutedEventArgs e)
    {
        if (_index >= 0) SetView(true);
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        if (_full) ToggleFull();
        else if (_mini) ToggleMini();
        else if (_playing) { Save(); SetView(false); }
        else if (_playlist != null) Navigate("播放列表", back: true);
        else Navigate("主页", back: true);
    }

    private static string Time(double seconds) =>
        $"{(long)seconds/3600}:{(long)seconds/60%60:00}:{(long)seconds%60:00}";

    private readonly Geometry _playShape = Geometry.Parse(FluentPaths.Play);
    private readonly Geometry _pauseShape = Geometry.Parse(FluentPaths.Pause);
    private bool _paused;

    private readonly Geometry _shuffleOff = Geometry.Parse(FluentPaths.ShuffleOff);
    private Geometry? _shuffleOn;

    private void SetupTransportIcons()
    {
        static System.Windows.Shapes.Path Symbol(string source)
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(source), Stretch = Stretch.Uniform,
                Width = 14, Height = 14, UseLayoutRounding = false
            };
            path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Ink");
            return path;
        }
        ShuffleIcon.Data = _shuffleOff;
        _shuffleOn = IconGeometry("\uE8B1");
        SetTransportGlyph(Repeat, "\uF5E7");
        Prev.Content = Symbol(FluentPaths.Previous);
        Next.Content = Symbol(FluentPaths.Next);
        SkipBack.Content = Symbol(FluentPaths.Back10);
        SkipForward.Content = Symbol(FluentPaths.Forward30);
        SetTransportGlyph(Sub, "\uED1F");
        SetTransportGlyph(Full, "\uE740");
        SetTransportGlyph(Mini, "\uEE49");
        SetTransportGlyph(Options, "\uE712");
        UpdateVolume();
        SetPlayIcon(true);
    }

    // Center the visible ink, independent of the ascent and side bearings
    // of the selected Windows icon font and the glyph's individual shape.
    private void SetTransportGlyph(Button button, string glyph)
    {
        if (button.Content is System.Windows.Shapes.Path existing && glyph == existing.Tag as string) return;
        var icon = CenteredGlyph(glyph);
        if (icon is System.Windows.Shapes.Path path)
            path.SetBinding(System.Windows.Shapes.Shape.FillProperty,
                new System.Windows.Data.Binding("Foreground") { Source = button });
        button.Content = icon;
    }

    private Geometry IconGeometry(string glyph)
    {
        if (glyph == "\uEA37")
            return Geometry.Parse("M0 1L5.4 4L0 7Z M6 3.5H16V4.5H6Z M0 8H16V9.2H0Z M0 12.6H16V13.8H0Z");
        var typeface = new Typeface((FontFamily)Resources["Icons"], FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, 16, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip).BuildGeometry(new Point());
    }

    private FrameworkElement CenteredGlyph(string glyph)
    {
        var ink = IconGeometry(glyph);
        if (ink.Bounds.IsEmpty)
            return new TextBlock { Text = glyph, FontFamily = (FontFamily)Resources["Icons"], Tag = glyph };
        var shape = new System.Windows.Shapes.Path
        {
            Data = ink, Width = ink.Bounds.Width, Height = ink.Bounds.Height, Stretch = Stretch.Fill, Tag = glyph,
            UseLayoutRounding = false, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        shape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Ink");
        return shape;
    }

    private void SetPlayIcon(bool paused)
    {
        if (paused == _paused) return;
        _paused = paused;
        PlayIcon.Data = paused ? _playShape : _pauseShape;
        PlayIcon.Width = paused ? 18 : 19;
        PlayIcon.RenderTransform = new TranslateTransform(paused ? 1 : 0, 0);
        Play.ToolTip = paused ? "播放 (空格)" : "暂停 (空格)";
        if (IsLoaded) Fade(PlayIcon, 0, 1, 83);
    }

    private void Tick()
    {
        var now = Environment.TickCount64;
        if (_library.Theme == "System" && now >= _themeAt)
        {
            _themeAt = now + 2000;
            if (SystemLight() != _systemLight) ApplyTheme();
        }
        if (now >= _messageUntil) Status.Visibility = Collapsed;
        _mpv?.Poll();
        if (_index < 0 || _mpv is not { Loaded: true } p) return;
        if (now >= _saveAt && !p.Paused) Save();
        bool video = p.Width > 0 && p.Height > 0;
        Video.Visibility = video && _playing ? Visible : Hidden;
        Seek.IsEnabled = p.Duration > 0;
        if (!video) Track.Text = AudioInfo(p);
        if (_seekAt > 0 && now >= _seekAt)
        {
            _seekAt = 0;
            p.Seek(Seek.Value);
        }
        _updating = true;
        try
        {
            if (now > _holdUntil && !Seek.IsMouseCaptureWithin)
            {
                Seek.Maximum = Math.Max(1, p.Duration);
                Seek.Value = p.Position;
                Position.Text = Time(p.Position);
            }
            Duration.Text = Time(p.Duration);
            // Mute and volume are acknowledged separately by mpv.
            var volume = Math.Clamp(p.Volume, 0, 100);
            if (now >= _volumeDue && !Volume.IsMouseCaptureWithin &&
                (Math.Abs(_loudness - volume) > .001 || _muted != p.Muted))
            {
                Volume.Value = volume;
                _loudness = Volume.Value;
                _muted = p.Muted;
                UpdateVolume();
            }
            SetPlayIcon(p.Paused || p.Ended);
        }
        finally { _updating = false; }
        if (!_playing) return;
        if (!video || p.Paused || p.Ended || _busy || _openMenu?.IsOpen == true ||
            Controls.IsMouseOver || HeaderPanel.IsMouseOver || Messages.IsMouseOver || Sound.IsOpen || _adjustments?.IsOpen == true ||
            Controls.IsMouseCaptureWithin)
        {
            Reveal();
            return;
        }
        // Include the native video and non-client caption areas, which can
        // receive pointer input without sending WPF MouseMove events.
        if (GetCursorPos(out var point))
        {
            bool moved = point != _lastCursor;
            _lastCursor = point;
            var local = FrameRoot.PointFromScreen(new Point(point.X, point.Y));
            if (new Rect(FrameRoot.RenderSize).Contains(local) &&
                (moved || !_hidden && !_full && local.Y < HeaderPanel.ActualHeight))
            {
                Reveal();
                return;
            }
        }
        if (now >= _hideAt) HideChrome();
    }

    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !Seek.IsEnabled || _mpv?.Loaded != true) return;
        _seekAt = Environment.TickCount64 + 90;
        _holdUntil = _seekAt + 480;
        Position.Text = Time(e.NewValue);
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        _volumeDue = Environment.TickCount64 + 250;
        _loudness = e.NewValue;
        if (_muted) _mpv?.SetMuted(false);
        _muted = false;
        _mpv?.SetVolume(_loudness);
        UpdateVolume();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_done) return;
        e.Cancel = true;
        if (_close.IsCancellationRequested) return;
        _close.Cancel();
        if (_adjustments != null) _adjustments.IsOpen = false;
        _thumbnails.Cancel();
        _clock.Stop();
        IsEnabled = false;
        Save();
        await Task.Yield();
        if (_mpv != null) await _mpv.DisposeAsync();
        _done = true;
        Close();
    }
}
