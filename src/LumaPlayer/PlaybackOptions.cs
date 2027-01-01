using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Keep the system-like overflow short. Only the video context menu and
    // track shortcuts expose the additional libmpv controls.
    private static MenuFlyoutSubItem OutputDevices(MpvPlayer player, bool withIcon = true)
    {
        var devices = Submenu("音频输出设备", withIcon ? "\uE767" : null);
        devices.Items.Add(Option("系统默认设备", player.AudioDevice == "auto", () => player.SetAudioDevice("auto")));
        foreach (var device in player.AudioDevices.Where(d => d.Name != "auto"))
        {
            var label = string.IsNullOrWhiteSpace(device.Description) ? device.Name : device.Description;
            var row = Option(label, player.AudioDevice == device.Name, () => player.SetAudioDevice(device.Name));
            ToolTipService.SetToolTip(row, label);
            devices.Items.Add(row);
        }
        return devices;
    }

    private MenuFlyoutSubItem PlaybackOptions(MpvPlayer player, bool video, string file)
    {
        var options = Submenu("播放选项", "\uEF58");
        options.Items.Add(OutputDevices(player));
        if (player.CanAdjustAudio) options.Items.Add(Menu("音画同步", () => SyncTiming(true), "\uE917"));
        options.Items.Add(Menu("字幕同步", () => SyncTiming(false), "\uED1F"));
        if (player.Chapters.Count > 0)
        {
            var chapters = Submenu("章节", "\uE8FD");
            foreach (var chapter in player.Chapters)
            {
                var item = Option(chapter.Title, chapter.Index == player.Chapter,
                    () => player.GoToChapter(chapter), Clock(chapter.Start));
                ToolTipService.SetToolTip(item, chapter.Title);
                chapters.Items.Add(item);
            }
            options.Items.Add(chapters);
        }
        var rates = Submenu("更多速度", "\uEC58");
        foreach (double rate in new[] { .75, 1.25, 1.75, 3 })
            rates.Items.Add(Option(FormattableString.Invariant($"{rate:0.##} ×"), player.Speed == rate,
                () => player.SetSpeed(rate)));
        options.Items.Add(rates);
        if (video) options.Items.Add(Menu("画面缩放", VideoZoom, "\uE71E"));
        options.Items.Add(Menu("媒体信息", () => ShowMediaInfo(file, details: true), "\uE946"));
        return options;
    }

    private void ShowTracks(bool audio)
    {
        if (_player is not { Loaded: true } player || _closing) return;
        RevealControls();
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Top };
        if (audio)
        {
            TrackItems(menu.Items, player, audio: true);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(CaptionRow(OutputDevices(player, withIcon: false)));
            if (player.CanAdjustAudio) menu.Items.Add(CaptionRow(Menu("音画同步", () => SyncTiming(true))));
        }
        else
        {
            SubtitleItems(menu.Items, player);
            menu.Items.Add(CaptionRow(Menu("字幕同步", () => SyncTiming(false))));
        }
        TrackPopup(menu);
        menu.ShowAt(_caption.Visibility == Collapsed ? _more : _caption);
    }

    private StackPanel AdjustmentBody() => new()
    {
        Width = Math.Clamp(_root.ActualWidth - 64, 214, 285),
        RequestedTheme = _playingView ? ElementTheme.Dark : _root.RequestedTheme
    };

    private Flyout ShowAdjustment(StackPanel content)
    {
        var popup = new Flyout { Content = content, Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        TrackPopup(popup);
        RevealControls();
        popup.ShowAt(_more);
        return popup;
    }

    private void SyncTiming(bool audio)
    {
        if (_player is not { Loaded: true } player || _closing || audio && !player.CanAdjustAudio) return;
        ShowAdjustment(TimingControls(player, audio));
    }

    private StackPanel TimingControls(MpvPlayer player, bool audio)
    {
        var timing = new MpvPlayer.Timing(player, audio);
        var body = AdjustmentBody();
        body.Spacing = 10;
        body.Children.Add(Text(timing.Title, 14, true));
        var row = Columns(-1, 0, -1, -1);
        var readout = row.Place(Text(timing.Readout, 14), 1);
        readout.HorizontalAlignment = H.Center;
        void Set(int step)
        {
            timing.Adjust(step);
            readout.Text = timing.Readout;
        }
        row.Place(Tool("\uE738", "提前 " + timing.Step, () => Set(-1)));
        row.Place(Tool("\uE710", "延后 " + timing.Step, () => Set(1)), 2);
        row.Place(CommandButton("重置", () => Set(0)), 3).Margin = new(10, 0, 0, 0);
        body.Children.Add(row);
        body.Children.Add(Text(timing.Hint, 12, opacity: .75));
        if (!audio)
        {
            var header = Columns(0, -1, -1);
            header.Place(Text("字幕上移", 14, true));
            var value = header.Place(Text($"{player.SubtitleLift}%"), 1);
            var slider = new Slider { Minimum = 0, Maximum = 30, StepFrequency = 1, Value = player.SubtitleLift };
            TintSlider(slider);
            Label(slider, "字幕上移");
            slider.ValueChanged += (_, _) =>
            {
                timing.Lift((int)slider.Value);
                value.Text = $"{(int)slider.Value}%";
            };
            header.Place(CommandButton("重置", () => slider.Value = 0), 2).Margin = new(10, 0, 0, 0);
            body.Children.Add(header);
            body.Children.Add(slider);
        }
        return body;
    }

    private void VideoZoom()
    {
        if (_player is not { Width: > 0 } || _closing) return;
        var body = AdjustmentBody();
        body.Spacing = 8;
        var head = Columns(0, -1);
        head.Place(Text("画面缩放", 14, true));
        var value = head.Place(Text($"{_zoom}%"), 1);
        body.Children.Add(head);
        var slider = new Slider { Minimum = 25, Maximum = 400, Value = _zoom, StepFrequency = 5 };
        TintSlider(slider);
        Label(slider, "画面缩放");
        slider.ValueChanged += (_, _) =>
        {
            _zoom = (int)slider.Value;
            value.Text = $"{_zoom}%";
            ApplyVideo();
        };
        body.Children.Add(slider);
        var row = Columns(-1, -1, 0, -1);
        void Rotate(int step)
        {
            _rotation = (_rotation + step + 360) % 360;
            ApplyVideo();
        }
        row.Place(Tool("\uE80D", "向左旋转", () => Rotate(-90)));
        row.Place(Tool("\uE80C", "向右旋转", () => Rotate(90)), 1);
        row.Place(CommandButton("重置", () =>
        {
            _rotation = 0;
            if (_fill) ToggleFill();
            if (slider.Value == 100) ApplyVideo();
            else slider.Value = 100;
        }), 3);
        body.Children.Add(row);
        ShowAdjustment(body);
    }

    private async void ShowMediaInfo(string file, bool details)
    {
        if (_picking || _closing || _player is not { } p || file != CurrentFile) return;
        _picking = true;
        try
        {
            bool web = MpvPlayer.IsWebMedia(file);
            var body = new StackPanel { Spacing = 10, Width = Math.Clamp(_root.ActualWidth - 100, 250, 426) };
            void Field(string label, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var row = Columns(88, 0);
                row.Place(Text(label, opacity: .72)).VerticalAlignment = V.Top;
                var content = row.Place(Text(value), 1);
                content.TextWrapping = TextWrapping.Wrap;
                content.TextTrimming = TextTrimming.None;
                content.IsTextSelectionEnabled = true;
                body.Children.Add(row);
            }
            var song = _songs.GetValueOrDefault(file);
            Field("名称", song?.Title ?? FileLabel(file));
            Field("类型", web ? "网络媒体" : Extension(file));
            if (p.Duration > 0) Field("时长", Clock(p.Duration));
            if (song != null)
            {
                Field("艺术家", song.Artist);
                Field("专辑", song.Album);
            }
            if (p.Width > 0)
            {
                Field("视频", Join($"{p.Width} × {p.Height}", p.VideoCodec.ToUpperInvariant()));
                if (details)
                {
                    if (p.VideoTransfer.Length > 0) Field("片源", Join(p.IsHdr ? "HDR" : "", p.VideoTransfer.ToUpperInvariant()));
                    Field("解码方式", p.HardwareDecoder switch
                    {
                        "" => "待检测", "no" => "软件解码", _ => $"硬件解码  {p.HardwareDecoder}"
                    });
                }
            }
            Field("音频", AudioDetails());
            Field("位置", web ? new Uri(file).GetLeftPart(UriPartial.Path) : file);
            var dialog = new ContentDialog
            {
                Title = details ? "媒体信息" : "属性", Content = body,
                XamlRoot = _root.XamlRoot, PrimaryButtonText = web ? "" : "文件属性", CloseButtonText = "关闭",
                RequestedTheme = _playingView ? ElementTheme.Dark : _root.RequestedTheme
            };
            _modal = true;
            _surface?.Hide();
            var result = await dialog.ShowAsync();
            if (!_closing && result == ContentDialogResult.Primary && !web) Properties(file);
        }
        catch (Exception) { if (!_closing) Notify("无法显示媒体信息。", true); }
        finally { _picking = _modal = false; MoveVideo(); }
    }
}
