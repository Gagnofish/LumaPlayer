using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Luma.Core;
using Microsoft.Win32;

namespace Luma.Compat;

public partial class PlayerShell
{
    private readonly int[] _gains = new int[MpvPlayer.EqualizerBands.Count];
    private int _rotation, _brightness, _contrast, _saturation, _hue;
    private bool _enhance, _advanced, _equalizing, _linkBands;
    private int _preset;
    private Popup? _adjustments;
    private double _zoom = 1;

    private Window Dialog(string title, out StackPanel panel)
    {
        panel = new StackPanel { Margin = new Thickness(24) };
        var window = new Window
        {
            Title = title, Owner = this, Width = Math.Min(460, ActualWidth),
            MaxHeight = SystemParameters.WorkArea.Height - 24,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = (System.Windows.Media.Brush)Resources["Rest"], Foreground = Foreground, FontFamily = FontFamily,
            FontSize = 14
        };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new(0,0,0,18) });
        return window;
    }

    private string? Prompt(string title, string hint, string confirm, string value = "")
    {
        var dialog = Dialog(title, out var panel);
        panel.Children.Add(new TextBlock { Text = hint, Opacity = .72, Margin = new(0,0,0,6) });
        var input = new TextBox { MinHeight = 32, Padding = new(8,4,8,4) };
        panel.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0,18,0,0) };
        panel.Children.Add(actions);
        var ok = new Button { Content = confirm, IsDefault = true, MinWidth = 100, IsEnabled = false };
        input.TextChanged += (_, _) => ok.IsEnabled = input.Text.Trim().Length > 0;
        ok.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(ok);
        actions.Children.Add(new Button { Content = "取消", IsCancel = true, MinWidth = 100, Margin = new(8,0,0,0) });
        input.Text = value;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void OpenChoices(object sender, RoutedEventArgs e) => OpenCommands(OpenButton, queue: false);

    private void OpenCommands(Button owner, bool queue)
    {
        var menu = NewMenu();
        menu.MinWidth = Math.Min(queue ? 384 : 324, ActualWidth - 24);
        Add(menu, queue ? "添加文件到播放队列" : "打开文件", () => Pick(false, queue),
            queue ? "Ctrl+Shift+I" : "Ctrl+O", "\uE838").MinHeight = 48;
        Add(menu, queue ? "添加文件夹到播放队列" : "打开文件夹", () => OpenFolder(queue),
            queue ? "Ctrl+Shift+D" : "Ctrl+Shift+O", "\uE8B7").MinHeight = 48;
        Add(menu, queue ? "从 URL 将媒体添加到播放队列" : "打开 URL", () => OpenUrl(queue),
            queue ? "Ctrl+Shift+U" : "Ctrl+U", "\uE71B").MinHeight = 48;
        menu.PlacementTarget = owner;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OpenUrl(bool append = false)
    {
        var value = Prompt(append ? "从 URL 将媒体添加到播放队列" : "打开 URL",
            "输入音频或视频的 HTTP 或 HTTPS 地址", append ? "添加" : "打开");
        if (value == null) return;
        if (!MpvPlayer.IsWebMedia(value)) ShowMessage("请输入有效的 http 或 https 媒体地址。");
        else if (append) Append([value]);
        else Accept([value]);
    }

    private async void OpenFolder(bool append = false)
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var folder = picker.FolderName;
            var files = await Task.Run(() => Directory.EnumerateFiles(folder)
                .Where(MediaLibrary.IsMedia).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
            if (_close.IsCancellationRequested) return;
            if (files.Length == 0) ShowMessage("文件夹内没有可播放的文件。");
            else if (append) Append(files);
            else Accept(files);
        }
        catch (Exception) { ShowMessage("无法打开文件夹。"); }
    }

    private void MediaInfo(MpvPlayer p, bool details = true)
    {
        if (_index < 0) return;
        var dialog = Dialog(details ? "媒体信息" : "属性", out var panel);
        void Detail(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var row = new DockPanel { Margin = new(0,0,0,10) };
            row.Children.Add(new TextBlock { Text = label, Width = 88, Opacity = .72 });
            row.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(row);
        }
        string path = _files[_index];
        bool web = MpvPlayer.IsWebMedia(path);
        var song = _metadata.FirstOrDefault(s => s.Path == path);
        Detail("名称", song?.Title ?? TitleOf(path));
        Detail("类型", web ? "网络媒体" : Path.GetExtension(path).TrimStart('.').ToUpperInvariant());
        if (p.Duration > 0) Detail("时长", Time(p.Duration));
        if (song != null)
        {
            Detail("艺术家", song.Artist);
            Detail("专辑", song.Album);
        }
        if (p.Width > 0)
        {
            Detail("视频", $"{p.Width} × {p.Height}   {p.VideoCodec.ToUpperInvariant()}");
            if (details)
            {
                Detail("片源", p.VideoTransfer.ToUpperInvariant());
                Detail("解码方式", p.HardwareDecoder switch
                {
                    "" => "待检测", "no" => "软件解码", _ => $"硬件解码  {p.HardwareDecoder}"
                });
            }
        }
        if (p.AudioCodec.Length > 0) Detail("音频", AudioInfo(p));
        Detail("位置", web ? new Uri(path).Host : path);
        var actions = new Grid();
        panel.Children.Add(actions);
        if (!web)
        {
            var properties = new Button
            {
                Content = "文件属性", MinWidth = 132, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new(0,18,0,0)
            };
            properties.Click += (_, _) => dialog.DialogResult = true;
            actions.Children.Add(properties);
        }
        CloseButton(actions);
        if (dialog.ShowDialog() == true &&
            !ShellMedia.ShowProperties(new System.Windows.Interop.WindowInteropHelper(this).Handle, path))
            ShowMessage("无法打开文件属性。");
    }

    private static void CloseButton(Panel panel) => panel.Children.Add(new Button
    {
        Content = "关闭", IsCancel = true, MinWidth = 132, Margin = new(0,18,0,0),
        HorizontalAlignment = HorizontalAlignment.Right
    });

    private ToggleButton Switch(string name, bool enabled)
    {
        var toggle = new ToggleButton
        {
            IsChecked = enabled, Template = (ControlTemplate)Resources["SwitchTemplate"],
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Width = 66, Height = 40
        };
        foreach (string key in new[] { "Ink", "Accent", "Hover", "PopupBody" })
            toggle.Resources[key] = Resources[key];
        AutomationProperties.SetName(toggle, name);
        return toggle;
    }

    private void Equalizer()
    {
        var dialog = Dialog("均衡器", out var panel);
        dialog.Width = Math.Min(566, ActualWidth);
        var title = panel.Children[0];
        panel.Children.RemoveAt(0);
        var enabled = Switch("打开均衡器", _equalizing);
        panel.Children.Add(new Grid { Children = { title, enabled } });
        var settings = new StackPanel { IsEnabled = _equalizing };
        panel.Children.Add(settings);
        var presets = PlaybackPresets.Equalizer;
        var preset = new ComboBox { MinWidth = 86, MinHeight = 32, Margin = new(8,0,0,0) };
        foreach (var item in presets) preset.Items.Add(item.Name);
        preset.Items.Add("自定义");
        preset.SelectedIndex = _preset;
        AutomationProperties.SetName(preset, "预设");
        settings.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new(0,12,0,8),
            Children = { new TextBlock { Text = "预设", VerticalAlignment = VerticalAlignment.Center }, preset }
        });
        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        columns.Children.Add(new Grid
        {
            Width = 53, Height = 120, VerticalAlignment = VerticalAlignment.Top,
            Children =
            {
                new TextBlock { Text = "+12 dB", FontSize = 12, VerticalAlignment = VerticalAlignment.Top },
                new TextBlock { Text = "0 dB", FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "-12 dB", FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom }
            }
        });
        var bands = new List<Slider>();
        bool updating = false;
        void Apply() => _mpv?.SetEqualizer(_equalizing ? _gains : new int[_gains.Length]);
        for (int i = 0; i < _gains.Length; ++i)
        {
            int index = i;
            int hz = MpvPlayer.EqualizerBands[i];
            var band = new Slider
            {
                Orientation = Orientation.Vertical, Height = 120, Width = 32, Minimum = -12, Maximum = 12,
                IsSnapToTickEnabled = true, TickFrequency = 1, Value = _gains[i], IsMoveToPointEnabled = true,
                AutoToolTipPlacement = AutoToolTipPlacement.TopLeft
            };
            AutomationProperties.SetName(band, $"{hz} 赫兹");
            bands.Add(band);
            var label = new TextBlock
            {
                Text = hz < 1000 ? hz.ToString() : $"{hz / 1000}k", FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0,4,0,0)
            };
            columns.Children.Add(new StackPanel { Width = 48, Children = { band, label } });
            band.ValueChanged += (_, e) =>
            {
                if (updating) return;
                updating = true;
                _gains[index] = (int)e.NewValue;
                if (_linkBands)
                {
                    int delta = (int)Math.Round((e.NewValue - e.OldValue) / 2, MidpointRounding.AwayFromZero);
                    foreach (int adjacent in new[] { index - 1, index + 1 })
                        if (adjacent >= 0 && adjacent < bands.Count)
                            bands[adjacent].Value = _gains[adjacent] = Math.Clamp(_gains[adjacent] + delta, -12, 12);
                }
                preset.SelectedIndex = _preset = presets.Length;
                updating = false;
                Apply();
            };
        }
        preset.SelectionChanged += (_, _) =>
        {
            if (updating || preset.SelectedIndex < 0) return;
            _preset = preset.SelectedIndex;
            if (_preset >= presets.Length) return;
            updating = true;
            presets[_preset].Gains.CopyTo(_gains, 0);
            for (int i = 0; i < bands.Count; i++) bands[i].Value = _gains[i];
            updating = false;
            Apply();
        };
        settings.Children.Add(new ScrollViewer
        {
            Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        var link = new CheckBox { Content = "一起移动附近的滑块", Margin = new(0,10,0,0), IsChecked = _linkBands };
        link.Click += (_, _) => _linkBands = link.IsChecked == true;
        settings.Children.Add(link);
        enabled.Click += (_, _) =>
        {
            settings.IsEnabled = _equalizing = enabled.IsChecked == true;
            Apply();
        };
        CloseButton(panel);
        dialog.ShowDialog();
    }

    private void RotateVideo()
    {
        _rotation = (_rotation + 90) % 360;
        ApplyVideo();
    }

    private void ApplyVideo() => _mpv?.SetVideo(_rotation, _zoom,
        _enhance ? _brightness : 0, _enhance ? _contrast : 0, _enhance ? _saturation : 0, _enhance ? _hue : 0);

    private void ShowAdjustments(StackPanel body)
    {
        if (_adjustments != null) _adjustments.IsOpen = false;
        Reveal();
        var frame = new Border
        {
            Background = (Brush)Resources["PopupBody"], CornerRadius = new(8), Padding = new(16),
            BorderBrush = Solid("#30888888"), BorderThickness = new(1),
            Child = new ScrollViewer
            {
                Content = body, MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height - 64),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        };
        body.Width = 285;
        TextElement.SetFontFamily(frame, FontFamily);
        TextElement.SetFontSize(frame, 14);
        TextElement.SetForeground(frame, Foreground);
        foreach (string key in new[] { "Ink", "Accent", "Hover", "PopupBody", "Knob" })
            frame.Resources[key] = Resources[key];
        var popup = _adjustments = new Popup
        {
            Child = frame, PlacementTarget = Options, Placement = PlacementMode.Custom,
            AllowsTransparency = true, StaysOpen = false,
            PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None,
            CustomPopupPlacementCallback = (size, target, _) =>
                [new(new Point(target.Width - size.Width, -size.Height - 4), PopupPrimaryAxis.Horizontal)]
        };
        popup.Closed += (_, _) =>
        {
            if (_adjustments == popup) _adjustments = null;
            if (!_close.IsCancellationRequested) Reveal();
        };
        popup.IsOpen = true;
    }

    private Slider Adjustment(StackPanel panel, string label, double min, double max, int step, double value, Action<int> set)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new(0,2,0,0) });
        var slider = AdjustmentSlider(label, min, max, step, value, set);
        panel.Children.Add(slider);
        return slider;
    }

    private Slider AdjustmentSlider(string label, double min, double max, int step, double value, Action<int> set)
    {
        var slider = new Slider
        {
            Style = (Style)Resources["Timeline"], Minimum = min, Maximum = max, Value = value,
            IsSnapToTickEnabled = true, TickFrequency = step, SmallChange = step, Height = 32,
            AutoToolTipPlacement = AutoToolTipPlacement.TopLeft
        };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) => set((int)e.NewValue);
        return slider;
    }

    private static Button ResetButton(Action action)
    {
        var reset = new Button { Content = "重置", MinWidth = 68, HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => action();
        return reset;
    }

    private void SyncTiming(MpvPlayer p, bool audio)
    {
        if (!p.Loaded || p.IsDisposed || audio && !p.CanAdjustAudio) return;
        var timing = new MpvPlayer.Timing(p, audio);
        var value = new TextBlock { Width = 96, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        void Update(int step)
        {
            timing.Adjust(step);
            value.Text = timing.Readout;
        }
        value.Text = timing.Readout;
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = timing.Title, FontWeight = FontWeights.SemiBold, Margin = new(0,0,0,12) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        void Step(int step, string glyph, string label)
        {
            var button = new Button { Content = CenteredGlyph(glyph), Style = (Style)Resources["Tool"], ToolTip = label };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => Update(step);
            actions.Children.Add(button);
        }
        Step(-1, "\uE738", "提前 " + timing.Step);
        actions.Children.Add(value);
        Step(1, "\uE710", "延后 " + timing.Step);
        var reset = ResetButton(() => Update(0));
        reset.Margin = new(24,0,0,0);
        actions.Children.Add(reset);
        body.Children.Add(actions);
        body.Children.Add(new TextBlock { Text = timing.Hint, FontSize = 12, Opacity = .75, Margin = new(0,10,0,0) });
        if (!audio)
        {
            var head = new DockPanel { Margin = new(0,10,0,0) };
            var readout = new TextBlock { Text = $"{p.SubtitleLift}%", VerticalAlignment = VerticalAlignment.Center };
            var slider = AdjustmentSlider("字幕上移", 0, 30, 1, p.SubtitleLift, v =>
            {
                timing.Lift(v);
                readout.Text = $"{v}%";
            });
            var button = ResetButton(() => slider.Value = 0);
            button.Margin = new(10,0,0,0);
            DockPanel.SetDock(button, Dock.Right);
            head.Children.Add(button);
            DockPanel.SetDock(readout, Dock.Right);
            head.Children.Add(readout);
            head.Children.Add(new TextBlock { Text = "字幕上移", FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            body.Children.Add(head);
            body.Children.Add(slider);
        }
        ShowAdjustments(body);
    }

    private void Zoom()
    {
        var body = new StackPanel();
        var value = new TextBlock { Text = $"{_zoom:0%}", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = Adjustment(body, "画面缩放", 25, 400, 5, _zoom * 100, v =>
        {
            _zoom = v / 100d;
            value.Text = $"{v}%";
            ApplyVideo();
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Rotate(string glyph, string tooltip, int angle)
        {
            var button = new Button { Style = (Style)Resources["Tool"], Content = CenteredGlyph(glyph), ToolTip = tooltip };
            AutomationProperties.SetName(button, tooltip);
            button.Click += (_, _) => { _rotation = (_rotation + angle + 360) % 360; ApplyVideo(); };
            row.Children.Add(button);
        }
        Rotate("\uE80D", "向左旋转", -90);
        Rotate("\uE80C", "向右旋转", 90);
        var reset = ResetButton(() =>
        {
            _rotation = 0;
            if (_fill && _mpv != null) ToggleFill(_mpv);
            if (slider.Value == 100) ApplyVideo();
            else slider.Value = 100;
        });
        row.Children.Add(reset);
        body.Children.Add(new Grid { Children = { row, value } });
        ShowAdjustments(body);
    }

    private void VideoSettings()
    {
        var body = new StackPanel();
        var enabled = Switch("启用视频增强功能", _enhance);
        body.Children.Add(new Grid
        {
            Children =
            {
                new TextBlock { Text = "视频增强功能", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                enabled
            }
        });
        var sliders = new StackPanel { IsEnabled = _enhance, Margin = new(0,8,0,8) };
        body.Children.Add(sliders);
        Slider Level(StackPanel panel, string name, int initial, Action<int> set) =>
            Adjustment(panel, name, -100, 100, 1, initial, v => { set(v); ApplyVideo(); });
        var brightness = Level(sliders, "亮度", _brightness, v => _brightness = v);
        var contrast = Level(sliders, "对比度", _contrast, v => _contrast = v);
        var advanced = new StackPanel { Visibility = _advanced ? Visibility.Visible : Visibility.Collapsed };
        sliders.Children.Add(advanced);
        var saturation = Level(advanced, "饱和度", _saturation, v => _saturation = v);
        var hue = Level(advanced, "色调", _hue, v => _hue = v);
        var reset = ResetButton(() => brightness.Value = contrast.Value = saturation.Value = hue.Value = 0);
        reset.IsEnabled = _enhance;
        var show = new CheckBox
        {
            Content = "显示高级选项", IsChecked = _advanced,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        show.Click += (_, _) =>
        {
            _advanced = show.IsChecked == true;
            advanced.Visibility = _advanced ? Visibility.Visible : Visibility.Collapsed;
            if (_advanced) Fade(advanced, 0, 1, 167);
        };
        enabled.Click += (_, _) =>
        {
            reset.IsEnabled = sliders.IsEnabled = _enhance = enabled.IsChecked == true;
            ApplyVideo();
        };
        body.Children.Add(new Grid { Children = { reset, show } });
        ShowAdjustments(body);
    }

    private static BitmapImage ReadImage(byte[] data, int width)
    {
        using var stream = new MemoryStream(data);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = stream;
        image.EndInit();
        return image;
    }

    private async void CoverFor(string path)
    {
        Cover.Source = null;
        if (!MediaLibrary.IsAudio(path) || MpvPlayer.IsWebMedia(path)) return;
        try
        {
            var data = await ShellMedia.ArtworkAsync(path);
            if (data == null || _index < 0 || _files[_index] != path) return;
            Cover.Source = ReadImage(data, 512);
        }
        catch (Exception) { /* Keep the default audio artwork. */ }
    }
}
