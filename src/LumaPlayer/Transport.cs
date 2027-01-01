using Luma.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Grid _audio = new() { RequestedTheme = ElementTheme.Dark, Background = Brush(0xFF141414) };
    private readonly Image _audioImage = new() { Width = 160, Height = 160 };
    private readonly ProgressRing _progressRing = new() { Width = 32, Height = 32, Foreground = Accent };
    private readonly TextBlock _audioTitle = Text("", 28, true);
    private readonly TextBlock _audioDetail = Text("", 14, opacity: .65);
    private readonly Grid _timeline = Columns(60, 0, 60);
    private readonly TextBlock _position = Text("0:00:00", 12);
    private readonly TextBlock _duration = Text("", 12);
    private readonly TextBlock _nowPlaying = Text("", 18, true);
    private readonly Slider _seek = new() { StepFrequency = .1 };
    private readonly Slider _volume = new() { Maximum = 100, Value = 100, Width = 164 };
    private readonly FrameworkElement _playIcon = TransportIcon(FluentPaths.Play, "\uF5B0", 18, 19.5);
    private readonly FrameworkElement _pauseIcon = TransportIcon(FluentPaths.Pause, "\uF8AE", 19, 19.5);
    private readonly FontIcon _muteIcon = Icon("\uE767");
    private readonly FontIcon _fullIcon = Icon("\uE740");
    private readonly FontIcon _miniIcon = Icon("\uEE49");
    private readonly FontIcon _repeatIcon = Icon("\uF5E7");
    private readonly FontIcon _shuffleIcon = Icon("\uE8B1");
    private readonly Border _playCore = new() { Width = 42, Height = 42, CornerRadius = new(21) };
    private readonly Border _ring = new() { Width = 50, Height = 50, CornerRadius = new(25) };
    private readonly LinearGradientBrush _gradient = new()
    {
        StartPoint = new(.16, .29), EndPoint = new(.84, .71),
        GradientStops =
        {
            new GradientStop { Offset = 0, Color = Brush(0xFFF37B1C).Color },
            new GradientStop { Offset = .21, Color = Brush(0xFFF0731E).Color },
            new GradientStop { Offset = .59, Color = Brush(0xFFD03680).Color },
            new GradientStop { Offset = 1, Color = Brush(0xFF73298B).Color }
        }
    };
    private readonly Stack<int> _shuffled = new();
    private readonly Stack<int> _played = new();
    private readonly Dictionary<Button, bool> _flyouts = new();
    private Button _play = null!, _previous = null!, _next = null!, _screen = null!, _compact = null!;
    private Button _shuffle = null!, _repeat = null!, _nowButton = null!, _caption = null!, _volumeButton = null!;
    private Button _backTen = null!, _forwardThirty = null!, _more = null!;
    private bool _updating, _muted, _random, _overControls;
    private int _loop;
    private string _playAction = "播放";
    private long _seekDue, _holdSeekUntil, _collapseAt;
    private System.Drawing.Point _cursor;
    private StackPanel _center = null!, _right = null!;

    private sealed partial class SeekTime : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            Clock(value is double seconds ? seconds : 0);

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    private static FrameworkElement TransportIcon(string source, string fallback, double width = 14, double height = 14)
    {
        try
        {
            if (XamlBindingHelper.ConvertValue(typeof(Geometry), source) is Geometry data)
                // The SVGs have 20, 24 and 32 unit view boxes with different
                // insets. PathIcon clips their original coordinates at small sizes.
                return new Microsoft.UI.Xaml.Shapes.Path
                {
                    Data = data, Width = width, Height = height, Stretch = Stretch.Fill,
                    HorizontalAlignment = H.Center, VerticalAlignment = V.Center,
                    IsHitTestVisible = false, Fill = White
                };
        }
        catch (Exception) { /* Fall back to a system glyph if the XAML runtime cannot convert a path. */ }
        return Icon(fallback, height);
    }

    private void UpdateTransportInk()
    {
        bool dark = _playingView || _root.ActualTheme == ElementTheme.Dark;
        void Paint(object element, bool enabled)
        {
            if (element is Microsoft.UI.Xaml.Shapes.Path shape)
                shape.Fill = Brush(dark ? (enabled ? 0xFFFFFFFF : 0x5DFFFFFF) : (enabled ? 0xE4000000 : 0x5C000000));
        }
        Paint(_playIcon, _play.IsEnabled);
        Paint(_pauseIcon, _play.IsEnabled);
        foreach (var button in new[] { _previous, _next, _backTen, _forwardThirty, _caption })
            Paint(button.Content, button.IsEnabled);
    }

    private void SetupTransport()
    {
        // WinUI forbids OpacityTransition and RenderTransform on the same icon.
        _playIcon.Margin = new(2, 0, 0, 0);
        _stage.Place(_audio);
        _audioTitle.HorizontalAlignment = _audioDetail.HorizontalAlignment = H.Center;
        _audio.Place(new StackPanel
        {
            Margin = new(28, 0, 28, 0), VerticalAlignment = V.Center, Spacing = 12,
            Children = { _audioImage, _progressRing, _audioTitle, _audioDetail }
        });
        _transport.BorderThickness = new(0, 1, 0, 0);
        _transport.RowDefinitions.Add(new() { Height = new GridLength(32) });
        _transport.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _transport.Place(_timeline);
        _timeline.Margin = new(16, 0, 16, 0);
        _duration.HorizontalAlignment = H.Right;
        _timeline.Place(_position);
        _timeline.Place(_seek, 1);
        _timeline.Place(_duration, 2);
        foreach (var slider in new[] { _volume, _seek })
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
            {
                slider.Resources["SliderThumbBackground" + state] = Accent;
                slider.Resources["SliderTrackValueFill" + state] = Accent;
            }

        var actions = _transport.Place(Columns(0, -1, 0), row: 1);
        actions.Margin = new(14, 0, 4, 0);
        _nowButton = ButtonOf(_nowPlaying, "正在播放", () => ShowVideo(true), double.NaN, 44);
        _nowButton.HorizontalContentAlignment = _nowButton.HorizontalAlignment = H.Left;
        _nowButton.Margin = new(0, 0, 16, 0);
        actions.Place(_nowButton);

        _shuffle = ButtonOf(_shuffleIcon, "随机播放", Shuffle);
        _previous = ButtonOf(TransportIcon(FluentPaths.Previous, "\uE892"), "上一个", () => Advance(-1));
        _next = ButtonOf(TransportIcon(FluentPaths.Next, "\uE893"), "下一个", () => Advance(1));
        _backTen = ButtonOf(TransportIcon(FluentPaths.Back10, "\uED3C"), "后退 10 秒", () => Jump(-10));
        _forwardThirty = ButtonOf(TransportIcon(FluentPaths.Forward30, "\uED3D"), "前进 30 秒", () => Jump(30));
        _repeat = ButtonOf(_repeatIcon, "重复播放已关闭", CycleRepeat);
        _playCore.Child = _playIcon;
        _ring.Child = _playCore;
        _play = ButtonOf(_ring, "播放  空格", PlayPause, 50, 50);
        _play.CornerRadius = new(25);
        _center = Row(8, _shuffle, _previous, _backTen, _play, _forwardThirty, _next, _repeat);
        _center.Margin = new(-10, 0, 0, 0);
        actions.Place(_center, 1);

        const string captions = "M2 0H14Q16 0 16 2V10Q16 12 14 12H2Q0 12 0 10V2Q0 0 2 0Z " +
            "M2 1Q1 1 1 2V10Q1 11 2 11H14Q15 11 15 10V2Q15 1 14 1Z " +
            "M2 7H9V8H2Z M10 7H14V8H10Z M2 9H6V10H2Z M7 9H14V10H7Z";
        _caption = ButtonOf(TransportIcon(captions, "\uED1F", 16, 12), "字幕和音轨", () => { });
        _volumeButton = ButtonOf(_muteIcon, "音量", () => { });
        _screen = ButtonOf(_fullIcon, "全屏  F11", ToggleFullScreen);
        _compact = ButtonOf(_miniIcon, "迷你播放器", MiniMode);
        _more = Tool("\uE712", "更多选项", () => { });
        _right = Row(8, _caption, _volumeButton, _screen, _compact, _more);
        foreach (var control in _right.Children.Concat(_center.Children).OfType<Button>())
        {
            if (control != _play) control.Width = control.Height = 36;
            control.IsEnabledChanged += (_, _) => UpdateTransportInk();
        }
        _right.HorizontalAlignment = H.Right;
        actions.Place(_right, 2);
        InstallFlyout(_volumeButton, new Flyout
        {
            Content = Row(8, Tool("\uE74F", "切换静音  M", Mute), _volume), Placement = FlyoutPlacementMode.Top
        });
        var more = new MenuFlyout();
        MoreCommands(more);
        more.Opening += (_, _) => MoreCommands(more);
        InstallFlyout(_more, more);
        InstallFlyout(_caption, new MenuFlyout
        {
            Items =
            {
                Menu("字幕", () => Toggle(PanelKind.Subs), "\uE8BA"),
                Menu("音轨和输出设备", () => Toggle(PanelKind.Audio), "\uE767")
            }
        });

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_seek, "定位");
        _seek.ThumbToolTipValueConverter = new SeekTime();
        _seek.IsThumbToolTipEnabled = true;
        Label(_volume, "音量");
        _seek.ValueChanged += (_, _) =>
        {
            if (_updating || _player?.Loaded != true) return;
            _position.Text = Clock(_seek.Value);
            _seekDue = Environment.TickCount64 + 100;
            _holdSeekUntil = _seekDue + 500;
        };
        _volume.ValueChanged += (_, _) =>
        {
            if (!_updating) SetVolume(_volume.Value);
        };
        // Slider thumbs handle these routed events themselves. Keep the transport present
        // even when a pointer captured by the thumb leaves the control bounds.
        _seek.AddHandler(UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => _seeking = true), true);
        foreach (var ended in new[] { UIElement.PointerReleasedEvent, UIElement.PointerCaptureLostEvent, UIElement.PointerCanceledEvent })
            _seek.AddHandler(ended, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
            {
                _seeking = false;
                RevealControls();
            }), true);
        _transport.PointerEntered += (_, _) => _overControls = true;
        _transport.PointerExited += (_, _) => _overControls = false;
        _titleBar.PointerEntered += (_, _) => _overControls = true;
        _titleBar.PointerExited += (_, _) => _overControls = false;
        IdleTransport();
    }

    private void InstallFlyout(Button button, FlyoutBase flyout)
    {
        flyout.ShouldConstrainToRootBounds = false;
        button.Flyout = flyout;
        _flyouts[button] = false;
        flyout.Opened += (_, _) => _flyouts[button] = true;
        flyout.Closed += (_, _) => { _flyouts[button] = false; RevealControls(); };
    }

    private void MoreCommands(MenuFlyout menu)
    {
        menu.Items.Clear();
        menu.Items.Add(Menu("打开文件", () => Pick(), "\uE838"));
        menu.Items.Add(Menu("播放队列", () => Navigate(Location.Queue), "\uEA37"));
        if (CurrentFile is { } file)
        {
            if (!_playingView) menu.Items.Add(Menu("正在播放", () => ShowVideo(true), "\uE768"));
            if (!MpvPlayer.IsWebMedia(file)) menu.Items.Add(PlaylistMenu(file));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Menu("播放速度", () => Toggle(PanelKind.Speed), "\uEC57"));
            menu.Items.Add(Menu("均衡器", () => Toggle(PanelKind.Equalizer), "\uF4C3"));
            if (_player?.Width > 0) menu.Items.Add(Menu("视频设置", () => Toggle(PanelKind.Video), "\uE8B2"));
            if (_caption.Visibility == Collapsed)
            {
                menu.Items.Add(Menu("字幕", () => Toggle(PanelKind.Subs), "\uE8BA"));
                menu.Items.Add(Menu("音轨和输出设备", () => Toggle(PanelKind.Audio), "\uE767"));
            }
            if (_volumeButton.Visibility == Collapsed) menu.Items.Add(Menu("切换静音", Mute, "\uE74F"));
            if (_screen.Visibility == Collapsed) menu.Items.Add(Menu("全屏", ToggleFullScreen, "\uE740"));
            if (_compact.Visibility == Collapsed) menu.Items.Add(Menu("迷你播放器", MiniMode, "\uE93A"));
            if (_shuffle.Visibility == Collapsed) menu.Items.Add(Menu("随机播放", Shuffle, "\uE8B1"));
            if (_repeat.Visibility == Collapsed) menu.Items.Add(Menu("重复播放", CycleRepeat, "\uE8EE"));
            menu.Items.Add(Menu("媒体信息", () => Toggle(PanelKind.Info), "\uE946"));
            if (!MpvPlayer.IsWebMedia(file)) menu.Items.Add(Menu("属性", () => Properties(file)));
            menu.Items.Add(Menu("停止", StopPlayback, "\uE71A"));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menu("设置", () => Navigate(Location.Settings), "\uE713"));
    }

    private void FitTransport()
    {
        var width = _root.ActualWidth;
        bool active = CurrentFile != null;
        static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Collapsed;
        _timeline.Margin = active ? new(14, 0, 14, 0) : new(16, 0, 16, 0);
        _transport.Height = _mini ? 90 : _playingView ? 113 : 117;
        _nowButton.Visibility = VisibleIf(active && width >= 680 && !_mini);
        _shuffle.Visibility = _repeat.Visibility = VisibleIf(width >= 620);
        _previous.Visibility = _next.Visibility = VisibleIf(width >= 390);
        _backTen.Visibility = _forwardThirty.Visibility = VisibleIf(active && width >= 740);
        var tight = _playingView && width < 1000;
        _play.Margin = new(tight ? -3 : 0, 0, tight ? -3 : 0, 0);
        _backTen.Margin = _forwardThirty.Margin = new(tight ? -4 : 0, 0, tight ? -4 : 0, 0);
        _caption.Visibility = VisibleIf(active && width >= 830);
        _volumeButton.Visibility = VisibleIf(width >= 490);
        _screen.Visibility = VisibleIf(width >= 580);
        _compact.Visibility = VisibleIf(_mini || width >= 680);
        _right.Spacing = _center.Spacing = width < 740 ? 2 : 8;
        _compact.IsEnabled = _screen.IsEnabled = active;
        _play.IsEnabled = active ? _player?.Loaded == true : _files.Length > 0;
        _shuffle.IsEnabled = _files.Length > 1;
        _back.IsEnabled = _playingView || _trail.Count > 0 || _selected != PanelKind.None;
    }

    private void IdleTransport()
    {
        _updating = true;
        _nowPlaying.Text = _duration.Text = "";
        _playCore.Child = _playIcon;
        _playAction = "播放";
        Label(_play, "播放  空格");
        _seek.Value = 0;
        _seekDue = _holdSeekUntil = 0;
        _position.Text = Clock(0);
        _ring.Background = Brush(0x31AAAAAA);
        _seek.IsEnabled = _next.IsEnabled = _previous.IsEnabled = _nowButton.IsEnabled = false;
        _updating = false;
        FitTransport();
    }

    private void UpdateControls(long now)
    {
        var p = _player!;
        _updating = true;
        try
        {
            _previous.IsEnabled = p.Loaded && p.Duration > 0 && p.Position >= 3 ||
                (_random ? _played.Count > 0 : _index > 0 || _loop == 1 && _files.Length > 1);
            _next.IsEnabled = _random && _shuffled.Count > 0 || !_random && _index + 1 < _files.Length ||
                _loop == 1 && _files.Length > 1;
            _play.IsEnabled = p.Loaded;
            if (p.Loaded && _ring.Background != _gradient) _ring.Background = _gradient;
            _seek.IsEnabled = p.Loaded && p.Duration > 0;
            if (_seekDue != 0 && now >= _seekDue)
            {
                _seekDue = 0;
                p.Seek(_seek.Value);
            }
            if (!_seeking && now >= _holdSeekUntil)
            {
                _seek.Maximum = Math.Max(p.Duration, .1);
                _seek.Value = Math.Clamp(p.Position, 0, _seek.Maximum);
                _position.Text = Clock(p.Position);
            }
            _duration.Text = Clock(p.Duration);
            _volume.Value = p.Volume;
            var glyph = p.Ended || p.Paused ? _playIcon : _pauseIcon;
            if (glyph != _playCore.Child)
            {
                _playCore.Child = glyph;
                if (_accessibility.AnimationsEnabled)
                {
                    // Keep animation optional: a rejected visual transition must
                    // never interrupt the timer that drives playback and seeking.
                    try
                    {
                        var fade = new DoubleAnimation
                        {
                            From = .25, To = 1, Duration = TimeSpan.FromMilliseconds(100),
                            FillBehavior = FillBehavior.Stop
                        };
                        Storyboard.SetTarget(fade, glyph);
                        Storyboard.SetTargetProperty(fade, "Opacity");
                        new Storyboard { Children = { fade } }.Begin();
                    }
                    catch (System.Runtime.InteropServices.COMException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            var action = p.Ended ? "重新播放" : p.Paused ? "播放" : "暂停";
            if (_playAction != action)
            {
                _playAction = action;
                Label(_play, action + "  空格");
            }
            _muted = p.Muted;
            _muteIcon.Glyph = p.Muted || p.Volume <= 0 ? "\uE74F" : "\uE767";
        }
        finally { _updating = false; }
    }

    private void Shuffle()
    {
        _random = !_random;
        _shuffleIcon.Foreground = _random ? Accent : null;
        Label(_shuffle, _random ? "关闭随机播放" : "随机播放");
        ShuffleRemaining();
    }

    private void ShuffleRemaining()
    {
        _played.Clear();
        _shuffled.Clear();
        if (!_random) return;
        var remaining = Enumerable.Range(0, _files.Length).Where(i => i != _index).ToArray();
        Random.Shared.Shuffle(remaining);
        foreach (var i in remaining) _shuffled.Push(i);
    }

    private void CycleRepeat()
    {
        _loop = (_loop + 1) % 3;
        _repeatIcon.Glyph = _loop switch { 1 => "\uE8EE", 2 => "\uE8ED", _ => "\uF5E7" };
        _repeatIcon.Foreground = _loop == 0 ? null : Accent;
        Label(_repeat, _loop switch { 1 => "重复播放全部", 2 => "重复播放单个", _ => "重复播放已关闭" });
    }

    private bool Advance(int direction)
    {
        if (_files.Length == 0 || CurrentFile == null) return false;
        // Both the system media key and the transport button return to
        // the start first. A second press selects the previous item.
        if (direction < 0 && _player is { Loaded: true, Duration: > 0, Position: >= 3 } && _seek.Value >= 3)
        {
            _seek.Value = 0;
            RevealControls();
            return true;
        }
        var next = _index + direction;
        if (_random && _files.Length > 1)
        {
            var stack = direction > 0 ? _shuffled : _played;
            if (direction > 0 && stack.Count == 0 && _loop == 1) ShuffleRemaining();
            if (!stack.TryPop(out next)) return false;
            (direction > 0 ? _played : _shuffled).Push(_index);
        }
        else if (_loop == 1) next = (next + _files.Length) % _files.Length;
        if (next < 0 || next >= _files.Length) return false;
        StartAt(next, _playingView, advance: true);
        return true;
    }

    private void Ended()
    {
        if (_loop == 2) _player?.SetPaused(false);
        else if (!Advance(1))
        {
            SavePosition();
            RevealControls();
        }
    }

    private void PlayPause()
    {
        if (CurrentFile == null && _files.Length > 0) { Accept(_files); return; }
        if (_player?.Loaded != true) return;
        _player.TogglePause();
        RevealControls();
    }

    private void Jump(int seconds)
    {
        if (_player is not { Loaded: true, Duration: > 0 } p) return;
        _seek.Value = Math.Clamp(_seek.Value + seconds, 0, p.Duration);
        RevealControls();
    }

    private void Mute()
    {
        _muted = !_muted;
        _player?.SetMuted(_muted);
        _muteIcon.Glyph = _muted ? "\uE74F" : "\uE767";
        RevealControls();
    }

    private void SetVolume(double value)
    {
        if (_muted) Mute();
        _player?.SetVolume(value);
        if (_player == null) _muteIcon.Glyph = value <= 0 ? "\uE74F" : "\uE767";
        RevealControls();
    }

    private void ToggleFullScreen()
    {
        if (CurrentFile != null) SetFullScreen(!_full);
    }

    private void SetFullScreen(bool enabled)
    {
        if (_mini) MiniMode();
        if (enabled && !_playingView) ShowVideo(true);
        RevealControls();
        AppWindow.SetPresenter(enabled ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        _full = enabled;
        _fullIcon.Glyph = enabled ? "\uE73F" : "\uE740";
        Label(_screen, enabled ? "退出全屏  Esc" : "全屏  F11");
        RevealControls();
    }

    private void MiniMode()
    {
        if (_full) SetFullScreen(false);
        if (!_playingView && CurrentFile != null) ShowVideo(true);
        OpenPanel(PanelKind.None);
        RevealControls();
        try
        {
            AppWindow.SetPresenter(_mini ? AppWindowPresenterKind.Default : AppWindowPresenterKind.CompactOverlay);
            _mini = !_mini;
            _miniIcon.Glyph = _mini ? "\uEE47" : "\uEE49";
            Label(_compact, _mini ? "退出迷你播放器" : "迷你播放器");
        }
        catch (Exception) { Notify("此设备不支持迷你播放器。", true); }
        FitTransport();
    }

    [DllImport("user32")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private bool _captionHidden, _seeking, _activeWindow = true;

    private void RevealControls()
    {
        _hideControlsAt = Environment.TickCount64 + 2700;
        _collapseAt = 0;
        if (_captionHidden)
        {
            try
            {
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
                _captionHidden = false;
            }
            catch (Exception) { /* Retry when the window's presenter finishes changing. */ }
        }
        _titleBar.Visibility = _full ? Collapsed : Visibility.Visible;
        _transport.Visibility = Visibility.Visible;
        _titleBar.Opacity = _transport.Opacity = 1;
    }

    private void UpdateChrome(long now)
    {
        if (!_playingView) return;
        if (GetCursorPos(out var point) && _cursor != point)
        {
            _cursor = point;
            var origin = AppWindow.Position;
            var size = AppWindow.Size;
            if (point.X >= origin.X && point.X < origin.X + size.Width &&
                point.Y >= origin.Y && point.Y < origin.Y + size.Height)
                RevealControls();
        }
        if (_selected != PanelKind.None || _overControls || _notice.IsOpen || !_activeWindow || _seeking ||
            _picking || _flyouts.ContainsValue(true) || _seek.PointerCaptures is { Count: > 0 } ||
            _player is not { Loaded: true, Paused: false, Ended: false, Width: > 0, Height: > 0 })
        {
            if (_collapseAt != 0 || _transport.Visibility == Collapsed) RevealControls();
            return;
        }
        if (_collapseAt > 0 && now >= _collapseAt)
        {
            _collapseAt = 0;
            _transport.Visibility = Collapsed;
            // The native caption buttons occupy a different window layer from mpv.
            // Only reclaim that row when Windows also hides its caption controls.
            if (!_full)
            {
                try
                {
                    AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
                    _captionHidden = AppWindow.TitleBar.PreferredHeightOption == TitleBarHeightOption.Collapsed;
                }
                catch (Exception) { _captionHidden = false; }
            }
            if (_full || _captionHidden) _titleBar.Visibility = Collapsed;
            else _titleBar.Opacity = 1;
        }
        if (_transport.Visibility == Collapsed || _collapseAt > 0 || now < _hideControlsAt) return;
        var fade = _accessibility.AnimationsEnabled ? 167 : 0;
        _titleBar.OpacityTransition = fade == 0 ? null : new ScalarTransition { Duration = TimeSpan.FromMilliseconds(fade) };
        _transport.OpacityTransition = fade == 0 ? null : new ScalarTransition { Duration = TimeSpan.FromMilliseconds(fade) };
        _titleBar.Opacity = _transport.Opacity = 0;
        _collapseAt = now + fade;
    }
}
