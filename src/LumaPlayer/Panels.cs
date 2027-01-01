namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private enum PanelKind { None, Info, Keys }
    private readonly Grid _panel = new() { Padding = new(16, 12, 16, 16), Visibility = Collapsed };
    private readonly StackPanel _options = new() { Spacing = 5 };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _panelTitle = Text("", 19, true);
    private PanelKind _selected;
    private PanelKind? _panelState;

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
            PanelKind.Keys => "快捷键",
            PanelKind.Info => "版本与更新", _ => ""
        };
        RevealControls();
        RefreshPanel();
        if (_scroll.IsLoaded) _scroll.ChangeView(null, 0, null);
    }

    private void RefreshPanel()
    {
        if (_selected == PanelKind.None) return;
        if (_panelState is PanelKind current && current == _selected) return;
        _panelState = _selected;
        _options.Children.Clear();
        switch (_selected)
        {
            case PanelKind.Info: InfoPanel(); break;
            case PanelKind.Keys:
                Shortcut("打开文件", "Ctrl + O");
                Shortcut("返回", "Alt + ←");
                Shortcut("播放或暂停", "空格");
                Shortcut("后退或前进 10 秒", "←  /  →");
                Shortcut("调节音量", "↑  /  ↓");
                Shortcut("静音", "M");
                Shortcut("主页", "Ctrl + Shift + F");
                Shortcut("音乐库", "Ctrl + R");
                Shortcut("视频库", "Ctrl + D");
                Shortcut("播放队列", "Ctrl + Q");
                Shortcut("播放列表", "Ctrl + Y");
                Shortcut("设置", "Ctrl + G");
                Shortcut("语言和字幕", "Ctrl + L");
                Shortcut("均衡器", "Ctrl + Shift + E");
                Shortcut("视频增强功能", "Ctrl + Shift + V");
                Shortcut("旋转视频", "Ctrl + Shift + R");
                Shortcut("缩放填充", "Ctrl + Shift + Z");
                Shortcut("最小播放器", "Ctrl + M");
                Shortcut("音轨和输出设备", "A");
                Shortcut("字幕和字幕同步", "S");
                Shortcut("切换全屏", "F11 / F");
                Shortcut("收起面板或退出全屏", "Esc");
                break;
        }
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
        UpdateSection();
        Detail("WinUI 3   ·   x64   ·   libmpv + FFmpeg");
        Detail("推荐内核为 libmpv 0.42.0（LGPLv3）。许可与源码见 docs/libmpv.md。");
        Detail("最近播放记录只保存在本机。可在播放队列中移除最近播放记录。");
    }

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
}
