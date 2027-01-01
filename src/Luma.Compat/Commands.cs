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
        ShuffleIcon.Data = _shuffle ? _shuffleOn : _shuffleOff;
        Shuffle.SetResourceReference(ForegroundProperty, _shuffle ? "Accent" : "Ink");
        UpdateKeys();
    }

    private void RepeatClick(object s, RoutedEventArgs e)
    {
        _repeat = (_repeat + 1) % 3;
        SetTransportGlyph(Repeat, _repeat switch { 0 => "\uF5E7", 1 => "\uE8EE", _ => "\uE8ED" });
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
        if (e.Key == Key.Escape && (_adjustments?.IsOpen == true || Sound.IsOpen))
        {
            if (_adjustments != null) _adjustments.IsOpen = false;
            Sound.IsOpen = false;
            e.Handled = true;
            return;
        }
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
        const ModifierKeys ctrlShift = ModifierKeys.Control | ModifierKeys.Shift;
        Action? command = (Keyboard.Modifiers, e.Key) switch
        {
            (ctrlShift, Key.F) => () => Navigate("主页"),
            (ModifierKeys.Control, Key.R) => () => Navigate("音乐库"),
            (ModifierKeys.Control, Key.D) => () => Navigate("视频库"),
            (ModifierKeys.Control, Key.Y) => () => Navigate("播放列表"),
            (ModifierKeys.Control, Key.G) => () => Navigate("设置"),
            (ctrlShift, Key.O) => () => OpenFolder(),
            (ctrlShift, Key.I) => () => Pick(false, append: true),
            (ctrlShift, Key.D) => () => OpenFolder(append: true),
            (ctrlShift, Key.U) => () => OpenUrl(append: true),
            (ModifierKeys.Control, Key.O) => () => Pick(false),
            (ModifierKeys.Control, Key.U) => () => OpenUrl(),
            (ModifierKeys.Control, Key.L) when _mpv?.Loaded != true => () => Navigate("播放队列"),
            (ModifierKeys.Control, Key.Q) => () => Navigate("播放队列"),
            _ => null
        };
        if (command != null)
        {
            e.Handled = true;
            command();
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
                    case Key.I: CurrentProperties(player); break;
                    case Key.K: CastToDevice(); break;
                    case Key.M: ToggleMini(); break;
                    case Key.H: ShuffleClick(this, e); break;
                    case Key.T: RepeatClick(this, e); break;
                    case Key.B: Previous(this, e); break;
                    case Key.F: Advance(); break;
                    case Key.P: PlayClick(this, e); break;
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
        if (Keyboard.Modifiers != ModifierKeys.None) return;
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
            case Key.S or Key.A when _mpv is { Loaded: true } current:
                var menu = NewMenu();
                if (e.Key == Key.A)
                {
                    AddAudio(menu, current);
                    menu.Items.Add(new Separator());
                    AudioDevices(Add(menu, "音频输出设备"), current);
                    if (current.CanAdjustAudio) Add(menu, "音画同步", () => SyncTiming(current, true));
                }
                else
                {
                    AddSubtitles(menu, current);
                    Add(menu, "字幕同步", () => SyncTiming(current, false));
                }
                Popup(Sub.IsVisible ? Sub : Options, menu);
                break;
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
        menu.Resources["Ink"] = Resources["Ink"];
        menu.Opened += (_, _) =>
        {
            _openMenu = menu;
            if (_playing) Reveal();
        };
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
        if (icon.Length > 0) entry.Icon = CenteredGlyph(icon);
        if (key.Length > 0) AutomationProperties.SetAcceleratorKey(entry, key);
        AutomationProperties.SetName(entry, label);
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
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (size, target, _) =>
        {
            double x = (target.Width - size.Width) / (sender == Sub ? 2 : 1);
            return [new(new Point(x, -size.Height - 4), PopupPrimaryAxis.Horizontal),
                    new(new Point(x, target.Height + 4), PopupPrimaryAxis.Horizontal)];
        };
        menu.IsOpen = true;
    }

    private void AddTrack(ItemsControl parent, MediaTrack track, bool selected, Action click)
    {
        string name = TrackDisplay.Name(track, _mpv?.Tracks ?? [track]);
        var option = Choice(parent, name, click, selected);
        option.ToolTip = TrackDisplay.Details(track);
        AutomationProperties.SetHelpText(option, TrackDisplay.Details(track));
        AutomationProperties.SetName(option, (track.Type == "audio" ? "音频: " : "字幕: ") + name);
    }

    private void TrackHeader(ItemsControl parent, string title)
    {
        var header = Add(parent, title);
        header.Template = (ControlTemplate)Resources["MenuHeading"];
        header.IsEnabled = header.Focusable = false;
    }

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
        AddSubtitles(parent, p);
        AddAudio(parent, p);
    }

    private void AddSubtitles(ItemsControl parent, MpvPlayer? p)
    {
        TrackHeader(parent, "字幕");
        var off = Choice(parent, "关", () => p?.SetSubtitleTrack(null), p?.SubtitleTrackId == null);
        AutomationProperties.SetName(off, "字幕: 关");
        if (p != null)
            foreach (var t in p.Tracks.Where(t => t.Type == "sub"))
                AddTrack(parent, t, p.SubtitleTrackId == t.Id, () => p.SetSubtitleTrack(t.Id));
        AutomationProperties.SetName(Add(parent, "选择字幕文件", () => Pick(true)), "字幕: 选择字幕文件");
        var styles = Add(parent, "字幕样式");
        AutomationProperties.SetName(styles, "字幕: 字幕样式");
        for (var i = 0; i < CaptionStyles.Length; ++i)
        {
            var index = i;
            Choice(styles, CaptionStyles[i], () =>
            {
                _subtitleStyle = index;
                p?.SetSubtitleStyle(index);
            }, _subtitleStyle == i);
        }
        Add(styles, "字幕设置", () =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-closedcaptioning") { UseShellExecute = true }); }
            catch (Exception) { ShowMessage("无法打开 Windows 字幕设置。"); }
        });
    }

    private void AddAudio(ItemsControl parent, MpvPlayer? p)
    {
        TrackHeader(parent, "音频");
        if (p != null && p.Tracks.Any(t => t.Type == "audio"))
        {
            foreach (var t in p.Tracks.Where(t => t.Type == "audio"))
                AddTrack(parent, t, p.AudioTrackId == t.Id, () => p.SetAudioTrack(t.Id));
        }
        else AutomationProperties.SetName(Choice(parent, "无可用音频", null), "音频: 无可用音频");
    }

    private void AudioDevices(ItemsControl devices, MpvPlayer p)
    {
        Choice(devices, "系统默认设备", () => p.SetAudioDevice("auto"), p.AudioDevice == "auto");
        foreach (var device in p.AudioDevices.Where(d => d.Name != "auto"))
        {
            string name = device.Description.Length > 0 ? device.Description : device.Name;
            Choice(devices, name, () => p.SetAudioDevice(device.Name), device.Name == p.AudioDevice).ToolTip = name;
        }
    }

    private void AdditionalOptions(MenuItem parent, MpvPlayer p)
    {
        AudioDevices(Add(parent, "音频输出设备", icon: "\uE767"), p);
        if (p.CanAdjustAudio) Add(parent, "音画同步", () => SyncTiming(p, true), icon: "\uE917");
        Add(parent, "字幕同步", () => SyncTiming(p, false), icon: "\uED1F");
        if (p.Chapters.Count > 0)
        {
            var chapters = Add(parent, "章节", icon: "\uE8FD");
            foreach (var chapter in p.Chapters)
                Choice(chapters, chapter.Title, () => p.GoToChapter(chapter),
                    chapter.Index == p.Chapter, Time(chapter.Start)).ToolTip = chapter.Title;
        }
        var speeds = Add(parent, "更多速度", icon: "\uEC58");
        foreach (double speed in new[] { .75, 1.25, 1.75, 3 })
            Choice(speeds, FormattableString.Invariant($"{speed:0.##} ×"), () => p.SetSpeed(speed), speed == p.Speed);
        if (p.Width > 0) Add(parent, "画面缩放", Zoom, icon: "\uE71E");
        Add(parent, "媒体信息", () => MediaInfo(p), icon: "\uE946");
    }

    private static string AudioInfo(MpvPlayer p) =>
        $"{p.AudioCodec.ToUpperInvariant()}   {p.AudioChannels}   {p.SampleRate / 1000d:0.##} kHz";

    private void CurrentProperties(MpvPlayer p) => MediaInfo(p, details: false);

    private void CastToDevice()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings-connectabledevices:devicediscovery") { UseShellExecute = true });
        }
        catch (Exception) { ShowMessage("无法打开系统投放面板。请按 Win + K 选择无线显示器。"); }
    }

    private void ToggleFill(MpvPlayer p)
    {
        _fill = !_fill;
        p.SetZoomToFill(_fill);
    }

    private void More(object sender, RoutedEventArgs e) => Popup(sender, PlaybackMenu(context: false));

    private void StageMenu(object sender, ContextMenuEventArgs e)
    {
        if (!_playing) return;
        e.Handled = true;
        var menu = PlaybackMenu(context: true);
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = e.CursorLeft < 0 ? PlacementMode.Center : PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private ContextMenu PlaybackMenu(bool context)
    {
        var menu = NewMenu();
        if (context || _index < 0 || _mpv?.Loaded != true)
        {
            Add(menu, "打开文件", () => Pick(false), "Ctrl+O", "\uE838");
            Add(menu, "显示播放队列", () => Navigate("播放队列"), "Ctrl+Q", "\uEA37");
            if (_index < 0 || _mpv?.Loaded != true) return menu;
            menu.Items.Add(new Separator());
        }
        if (_index < 0 || _mpv is not { Loaded: true } p) return menu;
        var file = _files[_index];
        Add(menu, "属性", () => CurrentProperties(p), "Ctrl+I", "\uE946");
        menu.Items.Add(new Separator());
        Add(menu, "均衡器", Equalizer, "Ctrl+Shift+E", "\uF4C3");
        var speeds = Add(menu, "速度", icon: p.Speed == 1 ? "\uEC57" : "\uEC58");
        foreach (var speed in Speeds)
            Choice(speeds, FormattableString.Invariant($"{speed.Value:0.##} ×"), () => p.SetSpeed(speed.Value),
                speed.Value == p.Speed, $"Ctrl+Shift+{speed.Key}");
        Add(menu, "投放到设备", CastToDevice, "Ctrl+K", "\uEC15");
        if (p.Width > 0)
        {
            var video = Add(menu, "视频设置", icon: "\uE8B2");
            Add(video, "旋转视频", RotateVideo, "Ctrl+Shift+R", "\uE7AD");
            var fill = Add(video, "缩放填充", () => ToggleFill(p), "Ctrl+Shift+Z");
            fill.IsCheckable = true;
            fill.IsChecked = _fill;
            Add(video, "视频增强功能", VideoSettings, "Ctrl+Shift+V", "\uE9E9");
        }
        if (Sub.Visibility != Visible) AddTracks(Add(menu, "语言和字幕", icon: "\uED1F"), p);
        if (SkipBack.Visibility != Visible)
        {
            Add(menu, "后退 10 秒", () => Seek.Value -= 10, "Ctrl+向左键", "\uED3C");
            Add(menu, "快进 30 秒", () => Seek.Value += 30, "Ctrl+向右键", "\uED3D");
        }
        if (Mute.Visibility != Visible)
            Add(menu, _muted || _loudness <= 0 ? "取消静音" : "静音", () => MuteClick(this, new()), "Ctrl+0",
                VolumeDisplay.Glyph(_loudness, _muted));
        if (Full.Visibility != Visible) Add(menu, "全屏", ToggleFull, "F11", "\uE740");
        if (Mini.Visibility != Visible) Add(menu, "最小播放器", ToggleMini, "Ctrl+M", "\uEE49");
        if (Shuffle.Visibility != Visible) Add(menu, _shuffle ? "关闭随机播放" : "随机播放", () => ShuffleClick(this, new()), "Ctrl+H", "\uE8B1");
        if (Repeat.Visibility != Visible) Add(menu, "重复播放", () => RepeatClick(this, new()), "Ctrl+T", "\uE8EE");
        if (context)
        {
            menu.Items.Add(new Separator());
            if (!MpvPlayer.IsWebMedia(file)) PlaylistTargets(menu, [file], offerQueue: true);
            AdditionalOptions(Add(menu, "播放选项", icon: "\uEF58"), p);
            Add(menu, "停止", () => StopPlayback(), icon: "\uE71A");
        }
        return menu;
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
