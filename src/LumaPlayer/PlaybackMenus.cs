using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static readonly (double Rate, VirtualKey Key)[] Speeds =
        [(.25, VirtualKey.G), (.5, VirtualKey.H), (1, VirtualKey.J), (1.5, VirtualKey.K), (2, VirtualKey.L)];
    private int _otherFlyouts, _subtitleStyle;
    private bool _fill;

    private static MenuFlyout DynamicMenu(Action<MenuFlyout> populate)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        menu.Opening += (_, _) => { menu.Items.Clear(); populate(menu); };
        return menu;
    }

    private void TrackPopup(FlyoutBase flyout)
    {
        flyout.ShouldConstrainToRootBounds = false;
        flyout.Opened += (_, _) => { _otherFlyouts++; RevealControls(); };
        flyout.Closed += (_, _) => { _otherFlyouts = Math.Max(0, _otherFlyouts - 1); RevealControls(); };
    }

    private static MenuFlyoutItem Command(string label, Action action, string glyph, string shortcut)
    {
        var item = Menu(label, action, glyph);
        item.KeyboardAcceleratorTextOverride = shortcut;
        return item;
    }

    private static ToggleMenuFlyoutItem Option(string text, bool selected, Action action, string shortcut = "", bool rail = true)
    {
        var choice = new ToggleMenuFlyoutItem
        {
            Text = text, IsChecked = selected, Language = "zh-CN", FontFamily = MenuFont,
            KeyboardAcceleratorTextOverride = shortcut, MinHeight = 38.5, Margin = new(4, 2, 4, 2)
        };
        // Keep the native Toggle pattern for keyboard navigation and screen
        // readers. The track and speed pickers use a narrow accent rail in
        // place of the standard check column. A different theme can fall back
        // to the unmodified system template.
        if (rail) choice.Loaded += (_, _) =>
        {
            if (choice.Icon != null || VisualTreeHelper.GetChildrenCount(choice) == 0 ||
                VisualTreeHelper.GetChild(choice, 0) is not Grid root ||
                root.Children.OfType<FontIcon>().FirstOrDefault(x => x.Name == "CheckGlyph") is not { } check)
                return;
            check.Visibility = Collapsed;
            if (root.Children.OfType<TextBlock>().FirstOrDefault(x => x.Name == "KeyboardAcceleratorTextBlock") is { } keys)
                keys.Margin = new(13.3, 0, 0, 0);
            if (!selected || root.Children.OfType<Border>().Any(x => x.Name == "SelectionBar")) return;
            choice.Background = Brush(0x16AAAAAA);
            root.Children.Add(new Border
            {
                Name = "SelectionBar", Background = Accent, Width = 3, Height = 17, CornerRadius = new(1.5),
                Margin = new(-11, 0, 0, 0), HorizontalAlignment = H.Left,
                VerticalAlignment = V.Center, IsHitTestVisible = false
            });
        };
        choice.Click += (_, _) => action();
        return choice;
    }

    private MenuFlyoutSubItem SpeedMenu()
    {
        var menu = Submenu("速度", "\uEC57");
        foreach (var (rate, key) in Speeds)
            menu.Items.Add(Option(FormattableString.Invariant($"{rate:0.##} ×"), _player?.Speed == rate,
                () => _player?.SetSpeed(rate), $"Ctrl+Shift+{key}"));
        return menu;
    }

    private void RotateVideo()
    {
        _rotation = (_rotation + 90) % 360;
        ApplyVideo();
    }

    private void ToggleFill()
    {
        _fill = !_fill;
        _player?.SetZoomToFill(_fill);
    }

    private MenuFlyoutSubItem VideoMenu()
    {
        var video = Submenu("视频设置", "\uE8B2");
        video.Items.Add(Command("旋转视频", RotateVideo, "\uE7AD", "Ctrl+Shift+R"));
        var fill = Option("缩放填充", _fill, ToggleFill, "Ctrl+Shift+Z", rail: false);
        fill.MinHeight = 28;
        fill.Margin = new(0);
        video.Items.Add(fill);
        video.Items.Add(Command("视频增强功能", VideoEnhancements, "\uE9E9", "Ctrl+Shift+V"));
        return video;
    }

    private void CurrentProperties()
    {
        if (CurrentFile is not { } file) return;
        if (MpvPlayer.IsWebMedia(file)) OpenPanel(PanelKind.Info);
        else Properties(file);
    }

    private void MoreCommands(MenuFlyout menu, bool context)
    {
        var items = menu.Items;
        if (context || CurrentFile == null)
        {
            items.Add(Command("打开文件", () => Pick(), "\uE838", "Ctrl+O"));
            items.Add(Command("显示播放队列", () => Navigate(Location.Queue), "\uEA37", "Ctrl+Q"));
            if (CurrentFile == null) return;
            items.Add(new MenuFlyoutSeparator());
        }
        if (CurrentFile is not { } file || _player == null) return;
        bool video = _player.Width > 0;
        items.Add(Command("属性", CurrentProperties, "\uE946", "Ctrl+I"));
        if (video && !MpvPlayer.IsWebMedia(file))
        {
            items.Add(new MenuFlyoutSeparator());
            items.Add(Menu("使用 Clipchamp 进行编辑", EditInClipchamp, "\uE70F"));
        }
        items.Add(new MenuFlyoutSeparator());
        items.Add(Command("均衡器", Equalizer, "\uF4C3", "Ctrl+Shift+E"));
        items.Add(SpeedMenu());
        items.Add(Command("投放到设备", CastToDevice, "\uEC15", "Ctrl+K"));
        if (video) items.Add(VideoMenu());
        if (_caption.Visibility == Collapsed)
        {
            var captions = Submenu("语言和字幕", "\uED1F");
            CaptionCommands(captions.Items);
            items.Add(captions);
        }
        if (_backTen.Visibility == Collapsed)
        {
            items.Add(Command("后退 10 秒", () => Jump(-10), "\uED3C", "Ctrl+向左键"));
            items.Add(Command("快进 30 秒", () => Jump(30), "\uED3D", "Ctrl+向右键"));
        }
        if (_volumeButton.Visibility == Collapsed) items.Add(Menu("切换静音", Mute, "\uE74F"));
        if (_screen.Visibility == Collapsed) items.Add(Command("全屏", ToggleFullScreen, "\uE740", "F11"));
        if (_compact.Visibility == Collapsed) items.Add(Command("最小播放器", MiniMode, "\uEE49", "Ctrl+M"));
        if (_shuffle.Visibility == Collapsed) items.Add(Command("随机播放", Shuffle, "\uE8B1", "Ctrl+H"));
        if (_repeat.Visibility == Collapsed) items.Add(Command("重复播放", CycleRepeat, "\uE8EE", "Ctrl+T"));

        // Keep mpv-specific controls out of the normal video overflow.
        if (context)
        {
            items.Add(new MenuFlyoutSeparator());
            if (!MpvPlayer.IsWebMedia(file)) items.Add(PlaylistMenu(file));
            var extra = Submenu("播放选项", "\uE713");
            extra.Items.Add(Menu("音频输出设备", () => Toggle(PanelKind.Audio)));
            extra.Items.Add(Menu("字幕同步", () => Toggle(PanelKind.Subs)));
            extra.Items.Add(Menu("更多速度", () => Toggle(PanelKind.Speed)));
            if (video) extra.Items.Add(Menu("画面缩放", () => Toggle(PanelKind.Video)));
            extra.Items.Add(Menu("媒体信息", () => Toggle(PanelKind.Info)));
            items.Add(extra);
            items.Add(Menu("停止", StopPlayback, "\uE71A"));
        }
    }

    private void CaptionCommands(IList<MenuFlyoutItemBase> items)
    {
        if (_player is not { } p) return;
        static MenuFlyoutItem Header(string text)
        {
            var line = Menu(text, () => { });
            line.IsEnabled = false;
            line.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            return line;
        }
        items.Add(Header("字幕"));
        items.Add(Option("关", p.SubtitleTrackId == null, () => p.SetSubtitleTrack(null)));
        foreach (var track in p.Tracks.Where(t => t.Type == "sub"))
            items.Add(Option(TrackName(track), p.SubtitleTrackId == track.Id, () => p.SetSubtitleTrack(track.Id)));
        items.Add(Menu("选择字幕文件", () => Pick(true)));
        var styles = Submenu("字幕样式");
        string[] names = ["Default", "White on black", "Small caps", "Large text", "Yellow on blue"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            styles.Items.Add(Option(names[i], _subtitleStyle == i, () => p.SetSubtitleStyle(_subtitleStyle = index)));
        }
        var settings = Menu("字幕设置", SubtitleSettings);
        settings.Margin = new(0, 3.5, 0, 0);
        styles.Items.Add(settings);
        items.Add(styles);
        items.Add(new MenuFlyoutSeparator());
        items.Add(Header("音频"));
        var audio = p.Tracks.Where(t => t.Type == "audio").ToArray();
        if (audio.Length == 0) items.Add(Header("无可用音频"));
        foreach (var track in audio)
            items.Add(Option(TrackName(track), p.AudioTrackId == track.Id, () => p.SetAudioTrack(track.Id)));
    }

    private async void SubtitleSettings()
    {
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri("ms-settings:easeofaccess-closedcaptioning"))) return;
        }
        catch (Exception) { }
        if (!_closing) Notify("无法打开 Windows 字幕设置。", true);
    }

    private void ShowCaptions()
    {
        RevealControls();
        _caption.Flyout.ShowAt(_caption.Visibility == Collapsed ? _more : _caption);
    }
}
