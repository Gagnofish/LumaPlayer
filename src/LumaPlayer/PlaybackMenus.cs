using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static readonly (double Rate, VirtualKey? Key)[] Speeds =
        [(.25, VirtualKey.G), (.5, VirtualKey.H), (.75, null), (1, VirtualKey.J), (1.25, null),
         (1.5, VirtualKey.K), (1.75, null), (2, VirtualKey.L), (3, null)];
    private int _otherFlyouts, _subtitleStyle;
    private bool _fill;

    private MenuFlyout DynamicMenu(Action<MenuFlyout> populate)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false, AreOpenCloseAnimationsEnabled = false };
        menu.Opening += (sender, _) =>
        {
            if (sender is not MenuFlyout current) return;
            current.Items.Clear();
            populate(current);
            PreparePanel(current.Items);
        };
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
            Text = text, IsChecked = selected, Language = UiText.LanguageTag, FontFamily = MenuFont,
            Padding = MenuPadding, KeyboardAcceleratorTextOverride = shortcut, MinHeight = 38.5, Margin = new(4, 2, 4, 2)
        };
        // Keep the native Toggle pattern for keyboard navigation and screen
        // readers. The track and speed pickers use a narrow accent rail in
        // place of the standard check column. A different theme can fall back
        // to the unmodified system template.
        // Size the rail before the popup measures the rows. Hiding the
        // check column at Loaded makes a wide submenu jump by 28 DIP.
        if (rail) choice.Loading += (_, _) =>
        {
            choice.ApplyTemplate();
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
        var menu = Submenu(Pick("Speed", "速度"), _player?.Speed == 1 ? "\uEC57" : "\uEC58");
        foreach (var (rate, key) in Speeds)
            menu.Items.Add(Option(FormattableString.Invariant($"{rate:0.##} ×"), _player?.Speed == rate,
                () => _player?.SetSpeed(rate), key == null ? "" : $"Ctrl+Shift+{key}"));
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
        var video = _stillImage ? Submenu(Pick("Image settings", "图片设置"), "\uE8B9") :
            Submenu(Pick("Video settings", "视频设置"), "\uE8B2");
        var rotate = _stillImage ? Pick("Rotate image", "旋转图片") : Pick("Rotate video", "旋转视频");
        video.Items.Add(Command(rotate, RotateVideo, "\uE7AD", "Ctrl+Shift+R"));
        video.Items.Add(Menu(Pick("Zoom", "画面缩放"), VideoZoom, "\uE71E"));
        var fill = Option(Pick("Zoom to fill", "缩放填充"), _fill, ToggleFill, "Ctrl+Shift+Z", rail: false);
        fill.Icon = Icon("\uE799");
        fill.MinHeight = 28;
        fill.Margin = new(0);
        video.Items.Add(fill);
        video.Items.Add(Command(EnhancementsTitle, VideoEnhancements, "\uE9E9", "Ctrl+Shift+V"));
        return video;
    }

    private void CurrentProperties()
    {
        if (CurrentFile is not { } file) return;
        ShowMediaInfo(file);
    }

    private void MoreCommands(MenuFlyout menu, bool context)
    {
        var items = menu.Items;
        if (context || CurrentFile == null || _stillImage)
        {
            items.Add(Command(Pick("Open file", "打开文件"), () => PickFiles(), "\uE838", "Ctrl+O"));
            var queue = Menu(Pick("Show play queue", "显示播放队列"), () => Navigate(Location.Queue));
            queue.Icon = QueueIcon();
            queue.KeyboardAcceleratorTextOverride = "Ctrl+Q";
            items.Add(queue);
            if (CurrentFile == null) return;
            items.Add(new MenuFlyoutSeparator());
        }
        if (CurrentFile is not { } file || _player == null) return;
        bool video = _player.Width > 0;
        items.Add(Command(Pick("Properties", "属性"), CurrentProperties, "\uE946", "Ctrl+I"));
        items.Add(new MenuFlyoutSeparator());
        if (!_stillImage)
        {
            items.Add(Command(Pick("Equalizer", "均衡器"), Equalizer, "\uF4C3", "Ctrl+Shift+E"));
            items.Add(SpeedMenu());
        }
        items.Add(Command(Pick("Cast to device", "投放到设备"), CastToDevice, "\uEC15", "Ctrl+K"));
        if (video) items.Add(VideoMenu());
        if (!_stillImage && _caption.Visibility == Collapsed)
        {
            var captions = Submenu(Pick("Languages and captions", "语言和字幕"), "\uED1F");
            CaptionCommands(captions.Items);
            items.Add(captions);
        }
        if (!_stillImage && _player.CanSeek && _backTen.Visibility == Collapsed)
        {
            items.Add(Command(Pick("Skip back 10 seconds", "后退 10 秒"), () => Jump(-10), "\uED3C", Pick("Ctrl+Left", "Ctrl+向左键")));
            items.Add(Command(Pick("Skip forward 30 seconds", "快进 30 秒"), () => Jump(30), "\uED3D", Pick("Ctrl+Right", "Ctrl+向右键")));
        }
        if (!_stillImage && _volumeButton.Visibility == Collapsed)
            items.Add(Command(MuteAction, Mute, VolumeDisplay.Glyph(_volume.Value, _muted), "Ctrl+0"));
        if (_screen.Visibility == Collapsed)
            items.Add(Command(_full ? Pick("Exit full screen", "退出全屏") : Pick("Full screen", "全屏"), ToggleFullScreen, _fullIcon.Glyph, "F11"));
        if (_compact.Visibility == Collapsed) items.Add(Command(Pick("Mini player", "最小播放器"), MiniMode, "\uEE49", "Ctrl+M"));
        if (_shuffle.Visibility == Collapsed && (!_stillImage || _files.Length > 1))
        {
            var shuffle = Command(_random ? Pick("Turn shuffle off", "关闭随机播放") : Pick("Shuffle", "随机播放"), Shuffle, "\uE8B1", "Ctrl+H");
            shuffle.IsEnabled = _shuffle.IsEnabled;
            items.Add(shuffle);
        }
        // With a mark set this button would also clear A–B. The seek menu
        // already owns that command, including in compact mode.
        if (_repeat.Visibility == Collapsed && (!_stillImage || _files.Length > 1) && _player.Segment.A == null)
            items.Add(Command(Pick("Repeat", "重复播放"), CycleRepeat, _repeatIcon.Glyph, "Ctrl+T"));

        // Keep each command in one place, also when the track picker moves
        // into this menu on narrow windows.
        if (!_stillImage && (_player.CanSeek || _player.Chapters.Count > 0))
        {
            items.Add(new MenuFlyoutSeparator());
            if (_player.CanSeek) items.Add(SeekMenu(_player));
            if (_player.Chapters.Count > 0) items.Add(ChapterMenu(_player));
        }
        if (context)
        {
            items.Add(new MenuFlyoutSeparator());
            if (!_pictureFile && !MpvPlayer.IsWebMedia(file)) items.Add(PlaylistMenu(file));
            items.Add(Menu(Pick("Stop", "停止"), StopPlayback, "\uE71A"));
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
        line.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        line.Padding = new(11, 3, 11, 3);
        // The video surface can be dark even when the application is light.
        // Resolve the label against the menu theme and let high contrast
        // use the system foreground.
        line.Resources.ThemeDictionaries["Dark"] = new ResourceDictionary
        {
            ["MenuFlyoutItemForegroundDisabled"] = Brush(0xC5FFFFFF)
        };
        line.Resources.ThemeDictionaries["Light"] = new ResourceDictionary
        {
            ["MenuFlyoutItemForegroundDisabled"] = Brush(0x9E000000)
        };
        AutomationProperties.SetAccessibilityView(line, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return line;
    }

    private static void TrackItems(IList<MenuFlyoutItemBase> items, MpvPlayer p, bool audio)
    {
        string group = audio ? Pick("Audio", "音频") : Pick("Captions", "字幕");
        items.Add(GroupLabel(group));
        void Track(string name, bool selected, Action action, string? details = null)
        {
            var row = Option(name, selected, p.ForCurrentFile(action));
            row.MinHeight = 32;
            row.Margin = new(4, 1, 4, 1);
            AutomationProperties.SetName(row, $"{group}: {name}");
            if (details != null)
            {
                ToolTipService.SetToolTip(row, details);
                AutomationProperties.SetHelpText(row, details);
            }
            items.Add(row);
        }
        var selected = audio ? p.AudioTrackId : p.ShowingSubtitles ? p.SubtitleTrackId : null;
        if (!audio) Track(Pick("Off", "关"), selected == null, () => p.SetSubtitleTrack(null));
        var tracks = p.Tracks.Where(t => t.Type == (audio ? "audio" : "sub")).ToArray();
        if (audio && tracks.Length == 0)
        {
            var unavailable = Option(Pick("No audio available", "无可用音频"), false, () => { });
            unavailable.IsEnabled = false;
            AutomationProperties.SetName(unavailable, Pick("Audio: No audio available", "音频: 无可用音频"));
            items.Add(unavailable);
        }
        foreach (var t in tracks)
            Track(TrackDisplay.Name(t, tracks), selected == t.Id,
                () => { if (audio) p.SetAudioTrack(t.Id); else p.SetSubtitleTrack(t.Id); }, TrackDisplay.Details(t));
    }

    // mpv publishes new track/device lists on change. Compare their identities
    // and selections without querying the playback thread or walking the rows.
    private readonly record struct CaptionState(MpvPlayer Player, ulong File, IReadOnlyList<MediaTrack> Tracks,
        int? Subtitle, int? Audio, bool AudioTiming, IReadOnlyList<AudioOutput> Devices, string Device, int Style);
    private CaptionState? _captionState;
    private bool _preparingCaptions, _captionsOpen;

    private CaptionState CaptionSnapshot(MpvPlayer p) => new(p, p.FileGeneration, p.Tracks,
        p.ShowingSubtitles ? p.SubtitleTrackId : null, p.AudioTrackId, p.CanAdjustAudio,
        p.AudioDevices, p.AudioDevice, _subtitleStyle);

    private MenuFlyout CaptionMenu()
    {
        var menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        menu.Opening += (sender, _) =>
        {
            _captionsOpen = true;
            // A click can beat the queued work, including after a file change.
            if (_player is { } p && sender is MenuFlyout current) RefreshCaptions(current, p);
        };
        menu.Closed += (_, _) => _captionsOpen = false;
        return menu;
    }

    private void PrepareCaptionMenu(MpvPlayer p)
    {
        if (_captionsOpen || _preparingCaptions || _captionState == CaptionSnapshot(p)) return;
        // Build WinUI rows between input events, off the popup animation path.
        // Never mutate the live menu while the user is choosing a track.
        _preparingCaptions = _root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _preparingCaptions = false;
            if (!_closing && !_captionsOpen && !_stillImage && _player is { Loaded: true } current)
                RefreshCaptions((MenuFlyout)_caption.Flyout, current);
        });
    }

    private void RefreshCaptions(MenuFlyout menu, MpvPlayer p)
    {
        var state = CaptionSnapshot(p);
        if (_captionState == state) return;
        menu.Items.Clear();
        CaptionCommands(menu.Items);
        PreparePanel(menu.Items);
        // A toggle can flip locally even if mpv rejects the command, or the
        // user picked the already-selected track. Reconcile on the next open.
        foreach (var row in menu.Items)
        {
            if (row is ToggleMenuFlyoutItem track) track.Click += Invalidate;
            if (row is MenuFlyoutSubItem sub)
                foreach (var choice in sub.Items.OfType<ToggleMenuFlyoutItem>()) choice.Click += Invalidate;
        }
        _captionState = state;
        void Invalidate(object sender, RoutedEventArgs args) => _captionState = null;
    }

    // The toolbar, compact overflow, and keyboard all use the same menu.
    private void CaptionCommands(IList<MenuFlyoutItemBase> items)
    {
        if (_player is not { } p) return;
        TrackItems(items, p, audio: false);
        var pick = CaptionRow(Menu(Pick("Choose subtitle file", "选择字幕文件"), p.ForCurrentFile(() => PickFiles(true))));
        AutomationProperties.SetName(pick, Pick("Captions: Choose subtitle file", "字幕: 选择字幕文件"));
        items.Add(pick);
        var styles = CaptionRow(Submenu(Pick("Caption settings", "字幕设置")));
        styles.Items.Add(TimingCommand(p, audio: false));
        styles.Items.Add(new MenuFlyoutSeparator());
        styles.Items.Add(GroupLabel(Pick("Caption style", "字幕样式")));
        string[] names = [Pick("Default", "默认"),
            Pick("White on black", "黑底白字"), Pick("Small caps", "小型大写字母"),
            Pick("Large text", "大号文本"), Pick("Yellow on blue", "蓝底黄字")];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            styles.Items.Add(Option(names[i], _subtitleStyle == i, () => p.SetSubtitleStyle(_subtitleStyle = index)));
        }
        styles.Items.Add(new MenuFlyoutSeparator());
        styles.Items.Add(CaptionRow(Menu(Pick("Windows caption settings", "Windows 字幕设置"), SubtitleSettings)));
        items.Add(styles);

        items.Add(new MenuFlyoutSeparator());
        TrackItems(items, p, audio: true);
        items.Add(AudioSettings(p));
    }

    private async void SubtitleSettings()
    {
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri("ms-settings:easeofaccess-closedcaptioning"))) return;
        }
        catch (Exception) { }
        if (!_closing) Notify(Pick("Couldn't open Windows caption settings.", "无法打开 Windows 字幕设置。"), true);
    }

    private void ShowCaptions()
    {
        if (_stillImage || _closing || _player is not { Loaded: true }) return;
        RevealControls();
        _caption.Flyout.ShowAt(_caption.Visibility == Collapsed ? _more : _caption);
    }
}
