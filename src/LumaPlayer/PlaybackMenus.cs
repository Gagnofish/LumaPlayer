using Microsoft.UI.Xaml.Automation;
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
            Padding = MenuPadding, KeyboardAcceleratorTextOverride = shortcut, MinHeight = 38.5, Margin = new(4, 2, 4, 2)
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
        var menu = Submenu("速度", _player?.Speed == 1 ? "\uEC57" : "\uEC58");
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
        fill.Icon = Icon("\uE799");
        fill.MinHeight = 28;
        fill.Margin = new(0);
        video.Items.Add(fill);
        video.Items.Add(Command("视频增强功能", VideoEnhancements, "\uE9E9", "Ctrl+Shift+V"));
        return video;
    }

    private void CurrentProperties()
    {
        if (CurrentFile is not { } file) return;
        ShowMediaInfo(file, details: false);
    }

    private void MoreCommands(MenuFlyout menu, bool context)
    {
        var items = menu.Items;
        if (context || CurrentFile == null)
        {
            items.Add(Command("打开文件", () => Pick(), "\uE838", "Ctrl+O"));
            var queue = Menu("显示播放队列", () => Navigate(Location.Queue));
            queue.Icon = QueueIcon();
            queue.KeyboardAcceleratorTextOverride = "Ctrl+Q";
            items.Add(queue);
            if (CurrentFile == null) return;
            items.Add(new MenuFlyoutSeparator());
        }
        if (CurrentFile is not { } file || _player == null) return;
        bool video = _player.Width > 0;
        items.Add(Command("属性", CurrentProperties, "\uE946", "Ctrl+I"));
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
        if (_volumeButton.Visibility == Collapsed) items.Add(Command(MuteAction, Mute, VolumeDisplay.Glyph(_volume.Value, _muted), "Ctrl+0"));
        if (_screen.Visibility == Collapsed)
            items.Add(Command(_full ? "退出全屏" : "全屏", ToggleFullScreen, _fullIcon.Glyph, "F11"));
        if (_compact.Visibility == Collapsed) items.Add(Command("最小播放器", MiniMode, "\uEE49", "Ctrl+M"));
        if (_shuffle.Visibility == Collapsed)
        {
            var shuffle = Command(_random ? "关闭随机播放" : "随机播放", Shuffle, "\uE8B1", "Ctrl+H");
            shuffle.IsEnabled = _shuffle.IsEnabled;
            items.Add(shuffle);
        }
        if (_repeat.Visibility == Collapsed) items.Add(Command("重复播放", CycleRepeat, _repeatIcon.Glyph, "Ctrl+T"));

        // Keep mpv-specific controls out of the normal video overflow.
        if (context)
        {
            items.Add(new MenuFlyoutSeparator());
            if (!MpvPlayer.IsWebMedia(file)) items.Add(PlaylistMenu(file));
            items.Add(PlaybackOptions(_player, video, file));
            items.Add(Menu("停止", StopPlayback, "\uE71A"));
        }
    }

    // A plain command in a mixed menu normally reserves space for the
    // checkmark column. The caption picker has rails instead of checkmarks.
    private static T CaptionRow<T>(T row) where T : MenuFlyoutItemBase
    {
        row.Resources["MenuFlyoutItemPlaceholderThemeThickness"] = new Thickness(4, 0, 0, 0);
        return row;
    }

    private static MenuFlyoutItem GroupLabel(string text)
    {
        var line = CaptionRow(Menu(text, () => { }));
        line.IsEnabled = line.IsTabStop = line.IsHitTestVisible = false;
        line.FontSize = 12;
        if (Application.Current.Resources.TryGetValue("TextFillColorSecondaryBrush", out object brush))
            line.Resources["MenuFlyoutItemForegroundDisabled"] = brush;
        AutomationProperties.SetAccessibilityView(line, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return line;
    }

    private static void TrackItems(IList<MenuFlyoutItemBase> items, MpvPlayer p, bool audio)
    {
        string group = audio ? "音频" : "字幕";
        items.Add(GroupLabel(group));
        void Track(string name, bool selected, Action action, string? details = null)
        {
            var row = Option(name, selected, action);
            AutomationProperties.SetName(row, $"{group}: {name}");
            if (details != null)
            {
                ToolTipService.SetToolTip(row, details);
                AutomationProperties.SetHelpText(row, details);
            }
            items.Add(row);
        }
        if (!audio) Track("关", p.SubtitleTrackId == null, () => p.SetSubtitleTrack(null));
        var tracks = p.Tracks.Where(t => t.Type == (audio ? "audio" : "sub")).ToArray();
        if (audio && tracks.Length == 0)
        {
            var unavailable = Option("无可用音频", false, () => { });
            unavailable.IsEnabled = false;
            AutomationProperties.SetName(unavailable, "音频: 无可用音频");
            items.Add(unavailable);
        }
        foreach (var t in tracks)
            Track(TrackDisplay.Name(t, tracks), (audio ? p.AudioTrackId : p.SubtitleTrackId) == t.Id,
                () => { if (audio) p.SetAudioTrack(t.Id); else p.SetSubtitleTrack(t.Id); }, TrackDisplay.Details(t));
    }

    private void SubtitleItems(IList<MenuFlyoutItemBase> items, MpvPlayer p)
    {
        TrackItems(items, p, audio: false);
        var pick = CaptionRow(Menu("选择字幕文件", () => Pick(true)));
        AutomationProperties.SetName(pick, "字幕: 选择字幕文件");
        items.Add(pick);
        var styles = CaptionRow(Submenu("字幕样式"));
        AutomationProperties.SetName(styles, "字幕: 字幕样式");
        string[] names = ["Default", "White on black", "Small caps", "Large text", "Yellow on blue"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            styles.Items.Add(Option(names[i], _subtitleStyle == i, () => p.SetSubtitleStyle(_subtitleStyle = index)));
        }
        var settings = CaptionRow(Menu("字幕设置", SubtitleSettings));
        settings.Margin = new(0, 3.5, 0, 0);
        styles.Items.Add(settings);
        items.Add(styles);
    }

    private void CaptionCommands(IList<MenuFlyoutItemBase> items)
    {
        if (_player is not { } p) return;
        SubtitleItems(items, p);
        TrackItems(items, p, audio: true);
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
