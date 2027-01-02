using Microsoft.UI.Xaml.Media.Animation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private enum PanelKind { None, Info, Keys }
    private readonly Grid _panel = new() { Padding = new(16, 12, 16, 16), Visibility = Collapsed };
    private readonly StackPanel _options = new() { Spacing = 5 };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _panelTitle = WrappedText("", 19, true);
    private PanelKind _selected;
    private PanelKind? _panelState;
    private Storyboard? _panelMotion;

    private void Toggle(PanelKind kind) => OpenPanel(kind == _selected ? PanelKind.None : kind);

    private void OpenPanel(PanelKind kind)
    {
        bool opening = kind != PanelKind.None;
        if (opening && (_closing || _modal || _playingView)) return;
        if (!opening && _selected == PanelKind.None)
        {
            // ShowVideo can arrive while the settings pane is fading out.
            // Release its Auto column before the first video layout.
            if (_playingView && _panelMotion != null) FadePanel(false);
            return;
        }
        if (_panel.Children.Count == 0)
        {
            _panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
            _panel.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            var head = _panel.Place(Columns(0, -1));
            head.Margin = new(0, 0, 0, 10);
            head.Place(_panelTitle);
            head.Place(Tool("\uE711", Pick("Close  Esc", "收起  Esc"), () => OpenPanel(PanelKind.None)), 1);
            _scroll.Content = _options;
            _panel.Place(_scroll, row: 1);
        }
        if (_mini && opening) MiniMode();
        _selected = kind;
        _back.IsEnabled = _playingView || _trail.Count > 0 || opening;
        _panelState = null;
        if (opening)
        {
            _panelTitle.Text = kind == PanelKind.Keys
                ? Pick("Keyboard shortcuts", "快捷键")
                : Pick("Version and updates", "版本与更新");
            RefreshPanel();
        }
        // Leave the title and scroll position intact throughout the exit fade.
        FadePanel(opening);
        if (opening && _scroll.IsLoaded) _scroll.ChangeView(null, 0, null, true);
        RevealControls();
    }

    private void FadePanel(bool show)
    {
        // Capture the current opacity before stopping a reversed animation.
        double from = _panel.Visibility == Collapsed ? 0 : _panel.Opacity;
        double to = show ? 1 : 0;
        var previous = _panelMotion;
        _panelMotion = null;
        previous?.Stop();
        _panel.IsHitTestVisible = show;
        _panel.Opacity = to;
        if (show) _panel.Visibility = Visibility.Visible;
        if (from != to && !_closing && !_modal && !_playingView && _main.IsLoaded &&
            _accessibility.AnimationsEnabled)
        {
            var fade = new DoubleAnimation
            {
                From = from, To = to, FillBehavior = FillBehavior.Stop,
                Duration = TimeSpan.FromMilliseconds(167 * Math.Abs(to - from)),
                EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            Storyboard.SetTarget(fade, _panel);
            Storyboard.SetTargetProperty(fade, "Opacity");
            var motion = _panelMotion = new Storyboard { Children = { fade } };
            motion.Completed += (_, _) =>
            {
                if (_panelMotion != motion || _closing) return;
                _panelMotion = null;
                if (!show) _panel.Visibility = Collapsed;
            };
            try { motion.Begin(); return; }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (UnauthorizedAccessException) { }
            _panelMotion = null;
        }
        if (!show) _panel.Visibility = Collapsed;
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
                Shortcut(Pick("Open file", "打开文件"), "Ctrl + O");
                Shortcut(Pick("Back", "返回"), "Alt + ←");
                Shortcut(Pick("Play or pause", "播放或暂停"), Pick("Space", "空格"));
                Shortcut(Pick("Skip back or forward 10 seconds", "后退或前进 10 秒"), "←  /  →");
                Shortcut(TimeTitle, "G");
                Shortcut(Pick("Previous or next frame", "上一帧或下一帧"), ",  /  .");
                Shortcut(Pick("Set A, set B, clear repeat", "设置起点、终点、取消循环"), "L");
                Shortcut(Pick("Adjust volume", "调节音量"), "↑  /  ↓");
                Shortcut(Pick("Mute", "静音"), "M");
                Shortcut(Pick("Home", "主页"), "Ctrl + Shift + F");
                Shortcut(Pick("Music library", "音乐库"), "Ctrl + R");
                Shortcut(Pick("Video library", "视频库"), "Ctrl + D");
                Shortcut(Pick("Play queue", "播放队列"), "Ctrl + Q");
                Shortcut(Pick("Playlists", "播放列表"), "Ctrl + Y");
                Shortcut(Pick("Settings", "设置"), "Ctrl + G");
                Shortcut(Pick("Languages and captions", "语言和字幕"), "Ctrl + L");
                Shortcut(Pick("Equalizer", "均衡器"), "Ctrl + Shift + E");
                Shortcut(Pick("Video enhancements", "视频增强功能"), "Ctrl + Shift + V");
                Shortcut(Pick("Rotate video", "旋转视频"), "Ctrl + Shift + R");
                Shortcut(Pick("Zoom to fill", "缩放填充"), "Ctrl + Shift + Z");
                Shortcut(Pick("Mini player", "最小播放器"), "Ctrl + M");
                Shortcut(Pick("Audio tracks and output device", "音轨和输出设备"), "A");
                Shortcut(Pick("Subtitles and subtitle sync", "字幕和字幕同步"), "S");
                Shortcut(Pick("Show or hide subtitles", "显示或隐藏字幕"), "V");
                Shortcut(Pick("Toggle full screen", "切换全屏"), "F11 / F");
                Shortcut(Pick("Close panel or exit full screen", "收起面板或退出全屏"), "Esc");
                break;
        }
    }

    private string AudioDetails()
    {
        var p = _player!;
        var channels = p.AudioChannels switch { "stereo" => Pick("Stereo", "立体声"), "mono" => Pick("Mono", "单声道"), _ => p.AudioChannels };
        return Join(p.AudioCodec.ToUpperInvariant(), channels,
            p.SampleRate > 0 ? $"{p.SampleRate / 1000.0:0.##} kHz" : "");
    }

    private void InfoPanel()
    {
        UpdateSection();
        Detail("WinUI 3   ·   x64   ·   libmpv + FFmpeg");
        Detail(Pick("See docs/libmpv.md for the official mpv build's LGPL license and source code.", "官方 LGPL 内核的许可与源码见 docs/libmpv.md。"));
        Detail(Pick("Recently played history stays on this device. You can remove entries from Play queue > Recently played.", "最近播放记录只保存在本机。可在播放队列中移除最近播放记录。"));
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
        var line = WrappedText(text, 13, opacity: .78);
        line.IsTextSelectionEnabled = true;
        _options.Children.Add(line);
    }

    private void Shortcut(string title, string keys)
    {
        var line = Columns(0, -1);
        line.Padding = new(2, 7, 6, 7);
        line.Place(WrappedText(title, 13)).Margin = new(0, 0, 12, 0);
        line.Place(Text(keys, 13, true), 1);
        _options.Children.Add(line);
    }
}
