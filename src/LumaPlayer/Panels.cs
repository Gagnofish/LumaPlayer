namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private enum PanelKind { None, Audio, Subs, Speed, Info, Keys, Equalizer, Video }
    private readonly Grid _panel = new() { Padding = new(16, 12, 16, 16), Visibility = Collapsed };
    private readonly StackPanel _options = new() { Spacing = 5 };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _panelTitle = Text("", 19, true);
    private PanelKind _selected;
    private object? _panelState;

    private void Toggle(PanelKind kind) => OpenPanel(kind == _selected ? PanelKind.None : kind);

    private void OpenPanel(PanelKind kind)
    {
        if (kind == PanelKind.None && _selected == PanelKind.None) return;
        if (_panel.Children.Count == 0)
        {
            _panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
            _panel.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            var head = _panel.Place(Columns(0, -1));
            head.Margin = new(0, 0, 0, 10);
            head.Place(_panelTitle);
            head.Place(Tool("\uE711", "收起  Esc", () => OpenPanel(PanelKind.None)), 1);
            _scroll.Content = _options;
            _panel.Place(_scroll, row: 1);
        }
        if (_mini && kind != PanelKind.None) MiniMode();
        if (_player == null && kind is not (PanelKind.None or PanelKind.Info or PanelKind.Keys)) return;
        _selected = kind;
        _back.IsEnabled = _playingView || _trail.Count > 0 || kind != PanelKind.None;
        _panelState = null;
        _panel.Visibility = kind == PanelKind.None ? Collapsed : Visibility.Visible;
        if (kind != PanelKind.None && _accessibility.AnimationsEnabled)
        {
            _panel.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(167) };
            _panel.Opacity = 1;
        }
        else if (kind == PanelKind.None) _panel.Opacity = 0;
        else _panel.Opacity = 1;
        _panelTitle.Text = kind switch
        {
            PanelKind.Equalizer => "均衡器", PanelKind.Video => "视频设置",
            PanelKind.Audio => "音频", PanelKind.Subs => "字幕", PanelKind.Speed => "播放速度",
            PanelKind.Keys => "快捷键",
            PanelKind.Info => CurrentFile != null ? "媒体信息" : "关于", _ => ""
        };
        RevealControls();
        RefreshPanel();
        if (_scroll.IsLoaded) _scroll.ChangeView(null, 0, null);
    }

    private void RefreshPanel()
    {
        if (_selected == PanelKind.None) return;
        // Keep focus and scroll position while playback advances.
        var p = _player;
        object state = _selected switch
        {
            PanelKind.Audio => (p!.Tracks, p.AudioTrackId, p.AudioDevice, p.AudioDevices),
            PanelKind.Subs => (p!.Tracks, p.SubtitleTrackId, p.SubtitleDelay, p.Loaded),
            PanelKind.Speed => p!.Speed,
            PanelKind.Info when CurrentFile != null =>
                (CurrentFile, p!.Width, p.Height, p.VideoCodec, p.VideoTransfer, p.HardwareDecoder, AudioDetails(), p.Duration),
            _ => _selected
        };
        if (state.Equals(_panelState)) return;
        _panelState = state;
        _options.Children.Clear();
        switch (_selected)
        {
            case PanelKind.Audio: AudioPanel(p!); break;
            case PanelKind.Subs: SubtitlePanel(p!); break;
            case PanelKind.Speed:
                foreach (double speed in new double[] { .5, .75, 1, 1.25, 1.5, 1.75, 2, 3 })
                    Choice(speed == 1 ? "1×    正常" : $"{speed:0.##}×",
                        Math.Abs(p!.Speed - speed) < .001, () => p.SetSpeed(speed));
                break;
            case PanelKind.Equalizer: EqualizerPanel(); break;
            case PanelKind.Video: VideoPanel(); break;
            case PanelKind.Info: InfoPanel(); break;
            case PanelKind.Keys:
                Shortcut("打开文件", "Ctrl + O");
                Shortcut("返回", "Ctrl + B");
                Shortcut("播放或暂停", "空格");
                Shortcut("后退或前进 10 秒", "←  /  →");
                Shortcut("调节音量", "↑  /  ↓");
                Shortcut("静音", "M");
                Shortcut("播放队列", "Ctrl + L");
                Shortcut("音轨和输出设备", "A");
                Shortcut("字幕", "S");
                Shortcut("切换全屏", "F11 / F");
                Shortcut("收起面板或退出全屏", "Esc");
                break;
        }
    }

    private void AudioPanel(MpvPlayer p)
    {
        Heading("音轨");
        var tracks = p.Tracks.Where(t => t.Type == "audio").ToArray();
        if (tracks.Length == 0) Detail("没有可用的音轨");
        foreach (var track in tracks)
            Choice(TrackName(track), p.AudioTrackId == track.Id, () => p.SetAudioTrack(track.Id));
        Heading("输出设备");
        Choice("系统默认设备", p.AudioDevice == "auto", () => p.SetAudioDevice("auto"));
        foreach (var device in p.AudioDevices.Where(d => d.Name != "auto"))
            Choice(device.Description.Length > 0 ? device.Description : device.Name,
                p.AudioDevice == device.Name, () => p.SetAudioDevice(device.Name));
    }

    private void SubtitlePanel(MpvPlayer p)
    {
        var add = ButtonOf(Row(8, Icon("\uE710", 15), Text("添加字幕文件")), "添加字幕文件",
            () => Pick(true), 165, 38);
        add.IsEnabled = p.Loaded;
        add.Background = Brush(0x17FFFFFF);
        _options.Children.Add(add);
        Heading("字幕轨道");
        Choice("关闭字幕", p.SubtitleTrackId == null, () => p.SetSubtitleTrack(null));
        foreach (var t in p.Tracks.Where(t => t.Type == "sub"))
            Choice(TrackName(t), p.SubtitleTrackId == t.Id, () => p.SetSubtitleTrack(t.Id));
        Heading("字幕同步");
        var delay = Row(4, Tool("\uE738", "提前 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay - .1)),
            Text($"{p.SubtitleDelay:+0.0;-0.0;0.0} 秒", 14, true),
            Tool("\uE710", "延后 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay + .1)),
            ButtonOf(Text("重置", 13), "重置延迟", () => p.SetSubtitleDelay(0), 54));
        _options.Children.Add(delay);
        Detail("正值表示字幕延后显示。");
    }

    private string AudioDetails()
    {
        var p = _player!;
        var channels = p.AudioChannels switch { "stereo" => "立体声", "mono" => "单声道", _ => p.AudioChannels };
        return Join(p.AudioCodec.ToUpperInvariant(), channels,
            p.SampleRate > 0 ? $"{p.SampleRate / 1000.0:0.##} kHz" : "");
    }

    private void InfoPanel()
    {
        if (CurrentFile != null && _player is { } p)
        {
            Heading("文件");
            Detail(MpvPlayer.IsWebMedia(CurrentFile) ? new Uri(CurrentFile).GetLeftPart(UriPartial.Path) : CurrentFile);
            Detail(Join(Extension(CurrentFile), Clock(p.Duration)));
            if (p.Width > 0)
            {
                Heading("视频");
                Detail(Join($"{p.Width} × {p.Height}", p.VideoCodec.ToUpperInvariant()));
                if (p.VideoTransfer.Length > 0)
                    Detail(Join("片源", p.IsHdr ? "HDR" : "", p.VideoTransfer.ToUpperInvariant()));
                Detail(p.HardwareDecoder switch
                {
                    "" => "解码方式待检测", "no" => "软件解码", _ => $"硬件解码  {p.HardwareDecoder}"
                });
            }
            if (p.AudioCodec.Length > 0)
            {
                Heading("音频");
                Detail(AudioDetails());
            }
        }
        if (CurrentFile != null && _playingView) return;
        UpdateSection();
        Detail("WinUI 3   ·   x64   ·   libmpv + FFmpeg");
        Detail("推荐内核为 libmpv 0.42.0（LGPLv3）。许可与源码见 docs/libmpv.md。");
        Detail("最近播放记录只保存在本机。可在播放队列中移除最近播放记录。");
    }

    private static string TrackName(MediaTrack t) =>
        Join(t.Title.Length > 0 ? t.Title : $"轨道 {t.Id}", t.Language,
            t.Codec.ToUpperInvariant(), t.External ? "外挂" : "");

    private static string Join(params string[] parts) =>
        string.Join("   ·   ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));

    private void Heading(string text)
    {
        var title = Text(text, 14, true);
        title.Margin = new(0, 12, 0, 4);
        _options.Children.Add(title);
    }

    private void Detail(string text)
    {
        var line = Text(text, 13, opacity: .78);
        line.TextWrapping = TextWrapping.Wrap;
        line.IsTextSelectionEnabled = true;
        _options.Children.Add(line);
    }

    private void Shortcut(string title, string keys)
    {
        var line = Columns(0, -1);
        line.Padding = new(2, 7, 6, 7);
        line.Place(Text(title, 13));
        line.Place(Text(keys, 13, true), 1);
        _options.Children.Add(line);
    }

    private void Choice(string label, bool selected, Action click)
    {
        var line = Columns(0, 24);
        line.Padding = new(10, 6, 6, 6);
        var title = Text(label, 14, selected);
        title.MaxLines = 2;
        title.TextWrapping = TextWrapping.Wrap;
        line.Place(title);
        if (selected) line.Place(Icon("\uE73E", 14), 1);
        var button = ButtonOf(line, label, click, double.NaN, double.NaN);
        button.MinHeight = 40;
        button.HorizontalAlignment = button.HorizontalContentAlignment = H.Stretch;
        if (selected) button.Background = Brush(0x30FF8533);
        _options.Children.Add(button);
    }

    private readonly int[] _bands = new int[MpvPlayer.EqualizerBands.Count];
    private int _rotation, _zoom = 100, _brightness, _contrast, _saturation;

    private void Adjuster(string label, int minimum, int maximum, int value, int step, Action<int> changed)
    {
        var row = Columns(58, 0, 40);
        row.Place(Text(label, 13));
        var slider = row.Place(new Slider { Minimum = minimum, Maximum = maximum, Value = value,
            StepFrequency = step, IsThumbToolTipEnabled = false }, 1);
        Label(slider, label);
        var readout = row.Place(Text(value.ToString(), 12), 2);
        readout.HorizontalAlignment = H.Right;
        slider.ValueChanged += (_, _) =>
        {
            int newValue = (int)Math.Round(slider.Value);
            readout.Text = newValue.ToString();
            changed(newValue);
        };
        _options.Children.Add(row);
    }

    private void EqualizerPanel()
    {
        var legend = Columns(0, -1);
        legend.Place(Text("频率 (Hz)", 13));
        legend.Place(Text("增益 (dB)", 13), 1);
        _options.Children.Add(legend);
        for (var i = 0; i < _bands.Length; i++)
        {
            var band = i;
            Adjuster(MpvPlayer.EqualizerBands[i].ToString(), -12, 12, _bands[i], 1, value =>
            {
                _bands[band] = value;
                _player?.SetEqualizer(_bands);
            });
        }
        _options.Children.Add(CommandButton("重置", () =>
        {
            Array.Clear(_bands);
            _player?.SetEqualizer(_bands);
            _panelState = null;
            RefreshPanel();
        }));
    }

    private void ApplyVideo() => _player?.SetVideo(_rotation, _zoom / 100d, _brightness, _contrast, _saturation);

    private void VideoPanel()
    {
        void Rotate(int step)
        {
            _rotation = (_rotation + step + 360) % 360;
            ApplyVideo();
            _panelState = null;
            RefreshPanel();
        }
        Heading($"旋转    {_rotation}°");
        _options.Children.Add(Row(6, CommandButton("向左旋转", () => Rotate(-90)),
            CommandButton("向右旋转", () => Rotate(90))));
        Heading("画面");
        Adjuster("缩放 %", 25, 400, _zoom, 5, value => { _zoom = value; ApplyVideo(); });
        Adjuster("亮度", -100, 100, _brightness, 1, value => { _brightness = value; ApplyVideo(); });
        Adjuster("对比度", -100, 100, _contrast, 1, value => { _contrast = value; ApplyVideo(); });
        Adjuster("饱和度", -100, 100, _saturation, 1, value => { _saturation = value; ApplyVideo(); });
        _options.Children.Add(CommandButton("重置", () =>
        {
            _zoom = 100;
            _brightness = _contrast = _saturation = 0;
            Rotate(-_rotation);
        }));
    }
}
