using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _enhanced, _advanced, _equalizing, _linkBands;
    private int _hue, _preset;

    private static ToggleSwitch EnableSwitch(string name, bool enabled)
    {
        var toggle = new ToggleSwitch
        {
            OnContent = "", OffContent = "", IsOn = enabled, MinWidth = 66,
            HorizontalAlignment = H.Right, VerticalAlignment = V.Center
        };
        Label(toggle, name);
        return toggle;
    }

    private void VideoEnhancements()
    {
        if (_player is not { Width: > 0 } || _closing) return;
        var body = new StackPanel { Width = Math.Clamp(_root.ActualWidth - 64, 210, 285) };
        var header = Columns(0, -1);
        header.Place(Text("视频增强功能", 14, true));
        var on = header.Place(EnableSwitch("启用视频增强功能", _enhanced), 1);
        body.Children.Add(header);
        var sliders = new StackPanel { Margin = new(0, 8, 0, 8) };
        body.Children.Add(sliders);
        Slider Control(string label, int value, Action<int> set)
        {
            var slider = new Slider
            {
                Header = label, Minimum = -100, Maximum = 100, StepFrequency = 1, Value = value
            };
            Label(slider, label);
            slider.ValueChanged += (_, _) => { set((int)slider.Value); ApplyVideo(); };
            sliders.Children.Add(slider);
            return slider;
        }
        Control("亮度", _brightness, n => _brightness = n);
        Control("对比度", _contrast, n => _contrast = n);
        var saturation = Control("饱和度", _saturation, n => _saturation = n);
        var hue = Control("色调", _hue, n => _hue = n);
        var footer = Columns(0, -1);
        var reset = footer.Place(CommandButton("重置", () =>
        {
            foreach (Slider slider in sliders.Children) slider.Value = 0;
        }));
        var advanced = footer.Place(new CheckBox { Content = "显示高级选项", MinWidth = 112, IsChecked = _advanced }, 1);
        void Refresh()
        {
            _advanced = advanced.IsChecked == true;
            saturation.Visibility = hue.Visibility = _advanced ? Visibility.Visible : Collapsed;
            foreach (Slider slider in sliders.Children) slider.IsEnabled = on.IsOn;
            reset.IsEnabled = on.IsOn;
        }
        advanced.Click += (_, _) => Refresh();
        on.Toggled += (_, _) => { _enhanced = on.IsOn; Refresh(); ApplyVideo(); };
        Refresh();
        body.Children.Add(footer);

        var popup = new Flyout { Content = body, Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        TrackPopup(popup);
        popup.ShowAt(_more);
    }

    private static readonly (string Name, int[] Gains)[] Presets =
    [
        ("平直", new int[9]),
        ("低音增强", [6, 5, 3, 1, 0, 0, 0, 0, 0]),
        ("高音增强", [0, 0, 0, 0, 1, 2, 3, 5, 6]),
        ("人声", [-2, -1, 1, 3, 4, 3, 1, 0, -1]),
        ("古典", [3, 2, 0, -1, -1, 0, 2, 3, 3]),
        ("摇滚", [5, 3, 1, -1, -2, 0, 3, 4, 5]),
        ("流行", [-1, 1, 3, 4, 2, 0, -1, -1, 0]),
        ("爵士", [3, 2, 1, 2, -1, -1, 0, 2, 3])
    ];

    private async void Equalizer()
    {
        if (_picking || _closing || _player == null) return;
        _picking = true;
        try
        {
            var body = new StackPanel { Spacing = 12, Width = Math.Clamp(_root.ActualWidth - 100, 260, 485) };
            var heading = Columns(0, -1);
            heading.Place(Text("均衡器", 20, true));
            var on = heading.Place(EnableSwitch("打开均衡器", _equalizing), 1);
            var preset = new ComboBox { MinWidth = 86, Width = 86, VerticalAlignment = V.Center };
            Label(preset, "预设");
            foreach (var item in Presets) preset.Items.Add(item.Name);
            preset.Items.Add("自定义");
            preset.SelectedIndex = _preset;
            var eq = new StackPanel { Spacing = 8 };
            eq.Children.Add(Row(6, Text("预设"), preset));
            var column = Row(0);
            var marks = new Grid { Height = 120, Width = 53, VerticalAlignment = V.Top };
            marks.Place(Text("+12 dB", 12)).VerticalAlignment = V.Top;
            marks.Place(Text("0 dB", 12));
            marks.Place(Text("-12 dB", 12)).VerticalAlignment = V.Bottom;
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
                    StepFrequency = 1, Value = _bands[i], HorizontalAlignment = H.Center
                };
                Label(slider, hz >= 1000 ? $"{hz / 1000} 千赫兹" : $"{hz} 赫兹");
                bands.Add(slider);
                var freq = Text(hz >= 1000 ? $"{hz / 1000}k" : hz.ToString(), 12);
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
            var link = new CheckBox { Content = "一起移动附近的滑块", IsChecked = _linkBands };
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
            var dialog = new ContentDialog
            {
                Content = body, XamlRoot = _root.XamlRoot, CloseButtonText = "关闭",
                RequestedTheme = _playingView ? ElementTheme.Dark : _root.RequestedTheme
            };
            _modal = true;
            _surface?.Hide();
            await dialog.ShowAsync();
        }
        catch (Exception) { if (!_closing) Notify("无法打开均衡器。", true); }
        finally { _picking = _modal = false; MoveVideo(); }
    }
}
