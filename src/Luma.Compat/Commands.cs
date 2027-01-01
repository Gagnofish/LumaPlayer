using Luma.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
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
        if (_loudness <= 0)
        {
            Volume.Value = _lastAudible;
            return;
        }
        _volumeDue = Environment.TickCount64 + 250;
        _muted = !_muted;
        _mpv?.SetMuted(_muted);
        UpdateVolume();
    }

    private void UpdateVolume()
    {
        if (_loudness > 0) _lastAudible = _loudness;
        Level.Text = $"{_loudness:0}";
        var glyph = VolumeDisplay.Glyph(_loudness, _muted);
        SetTransportGlyph(Mute, glyph);
        SetTransportGlyph(MuteToggle, glyph);
        string label = _muted || _loudness <= 0 ? "取消静音" : "静音";
        MuteToggle.ToolTip = label + " (Ctrl+0)";
        AutomationProperties.SetName(MuteToggle, label);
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
        string label = _mini ? "退出最小播放器" : "最小播放器";
        Mini.ToolTip = label;
        AutomationProperties.SetName(Mini, label);
        SetTransportGlyph(Mini, _mini ? "\uEE47" : "\uEE49");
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
        SetTransportGlyph(Full, _full ? "\uE73F" : "\uE740");
        Full.ToolTip = _full ? "退出全屏" : "全屏 (F11)";
        AutomationProperties.SetName(Full, _full ? "退出全屏" : "全屏");
        Reveal();
        ArrangeChrome();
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
        if (e.Key is Key.D0 or Key.NumPad0 && Keyboard.Modifiers == ModifierKeys.Control)
        {
            MuteClick(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Pick(false);
            return;
        }
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control && _mpv?.Loaded != true)
        {
            e.Handled = true;
            Navigate("播放队列");
            return;
        }
        if (Keyboard.FocusedElement is TextBox || _index < 0) return;
        Reveal();
        if (_mpv is { Loaded: true } player)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.I: Properties(player); break;
                    case Key.L: Captions(Sub.IsVisible ? Sub : Options, e); break;
                    case Key.Left: Backward(this, e); break;
                    case Key.Right: Forward(this, e); break;
                    default: return;
                }
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                if (e.Key == Key.E) Equalizer();
                else if (e.Key == Key.R && player.Width > 0) RotateVideo();
                else if (e.Key == Key.V && player.Width > 0) VideoSettings();
                else if (e.Key == Key.Z && player.Width > 0) ToggleFill(player);
                else if (Speeds.FirstOrDefault(s => s.Key == e.Key) is { Value: > 0 } speed)
                    player.SetSpeed(speed.Value);
                else return;
                e.Handled = true;
                return;
            }
        }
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
            case Key.S or Key.A: Captions(Sub.IsVisible ? Sub : Options, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private ContextMenu? _openMenu;
    private bool _fill;
    private int _subtitleStyle;
    private static readonly string[] CaptionStyles =
        ["Default", "White on black", "Small caps", "Large text", "Yellow on blue"];
    private static readonly (Key Key, double Value)[] Speeds =
        [(Key.G, .25), (Key.H, .5), (Key.J, 1), (Key.K, 1.5), (Key.L, 2)];

    private ContextMenu NewMenu()
    {
        var menu = new ContextMenu
        {
            FontFamily = FontFamily, FontSize = 14, Language = Language,
            FontWeight = FontWeights.Normal
        };
        menu.Opened += (_, _) => _openMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (_openMenu != menu) return;
            _openMenu = null;
            if (_playing) Reveal();
        };
        return menu;
    }

    // Use MenuItem children for cascading menus. Opening a second ContextMenu
    // would dismiss the parent and lose keyboard navigation and mouse capture.
    private MenuItem Add(ItemsControl parent, string label, Action? click = null, string key = "", string icon = "")
    {
        var entry = new MenuItem
        {
            Header = label.Replace("_", "__"), InputGestureText = key,
            FontFamily = FontFamily, FontSize = 14, Language = Language
        };
        if (icon.Length > 0)
            entry.Icon = new TextBlock
            {
                FontFamily = (System.Windows.Media.FontFamily)Resources["Icons"],
                FontSize = 16, Text = icon
            };
        if (click != null) entry.Click += (_, _) => click();
        parent.Items.Add(entry);
        return entry;
    }

    private MenuItem Choice(ItemsControl parent, string label, Action? click, bool? selected = null, string key = "")
    {
        var entry = Add(parent, label, click, key);
        entry.Header = label; // Plain TextBlock in this template, no access-key escaping.
        entry.Template = (ControlTemplate)Resources["MenuChoice"];
        entry.Resources["Accent"] = Resources["Accent"];
        entry.Resources["Hover"] = Resources["Hover"];
        entry.IsCheckable = selected.HasValue;
        entry.IsChecked = selected == true;
        entry.IsEnabled = click != null;
        return entry;
    }

    private void Popup(object sender, ContextMenu menu)
    {
        if (_playing) Reveal();
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Top;
        if (sender == Sub)
        {
            menu.Placement = PlacementMode.Custom;
            menu.CustomPopupPlacementCallback = (size, target, _) =>
                [new(new Point((target.Width - size.Width) / 2, -size.Height - 4), PopupPrimaryAxis.Horizontal)];
        }
        menu.IsOpen = true;
    }

    private static string TrackName(MediaTrack t) => string.Join("  ·  ",
        new[] { t.Title.Length == 0 ? $"轨道 {t.Id}" : t.Title, t.Language, t.Codec.ToUpperInvariant(), t.External ? "外挂" : "" }
            .Where(s => s.Length > 0));

    private void Captions(object sender, RoutedEventArgs e)
    {
        if (_mpv is { Loaded: true } p) Popup(sender, SubtitleMenu(p));
    }

    private ContextMenu SubtitleMenu(MpvPlayer? p)
    {
        var menu = NewMenu();
        AddTracks(menu, p);
        return menu;
    }

    private void AddTracks(ItemsControl parent, MpvPlayer? p)
    {
        Choice(parent, "字幕", null).FontSize = 12;
        Choice(parent, "关", () => p?.SetSubtitleTrack(null), p?.SubtitleTrackId == null);
        if (p != null)
            foreach (var t in p.Tracks.Where(t => t.Type == "sub"))
                Choice(parent, TrackName(t), () => p.SetSubtitleTrack(t.Id), p.SubtitleTrackId == t.Id);
        Choice(parent, "选择字幕文件", () => Pick(true));
        var styles = Add(parent, "字幕样式");
        for (var i = 0; i < CaptionStyles.Length; ++i)
        {
            var index = i;
            Choice(styles, CaptionStyles[i], () =>
            {
                _subtitleStyle = index;
                p?.SetSubtitleStyle(index);
            }, _subtitleStyle == i);
        }
        styles.Items.Add(new Separator());
        Add(styles, "字幕设置", () =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-closedcaptioning") { UseShellExecute = true }); }
            catch (Exception) { ShowMessage("无法打开 Windows 字幕设置。"); }
        });
        Choice(parent, "音频", null).FontSize = 12;
        if (p != null && p.Tracks.Any(t => t.Type == "audio"))
        {
            foreach (var t in p.Tracks.Where(t => t.Type == "audio"))
                Choice(parent, TrackName(t), () => p.SetAudioTrack(t.Id), p.AudioTrackId == t.Id);
        }
        else Choice(parent, "无可用音频", null);
    }

    private void AdditionalOptions(MenuItem parent, MpvPlayer p)
    {
        var devices = Add(parent, "音频设备");
        Choice(devices, "系统默认设备", () => p.SetAudioDevice("auto"), p.AudioDevice == "auto");
        foreach (var device in p.AudioDevices.Where(d => d.Name != "auto"))
            Choice(devices, device.Description.Length > 0 ? device.Description : device.Name,
                () => p.SetAudioDevice(device.Name), device.Name == p.AudioDevice);
        var delay = Add(parent, "字幕延迟");
        Add(delay, "提前 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay - .1));
        Add(delay, "延后 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay + .1));
        Add(delay, $"重置延迟  ({p.SubtitleDelay:0.0} 秒)", () => p.SetSubtitleDelay(0));
        var speeds = Add(parent, "更多速度");
        foreach (double speed in new[] { .75, 1.25, 1.75, 3 })
            Choice(speeds, $"{speed:0.##} ×", () => p.SetSpeed(speed), speed == p.Speed);
        Add(parent, "停止", () => StopPlayback(), icon: "\uE71A");
        parent.Items.Add(new Separator());
    }

    private static string AudioInfo(MpvPlayer p) =>
        $"{p.AudioCodec.ToUpperInvariant()}   {p.AudioChannels}   {p.SampleRate / 1000d:0.##} kHz";

    private void Properties(MpvPlayer p) => MessageBox.Show(this,
        (p.Width == 0 ? "" : $"{p.Width} × {p.Height}   {p.VideoCodec}   {p.VideoTransfer}   硬解 {p.HardwareDecoder}\n")
        + AudioInfo(p), "属性");

    private void ToggleFill(MpvPlayer p)
    {
        _fill = !_fill;
        p.SetZoomToFill(_fill);
    }

    private void More(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        ItemsControl tools = menu;
        if (_mpv is { Loaded: true } p)
        {
            Add(menu, "属性", () => Properties(p), "Ctrl+I", "\uE946");
            menu.Items.Add(new Separator());
            Add(menu, "均衡器", Equalizer, "Ctrl+Shift+E", "\uF4C3");
            var speeds = Add(menu, "速度", icon: "\uEC57");
            foreach (var speed in Speeds)
                Choice(speeds, $"{speed.Value:0.##} ×", () => p.SetSpeed(speed.Value),
                    speed.Value == p.Speed, $"Ctrl+Shift+{speed.Key}");
            var video = Add(menu, "视频设置", icon: "\uE8B2");
            video.IsEnabled = p.Width > 0;
            Add(video, "旋转视频", RotateVideo, "Ctrl+Shift+R", "\uE7AD");
            Add(video, "缩放填充", () => ToggleFill(p), "Ctrl+Shift+Z", "\uE9A6").IsChecked = _fill;
            Add(video, "视频增强功能", VideoSettings, "Ctrl+Shift+V", "\uE790");
            if (SkipBack.Visibility != Visible)
            {
                Add(menu, "后退 10 秒", () => Seek.Value -= 10, "Ctrl+Left");
                Add(menu, "前进 30 秒", () => Seek.Value += 30, "Ctrl+Right");
            }
            if (Sub.Visibility != Visible)
                AddTracks(Add(menu, "语言和字幕", icon: "\uED1F"), p);
            menu.Items.Add(new Separator());
            var other = Add(menu, "更多选项");
            AdditionalOptions(other, p);
            tools = other;
        }
        Add(tools, "打开文件…", () => Pick(false), "Ctrl+O", "\uE8E5");
        Add(tools, "打开文件夹…", OpenFolder, icon: "\uE8B7");
        Add(tools, "打开 URL…", OpenUrl, icon: "\uE71B");
        Add(tools, "播放队列", () => Navigate("播放队列"), icon: "\uEA37");
        Add(tools, "设置", () => Navigate("设置"), icon: "\uE713");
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
