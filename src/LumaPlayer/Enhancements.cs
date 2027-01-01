using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _enhanced, _advanced, _equalizing, _linkBands;
    private int _hue, _preset;
    private readonly int[] _bands = new int[MpvPlayer.EqualizerBands.Count];
    private int _rotation, _zoom = 100, _brightness, _contrast, _saturation;

    private void ApplyVideo() => _player?.SetVideo(_rotation, _zoom / 100d,
        _enhanced ? _brightness : 0, _enhanced ? _contrast : 0, _enhanced ? _saturation : 0, _enhanced ? _hue : 0);

    private static void TintSlider(Slider slider, bool scale = false)
    {
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            slider.Resources["SliderThumbBackground" + state] = state == "PointerOver" ? AccentHover : Accent;
            if (!scale) slider.Resources["SliderTrackValueFill" + state] = Accent;
        }
    }

    private static ToggleSwitch EnableSwitch(string name, bool enabled)
    {
        var toggle = new ToggleSwitch
        {
            OnContent = Pick("On", "开"), OffContent = Pick("Off", "关"), IsOn = enabled, MinWidth = 66,
            HorizontalAlignment = H.Right, VerticalAlignment = V.Center
        };
        // Keep the text to the left without reversing the switch direction.
        toggle.Loaded += (_, _) =>
        {
            if (VisualTreeHelper.GetChildrenCount(toggle) == 0 ||
                VisualTreeHelper.GetChild(toggle, 0) is not FrameworkElement root) return;
            if (root.FindName("OnContentPresenter") is FrameworkElement label &&
                VisualTreeHelper.GetParent(label) is Grid grid && grid.ColumnDefinitions.Count == 3)
                foreach (var child in grid.Children.OfType<FrameworkElement>())
                    Grid.SetColumn(child, child == label || child is FrameworkElement { Name: "OffContentPresenter" } ? 0 : 2);
        };
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            toggle.Resources["ToggleSwitchFillOn" + state] = state == "PointerOver" ? AccentHover : Accent;
        Label(toggle, name);
        return toggle;
    }

    private void VideoEnhancements()
    {
        if (_player is not { Width: > 0 } || _closing) return;
        ShowAdjustment(EnhancementControls());
    }

    private string EnhancementsTitle => _stillImage ? Pick("Image enhancements", "图片增强功能") :
        Pick("Video enhancements", "视频增强功能");

    private StackPanel EnhancementControls()
    {
        var body = AdjustmentBody();
        var header = Columns(0, -1);
        header.Place(WrappedText(EnhancementsTitle, 14, true));
        var enable = _stillImage ? Pick("Turn on image enhancements", "启用图片增强功能") :
            Pick("Turn on video enhancements", "启用视频增强功能");
        var on = header.Place(EnableSwitch(enable, _enhanced), 1);
        body.Children.Add(header);
        var sliders = new StackPanel { Margin = new(0, 8, 0, 8) };
        body.Children.Add(sliders);
        Slider Control(string label, int value, Action<int> set)
        {
            var slider = new Slider
            {
                Header = label, Minimum = -100, Maximum = 100, StepFrequency = 1, Value = value
            };
            TintSlider(slider);
            Label(slider, label);
            slider.ValueChanged += (_, _) => { set((int)slider.Value); ApplyVideo(); };
            sliders.Children.Add(slider);
            return slider;
        }
        Control(Pick("Brightness", "亮度"), _brightness, n => _brightness = n);
        Control(Pick("Contrast", "对比度"), _contrast, n => _contrast = n);
        var saturation = Control(Pick("Saturation", "饱和度"), _saturation, n => _saturation = n);
        var hue = Control(Pick("Hue", "色调"), _hue, n => _hue = n);
        var footer = Columns(0, -1);
        var reset = footer.Place(CommandButton(Pick("Reset", "重置"), () =>
        {
            foreach (Slider slider in sliders.Children) slider.Value = 0;
        }));
        var advanced = footer.Place(new CheckBox { Content = Pick("Show advanced options", "显示高级选项"), MinWidth = 112, IsChecked = _advanced }, 1);
        void Refresh()
        {
            _advanced = advanced.IsChecked == true;
            saturation.Visibility = hue.Visibility = _advanced ? Visibility.Visible : Collapsed;
            foreach (Slider slider in sliders.Children) slider.IsEnabled = on.IsOn;
            reset.IsEnabled = on.IsOn;
        }
        advanced.Checked += (_, _) => Refresh();
        advanced.Unchecked += (_, _) => Refresh();
        on.Toggled += (_, _) => { _enhanced = on.IsOn; Refresh(); ApplyVideo(); };
        Refresh();
        body.Children.Add(footer);

        return body;
    }

    private static (string Name, int[] Gains)[] Presets => PlaybackPresets.Equalizer;

    private async void Equalizer()
    {
        if (_picking || _closing || _stillImage || _player == null) return;
        _picking = true;
        try
        {
            var dialog = EqualizerDialog();
            _modal = true;
            _surface?.Hide();
            await dialog.ShowAsync();
        }
        catch (Exception) { if (!_closing) Notify(Pick("Couldn't open the equalizer.", "无法打开均衡器。"), true); }
        finally { _picking = _modal = false; MoveVideo(); }
    }

    private ContentDialog EqualizerDialog()
    {
        var body = new StackPanel { Spacing = 12, Width = Math.Clamp(_root.ActualWidth - 100, 260, 485) };
        var heading = Columns(0, -1);
        heading.Place(Text(Pick("Equalizer", "均衡器"), 20, true));
        var on = heading.Place(EnableSwitch(Pick("Turn on equalizer", "打开均衡器"), _equalizing), 1);
        var preset = new ComboBox { MinWidth = IsChinese ? 100 : 144, VerticalAlignment = V.Center };
        Label(preset, Pick("Preset", "预设"));
        foreach (var item in Presets) preset.Items.Add(item.Name);
        preset.Items.Add(Pick("Custom", "自定义"));
        preset.SelectedIndex = _preset;
        var eq = new StackPanel { Spacing = 8 };
        eq.Children.Add(Row(6, Text(Pick("Preset", "预设")), preset));
        var column = Row(0);
        var marks = new Grid { Height = 120, Width = 53, VerticalAlignment = V.Top };
        foreach (int db in new[] { 12, 6, 0, -6, -12 })
        {
            var mark = marks.Place(Text($"{db:+0;-0;0} dB", 12));
            mark.HorizontalAlignment = H.Right;
            mark.VerticalAlignment = V.Top;
            mark.Margin = new(0, 2 + (12 - db) * 25 / 6, 0, 0);
        }
        column.Children.Add(marks);
        var bands = new List<Slider>();
        bool adjusting = false;
        void Apply() => _player?.SetEqualizer(_equalizing ? _bands : new int[_bands.Length]);
        for (int i = 0; i < _bands.Length; i++)
        {
            int band = i;
            int hz = MpvPlayer.EqualizerBands[i];
            var slider = new Slider
            {
                Orientation = Orientation.Vertical, Height = 120, Minimum = -12, Maximum = 12,
                TickPlacement = TickPlacement.Outside, TickFrequency = 6,
                StepFrequency = 1, Value = _bands[i], HorizontalAlignment = H.Center
            };
            TintSlider(slider, scale: true);
            Label(slider, hz >= 1000 ? Pick($"{hz / 1000} kHz", $"{hz / 1000} 千赫兹") : Pick($"{hz} Hz", $"{hz} 赫兹"));
            bands.Add(slider);
            var freq = Text(hz >= 1000 ? $"{hz / 1000} kHz" : $"{hz} Hz", 11);
            freq.HorizontalAlignment = H.Center;
            column.Children.Add(new StackPanel { Width = 48, Spacing = 4, Children = { slider, freq } });
            slider.ValueChanged += (_, args) =>
            {
                if (adjusting) return;
                adjusting = true;
                _bands[band] = (int)args.NewValue;
                if (_linkBands)
                    foreach (int other in new[] { band - 1, band + 1 })
                    {
                        if (other < 0 || other >= bands.Count) continue;
                        int step = (int)Math.Round((args.NewValue - args.OldValue) / 2, MidpointRounding.AwayFromZero);
                        bands[other].Value = _bands[other] = Math.Clamp(_bands[other] + step, -12, 12);
                    }
                preset.SelectedIndex = _preset = Presets.Length;
                adjusting = false;
                Apply();
            };
        }
        preset.SelectionChanged += (_, _) =>
        {
            if (adjusting || preset.SelectedIndex < 0 || preset.SelectedIndex >= Presets.Length) return;
            _preset = preset.SelectedIndex;
            adjusting = true;
            Presets[_preset].Gains.CopyTo(_bands, 0);
            for (int i = 0; i < bands.Count; i++) bands[i].Value = _bands[i];
            adjusting = false;
            Apply();
        };
        eq.Children.Add(new ScrollViewer
        {
            Content = column, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        var link = new CheckBox { Content = Pick("Move nearby sliders together", "一起移动附近的滑块"), IsChecked = _linkBands };
        link.Click += (_, _) => _linkBands = link.IsChecked == true;
        eq.Children.Add(link);
        void Refresh()
        {
            preset.IsEnabled = link.IsEnabled = _equalizing;
            foreach (var slider in bands) slider.IsEnabled = _equalizing;
        }
        on.Toggled += (_, _) => { _equalizing = on.IsOn; Refresh(); Apply(); };
        Refresh();
        body.Children.Add(heading);
        body.Children.Add(eq);
        return new ContentDialog
        {
            Language = UiText.LanguageTag, Content = body, XamlRoot = _root.XamlRoot, CloseButtonText = Pick("Close", "关闭"),
            RequestedTheme = _playingView ? ElementTheme.Dark : _root.RequestedTheme
        };
    }
}
