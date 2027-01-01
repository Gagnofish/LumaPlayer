using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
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
    private readonly PlaybackHistory _history = new();
    private readonly ReleaseCheck _updates = new(typeof(PlayerShell).Assembly.GetName().Version!);
    private readonly CancellationTokenSource _close = new();
    private static readonly string[] Subtypes = [".srt", ".ass", ".ssa", ".vtt", ".sup", ".sub", ".idx", ".smi", ".lrc"];
    private string[] _files = [], _subs = [];
    private int _index = -1;
    private MpvPlayer? _mpv;
    private bool _busy, _updating, _done, _full;
    private long _saveAt, _seekAt, _holdUntil, _hideAt, _messageUntil;
    private WindowState _state;

    public PlayerShell()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        SourceInitialized += (_, _) =>
        {
            int useDark = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref useDark, sizeof(int));
        };
        _clock.Tick += (_, _) => Tick();
        Closing += OnClosing;
        Loaded += OnReady;
        MouseMove += (_, _) => { if (_full) Reveal(); };
        MouseWheel += (_, e) =>
        {
            if (_mpv?.Loaded == true && !Rows.IsMouseOver)
                Volume.Value += 5 * Math.Sign(e.Delta);
        };
    }

    [DllImport("dwmapi")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private async void OnReady(object sender, RoutedEventArgs args)
    {
        Loaded -= OnReady;
        StartupLog.Mark("兼容版窗口已加载");
        HistoryRows();
        _clock.Start();
        if (StartupLog.Diagnostic) return;
        var paths = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (paths.Length > 0) Accept(paths);
        await Task.Delay(3000);
        if (!_close.IsCancellationRequested) CheckUpdates(true);
    }

    private void HistoryRows()
    {
        Rows.Children.Clear();
        Recent.Visibility = _history.Entries.Count == 0 ? Collapsed : Visible;
        foreach (var entry in _history.Entries)
        {
            var remove = new Button { Content = "×", ToolTip = "移除记录" };
            remove.Click += (_, _) => { _history.Remove(entry.Path); HistoryRows(); };
            var name = new TextBlock { Text = Path.GetFileName(entry.Path), TextTrimming = TextTrimming.CharacterEllipsis };
            var time = new TextBlock { Text = $"{Time(entry.Position)}  /  {Time(entry.Duration)}", Opacity = .68, FontSize = 12 };
            var play = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = entry.Path,
                Content = new StackPanel { Children = { name, time } }
            };
            play.Click += (_, _) => Accept([entry.Path]);
            DockPanel.SetDock(remove, Dock.Right);
            Rows.Children.Add(new DockPanel { Children = { remove, play } });
        }
    }

    private void ClearHistory(object sender, RoutedEventArgs args)
    {
        if (MessageBox.Show(this, "清空播放记录和续播位置？本地媒体文件会保留。", "最近播放",
            MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _history.Clear();
        HistoryRows();
    }

    private void ShowMessage(string value, bool hold = false)
    {
        Status.Text = value;
        Status.Visibility = value.Length > 0 ? Visible : Collapsed;
        _messageUntil = hold ? long.MaxValue : Environment.TickCount64 + 6000;
    }

    private void Open(object sender, RoutedEventArgs e) => Pick(false);
    private void Pick(bool subtitles)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog { Multiselect = true, Filter = subtitles
            ? $"字幕文件|{string.Join(';', Subtypes.Select(ext => "*" + ext))}" : "媒体文件|*.*" };
        if (dialog.ShowDialog(this) == true) Accept(dialog.FileNames);
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Accept(files);
    }

    private async void Accept(string[] paths)
    {
        if (_busy || _close.IsCancellationRequested) return;
        _busy = true;
        try
        {
            var valid = paths.Where(File.Exists).ToArray();
            var subs = valid.Where(p => Subtypes.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)).ToArray();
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
            Start(0);
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested) { }
        catch (Exception ex) { ShowMessage("打开失败。"+ ex.GetBaseException().Message); }
        finally { _busy = false; }
    }

    private void SetupPlayer()
    {
        // Defer all native playback handles until the first file, including HwndHost.
        if (Video.Children.Count == 0) Video.Children.Add(new Surface { Focusable = false });
        var host = (Surface)Video.Children[0];
        if (host.Handle == 0) throw new InvalidOperationException("未能创建视频区域。");
        _mpv = new MpvPlayer(host.Handle);
        _mpv.FileLoaded += () =>
        {
            if (_index < 0) return;
            var resume = _history.ResumePosition(_files[_index]);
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
            if (_index >= 0 && _mpv?.Loaded != true) Home();
            ShowMessage(error);
        };
        _mpv.PlaybackEnded += () =>
        {
            if (_index + 1 < _files.Length) Start(_index + 1);
            else { Save(); Reveal(); }
        };
    }

    private void Start(int index)
    {
        if (index < 0 || index >= _files.Length || _mpv == null) return;
        Save();
        _index = index;
        _seekAt = _holdUntil = 0;
        Welcome.Visibility = Recent.Visibility = Status.Visibility = Collapsed;
        Video.Visibility = Hidden;
        AudioArt.Visibility = Controls.Visibility = Back.Visibility = Visible;
        Song.Text = Caption.Text = Path.GetFileName(_files[index]);
        Track.Text = "正在打开…";
        Prev.IsEnabled = index > 0;
        Next.IsEnabled = index + 1 < _files.Length;
        _mpv.Load(_files[index]);
        Reveal();
    }

    private void Save()
    {
        if (_index >= 0 && _mpv is { Loaded: true } p)
            _history.Record(_files[_index], p.Ended ? p.Duration : p.Position, p.Duration);
        _saveAt = Environment.TickCount64 + 10000;
    }

    private void GoHome(object sender, RoutedEventArgs e) => Home();
    private void Home()
    {
        Save();
        if (_full) ToggleFull();
        _index = -1;
        _files = _subs = [];
        _mpv?.Stop();
        Video.Visibility = Hidden;
        AudioArt.Visibility = Controls.Visibility = Status.Visibility = Back.Visibility = Collapsed;
        Welcome.Visibility = Visible;
        Caption.Text = "Luma 播放器";
        HistoryRows();
    }

    private static string Time(double seconds) => seconds >= 3600
        ? $"{(long)seconds/3600}:{(long)seconds/60%60:00}:{(long)seconds%60:00}"
        : $"{(long)seconds/60:00}:{(long)seconds%60:00}";

    private void Tick()
    {
        var now = Environment.TickCount64;
        if (now >= _messageUntil) Status.Visibility = Collapsed;
        _mpv?.Poll();
        if (_index < 0 || _mpv is not { Loaded: true } p) return;
        if (now >= _saveAt && !p.Paused) Save();
        bool video = p.Width > 0 && p.Height > 0;
        Video.Visibility = video ? Visible : Hidden;
        if (!video) Track.Text = AudioInfo(p);
        if (_seekAt > 0 && now >= _seekAt)
        {
            _seekAt = 0;
            p.Seek(Seek.Value);
        }
        _updating = true;
        try
        {
            if (now > _holdUntil)
            {
                Seek.Maximum = Math.Max(1, p.Duration);
                Seek.Value = p.Position;
                Position.Text = Time(p.Position);
            }
            Duration.Text = Time(p.Duration);
            Volume.Value = p.Volume;
            Mute.Content = p.Muted ? "\uE74F" : "\uE767";
            Play.Content = p.Ended ? "\uEF3B" : p.Paused ? "\uE768" : "\uE769";
            Speed.Content = $"{p.Speed:0.##}×";
        }
        finally { _updating = false; }
        if (_full && video && !p.Paused && now >= _hideAt && !Controls.IsMouseOver && !HeaderPanel.IsMouseOver)
            HeaderPanel.Visibility = Controls.Visibility = Collapsed;
    }

    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || _mpv?.Loaded != true) return;
        _seekAt = Environment.TickCount64 + 90;
        _holdUntil = _seekAt + 480;
        Position.Text = Time(e.NewValue);
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || _mpv?.Loaded != true) return;
        if (_mpv.Muted) _mpv.SetMuted(false);
        _mpv.SetVolume(e.NewValue);
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_done) return;
        e.Cancel = true;
        if (_close.IsCancellationRequested) return;
        _close.Cancel();
        _clock.Stop();
        IsEnabled = false;
        Save();
        await Task.Yield();
        if (_mpv != null) await _mpv.DisposeAsync();
        _done = true;
        Close();
    }
}
