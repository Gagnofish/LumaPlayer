using Luma.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell
{
    private void Previous(object s, RoutedEventArgs e)
    {
        if (_shuffle)
        {
            if (_played.TryPop(out var previous)) { _randomOrder.Add(_index); Start(previous); }
        }
        else Start(_index > 0 ? _index - 1 : _repeat == 1 ? _files.Length - 1 : -1);
    }

    private void ShuffleClick(object s, RoutedEventArgs e)
    {
        _shuffle = !_shuffle;
        _played.Clear();
        _randomOrder.Clear();
        OffSlash.Visibility = _shuffle ? Collapsed : Visible;
        Shuffle.SetResourceReference(ForegroundProperty, _shuffle ? "Accent" : "Ink");
        UpdateKeys();
    }

    private void RepeatClick(object s, RoutedEventArgs e)
    {
        _repeat = (_repeat + 1) % 3;
        Repeat.Content = _repeat switch { 0 => "\uF5E7", 1 => "\uE8EE", _ => "\uE8ED" };
        Repeat.ToolTip = _repeat switch { 0 => "循环播放已关闭", 1 => "全部循环", _ => "单曲循环" };
        Repeat.SetResourceReference(ForegroundProperty, _repeat > 0 ? "Accent" : "Ink");
        UpdateKeys();
    }

    private bool Advance()
    {
        int index = _index + 1;
        if (_shuffle)
        {
            if (_randomOrder.Count == 0)
            {
                if (_played.Count > 0 && _repeat != 1) return false;
                _randomOrder.AddRange(Enumerable.Range(0, _files.Length).Where(i => i != _index).Shuffle());
            }
            if (_randomOrder.Count == 0) { if (_repeat != 1) return false; index = _index; }
            else
            {
                _played.Push(_index);
                index = _randomOrder[^1];
                _randomOrder.RemoveAt(_randomOrder.Count - 1);
            }
        }
        if (index >= _files.Length)
        {
            if (_repeat != 1) return false;
            index = 0;
        }
        Start(index);
        return true;
    }

    private void Following(object s, RoutedEventArgs e) => Advance();
    private void Backward(object s, RoutedEventArgs e) => Seek.Value -= 10;
    private void Forward(object s, RoutedEventArgs e) => Seek.Value += 30;
    private void PlayClick(object s, RoutedEventArgs e)
    {
        if (_index < 0 && _files.Length > 0) Accept(_files);
        else _mpv?.TogglePause();
        Reveal();
    }

    private void VolumeClick(object s, RoutedEventArgs e) => Sound.IsOpen = !Sound.IsOpen;
    private void MuteClick(object s, RoutedEventArgs e)
    {
        _muted = !_muted;
        _mpv?.SetMuted(_muted);
        UpdateVolume();
    }

    private void UpdateVolume()
    {
        Level.Text = $"{_loudness:0}";
        Mute.Content = MuteToggle.Content = _muted || _loudness == 0 ? "\uE74F" :
            _loudness < 33 ? "\uE993" : _loudness < 66 ? "\uE994" : "\uE767";
    }

    private void FullClick(object s, RoutedEventArgs e) => ToggleFull();
    private void MiniClick(object s, RoutedEventArgs e) => ToggleMini();

    private void ToggleMini()
    {
        if (_index < 0) return;
        if (_full) ToggleFull();
        if (!_playing) SetView(true);
        if (!_mini) { _state = WindowState; _bounds = RestoreBounds; }
        _mini = !_mini;
        Topmost = _mini;
        WindowState = WindowState.Normal;
        MinWidth = _mini ? 320 : 490;
        MinHeight = _mini ? 180 : 380;
        var work = SystemParameters.WorkArea;
        var dest = _mini ? new Rect(work.Right - 436, work.Bottom - 292, 416, 272) : _bounds;
        if (!dest.IsEmpty) { Width = dest.Width; Height = dest.Height; Left = dest.Left; Top = dest.Top; }
        if (!_mini) WindowState = _state;
        Mini.ToolTip = _mini ? "退出迷你播放器" : "迷你播放器";
        Mini.Content = _mini ? "\uEE49" : "\uEE47";
        Adapt();
        Reveal();
    }

    private void ToggleFull()
    {
        if (_index < 0) return;
        if (_mini) ToggleMini();
        if (!_playing) SetView(true);
        if (!_full) _state = WindowState;
        _full = !_full;
        WindowState = WindowState.Normal;
        WindowStyle = _full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = _full ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = _full ? WindowState.Maximized : _state;
        Full.Content = _full ? "\uE73F" : "\uE740";
        Full.ToolTip = _full ? "退出全屏" : "全屏 (F11)";
        Reveal();
    }

    private void StageClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ToggleFull();
        else Reveal();
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (Back.IsEnabled || _full || _mini))
        {
            GoBack(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Pick(false);
            return;
        }
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Navigate("播放队列");
            return;
        }
        if (Keyboard.FocusedElement is TextBox || _index < 0) return;
        Reveal();
        switch (e.Key)
        {
            case Key.Space or Key.MediaPlayPause: _mpv?.TogglePause(); break;
            case Key.MediaPreviousTrack: Previous(this, e); break;
            case Key.MediaNextTrack: Advance(); break;
            case Key.MediaStop: StopPlayback(); break;
            case Key.Left: Seek.Value -= 10; break;
            case Key.Right: Seek.Value += 10; break;
            case Key.Up: Volume.Value += 5; break;
            case Key.Down: Volume.Value -= 5; break;
            case Key.F11 or Key.F: ToggleFull(); break;
            case Key.M: MuteClick(this, e); break;
            case Key.S: Captions(Options, e); break;
            case Key.A: Audio(Options, e); break;
            default: return;
        }
        e.Handled = true;
    }

    // Context menus open in a separate window. Always supply the UI typeface,
    // including for menus opened from a symbol button or a keyboard shortcut.
    private ContextMenu NewMenu() => new()
    {
        FontFamily = FontFamily, FontSize = 14, Language = Language,
        FontWeight = FontWeights.Normal
    };

    private static void Add(ContextMenu menu, string label, Action click, bool selected = false)
    {
        var entry = new MenuItem
        {
            Header = label.Replace("_", "__"), IsChecked = selected,
            FontFamily = menu.FontFamily, FontSize = menu.FontSize, Language = menu.Language
        };
        entry.Click += (_, _) => click();
        menu.Items.Add(entry);
    }

    private static void Popup(object sender, ContextMenu menu)
    {
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private static string TrackName(MediaTrack t) => string.Join("  ·  ",
        new[] { t.Title.Length == 0 ? $"轨道 {t.Id}" : t.Title, t.Language, t.Codec.ToUpperInvariant(), t.External ? "外挂" : "" }
            .Where(s => s.Length > 0));

    private void Audio(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        var menu = NewMenu();
        foreach (var t in p.Tracks.Where(t => t.Type == "audio"))
            Add(menu, TrackName(t), () => p.SetAudioTrack(t.Id), t.Id == p.AudioTrackId);
        menu.Items.Add(new Separator());
        Add(menu, "系统默认设备", () => p.SetAudioDevice("auto"), p.AudioDevice == "auto");
        foreach (var device in p.AudioDevices.Where(d => d.Name != "auto"))
            Add(menu, device.Description, () => p.SetAudioDevice(device.Name), device.Name == p.AudioDevice);
        Popup(sender, menu);
    }

    private void Captions(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        Popup(sender, SubtitleMenu(p));
    }

    private ContextMenu SubtitleMenu(MpvPlayer? p)
    {
        var menu = NewMenu();
        Add(menu, "添加字幕文件…", () => Pick(true));
        Add(menu, "关闭字幕", () => p?.SetSubtitleTrack(null), p?.SubtitleTrackId == null);
        if (p != null)
            foreach (var t in p.Tracks.Where(t => t.Type == "sub"))
                Add(menu, TrackName(t), () => p.SetSubtitleTrack(t.Id), p.SubtitleTrackId == t.Id);
        menu.Items.Add(new Separator());
        Add(menu, "提前 0.1 秒", () => p?.SetSubtitleDelay(p.SubtitleDelay - .1));
        Add(menu, "延后 0.1 秒", () => p?.SetSubtitleDelay(p.SubtitleDelay + .1));
        Add(menu, $"重置延迟  ({p?.SubtitleDelay ?? 0:0.0} 秒)", () => p?.SetSubtitleDelay(0));
        return menu;
    }

    private void ChooseSpeed(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        var menu = NewMenu();
        foreach (double v in new[]{ .5, .75, 1, 1.25, 1.5, 1.75, 2, 3 })
            Add(menu, $"{v:0.##}×", () => p.SetSpeed(v), v == p.Speed);
        Popup(sender, menu);
    }

    private static string AudioInfo(MpvPlayer p) =>
        $"{p.AudioCodec.ToUpperInvariant()}   {p.AudioChannels}   {p.SampleRate / 1000d:0.##} kHz";

    private void More(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        Add(menu, "打开文件…", () => Pick(false));
        Add(menu, "打开 URL…", OpenUrl);
        Add(menu, "播放队列", () => Navigate("播放队列"));
        if (_mpv is { Loaded: true } p)
        {
            menu.Items.Add(new Separator());
            Add(menu, "播放速度", () => ChooseSpeed(sender, e));
            Add(menu, "音轨和音频设备", () => Audio(sender, e));
            Add(menu, "字幕", () => Captions(sender, e));
            Add(menu, "均衡器", Equalizer);
            if (p.Width > 0) Add(menu, "视频设置", VideoSettings);
            Add(menu, "属性", () => MessageBox.Show(this,
                (p.Width == 0 ? "" : $"{p.Width} × {p.Height}   {p.VideoCodec}   {p.VideoTransfer}   硬解 {p.HardwareDecoder}\n")
                + AudioInfo(p), "媒体信息"));
            Add(menu, "停止", () => StopPlayback());
        }
        menu.Items.Add(new Separator());
        Add(menu, "设置", () => Navigate("设置"));
        Popup(sender, menu);
    }

    private void ShowLicenses()
    {
        var assembly = typeof(PlayerShell).Assembly;
        var text = new System.Text.StringBuilder();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Notices.")).Order())
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            text.AppendLine(name[8..]).AppendLine().AppendLine(reader.ReadToEnd()).AppendLine();
        }
        new Window
        {
            Title = "第三方许可", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 680, Height = 420, Content = new TextBox
            {
                IsReadOnly = true, Text = text.ToString(), Padding = new Thickness(18),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap
            }
        }.ShowDialog();
    }

    private bool _checking;
    private async void CheckUpdates(bool automatic)
    {
        if (_checking || StartupLog.Diagnostic) return;
        _checking = true;
        if (!automatic) ShowMessage("正在检查更新…");
        var result = await _updates.CheckAsync(automatic, _close.Token);
        _checking = false;
        if (_close.IsCancellationRequested) return;
        if (result.Status == ReleaseStatus.Available && (!automatic || _updates.Automatic))
        {
            NewVersion.Content = $"查看新版 {result.Version}";
            NewVersion.Visibility = Visible;
            if (!automatic) ShowMessage("有新版本可用。");
        }
        else if (!automatic)
            ShowMessage(result.Status switch
            {
                ReleaseStatus.Current => "已是最新版本。",
                ReleaseStatus.Unpublished => "目前还没有公开的正式版。",
                _ => "暂时无法检查更新。"
            });
    }

    private void ViewRelease(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(ReleaseCheck.ReleasePage.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { ShowMessage($"请打开 {ReleaseCheck.ReleasePage}"); }
    }
}
