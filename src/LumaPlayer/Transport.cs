using Luma.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Runtime.InteropServices;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;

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
    private readonly TextBlock _pictureIndex = Text("", 14, true);
    private readonly Slider _seek = new() { StepFrequency = .1 };
    private readonly FrameworkElement _playIcon = TransportIcon(FluentPaths.Play, "\uF5B0", 18, 19.5);
    private readonly FrameworkElement _pauseIcon = TransportIcon(FluentPaths.Pause, "\uF8AE", 19, 19.5);
    private readonly FontIcon _fullIcon = Icon("\uE740");
    private readonly FontIcon _miniIcon = Icon("\uEE49");
    private readonly FontIcon _repeatIcon = Icon("\uF5E7");
    private readonly FontIcon _shuffleIcon = Icon("\uE8B1");
    private readonly FrameworkElement _shuffleOff = TransportIcon(FluentPaths.ShuffleOff, "\uE8B1", 16, 16);
    private readonly Border _playCore = new()
    {
        Width = 42, Height = 42, CornerRadius = new(21), UseLayoutRounding = false,
        HorizontalAlignment = H.Center, VerticalAlignment = V.Center
    };
    private readonly Border _playFeedback = new()
    {
        Width = 42, Height = 42, CornerRadius = new(21), UseLayoutRounding = false,
        HorizontalAlignment = H.Center, VerticalAlignment = V.Center,
        IsHitTestVisible = false, Background = Clear
    };
    private readonly Ellipse _ring = new()
    {
        Width = 50, Height = 50, StrokeThickness = 4, UseLayoutRounding = false, IsHitTestVisible = false
    };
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
    private bool _updating, _random, _overControls;
    private int _loop;
    private string _playAction = Pick("Play", "播放");
    private readonly SeekGesture _scrub = new();
    private long _holdSeekUntil;
    private System.Drawing.Point? _cursor;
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
        // The custom paths do not inherit the button template's foreground.
        // Match WinUI's primary, secondary (pressed), and disabled text brushes.
        var normal = Brush(dark ? 0xFFFFFFFF : 0xE4000000);
        var pressed = Brush(dark ? 0xC5FFFFFF : 0x9E000000);
        var disabled = Brush(dark ? 0x5DFFFFFFu : 0x5C000000u);
        void Paint(object element, Button button)
        {
            if (element is Microsoft.UI.Xaml.Shapes.Path shape)
                shape.Fill = !button.IsEnabled ? disabled : button.IsPressed ? pressed : normal;
        }
        Paint(_playIcon, _play);
        Paint(_pauseIcon, _play);
        Paint(_shuffleOff, _shuffle);
        foreach (var button in new[] { _previous, _next, _backTen, _forwardThirty, _caption })
            Paint(button.Content, button);
        UpdatePlayFeedback();
    }

    private void UpdatePlayFeedback()
    {
        // Keep feedback inside the ring without changing its hit area.
        bool dark = _playingView || _root.ActualTheme == ElementTheme.Dark;
        if (_accessibility.AnimationsEnabled)
            _playFeedback.BackgroundTransition ??= new BrushTransition { Duration = TimeSpan.FromMilliseconds(83) };
        else _playFeedback.BackgroundTransition = null;
        _playFeedback.Background = !_play.IsEnabled ? Clear
            : _play.IsPressed ? Brush(dark ? 0x0AFFFFFFu : 0x06000000u)
            : _play.IsPointerOver ? Brush(dark ? 0x0FFFFFFFu : 0x09000000u) : Clear;
    }

    private void StyleTransportButton(Button button)
    {
        // Use the low-contrast toolbar fill for hover. Keep a single WinUI
        // transition so leaving partway through a fade reverses it in place.
        if (Application.Current.Resources.TryGetValue("SubtleButtonStyle", out var resource) && resource is Style style)
        {
            button.Style = style;
            button.ClearValue(Control.BackgroundProperty);
        }
        button.Loaded += (_, _) =>
        {
            if (VisualTreeHelper.GetChildrenCount(button) > 0 &&
                VisualTreeHelper.GetChild(button, 0) is ContentPresenter presenter)
                presenter.BackgroundTransition = _accessibility.AnimationsEnabled && !_captionAccessibility.HighContrast
                    ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(167) } : null;
        };
    }

    private void SetupTransport()
    {
        _stage.Place(_audio);
        _audioTitle.HorizontalAlignment = _audioDetail.HorizontalAlignment = H.Center;
        _audio.Place(AudioContent());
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
        actions.Margin = new(NowInset, 0, NowInset, 0);
        actions.Place(_nowSlot);
        _nowButton = _nowSlot.Place(NowPlayingButton());

        _shuffleIcon.Foreground = Accent;
        _shuffle = ButtonOf(_shuffleOff, Pick("Shuffle", "随机播放"), Shuffle);
        _previous = ButtonOf(TransportIcon(FluentPaths.Previous, "\uE892"), Pick("Previous", "上一个"), () => Advance(-1));
        _next = ButtonOf(TransportIcon(FluentPaths.Next, "\uE893"), Pick("Next", "下一个"), () => Advance(1));
        _backTen = ButtonOf(TransportIcon(FluentPaths.Back10, "\uED3C"), Pick("Skip back 10 seconds", "后退 10 秒"), () => Jump(-10));
        _forwardThirty = ButtonOf(TransportIcon(FluentPaths.Forward30, "\uED3D"), Pick("Skip forward 30 seconds", "快进 30 秒"), () => Jump(30));
        _repeat = ButtonOf(_repeatIcon, Pick("Repeat off", "重复播放已关闭"), CycleRepeat);
        // Draw one vector stroke above the disc. Rounding the button template
        // too would clip the already antialiased edge at fractional DPI.
        _playIcon.UseLayoutRounding = _pauseIcon.UseLayoutRounding = false;
        _playIcon.Margin = new(2, 0, 0, 0);
        _playCore.Child = _playIcon;
        var face = new Grid
        {
            Width = 50, Height = 50, UseLayoutRounding = false,
            Children = { _playCore, _playFeedback, _ring }
        };
        _play = ButtonOf(face, Pick("Play  Space", "播放  空格"), PlayPause, 50, 50);
        _play.CornerRadius = new(0);
        // Keep hover and press highlights on the inner disc only.
        _play.Resources["ButtonBackgroundPointerOver"] = Clear;
        _play.Resources["ButtonBackgroundPressed"] = Clear;
        _play.RegisterPropertyChangedCallback(ButtonBase.IsPointerOverProperty, (_, _) => UpdatePlayFeedback());
        _pictureIndex.MaxWidth = 112;
        _center = Row(8, _shuffle, _previous, _backTen, _play, _pictureIndex, _forwardThirty, _next, _repeat);
        actions.Place(_center, 1);

        const string captions = "M2 0H14Q16 0 16 2V10Q16 12 14 12H2Q0 12 0 10V2Q0 0 2 0Z " +
            "M2 1Q1 1 1 2V10Q1 11 2 11H14Q15 11 15 10V2Q15 1 14 1Z " +
            "M2 7H9V8H2Z M10 7H14V8H10Z M2 9H6V10H2Z M7 9H14V10H7Z";
        _caption = ButtonOf(TransportIcon(captions, "\uED1F", 16, 12), Pick("Languages and captions", "语言和字幕"), () => { });
        _volumeButton = ButtonOf(_muteIcon, Pick("Volume", "音量"), () => { });
        _screen = ButtonOf(_fullIcon, Pick("Full screen  F11", "全屏  F11"), ToggleFullScreen);
        _compact = ButtonOf(_miniIcon, Pick("Mini player", "最小播放器"), MiniMode);
        _more = Tool("\uE712", Pick("More options", "更多选项"), () => { });
        _right = Row(8, _caption, _volumeButton, _screen, _compact, _more);
        foreach (var control in _right.Children.Concat(_center.Children).OfType<Button>())
        {
            if (control != _play)
            {
                control.Width = control.Height = 36;
                StyleTransportButton(control);
            }
            control.HorizontalContentAlignment = H.Center;
            control.VerticalContentAlignment = V.Center;
            control.IsEnabledChanged += (_, _) => UpdateTransportInk();
        }
        foreach (var button in new[] { _play, _shuffle, _previous, _next, _backTen, _forwardThirty, _caption })
            button.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (_, _) => UpdateTransportInk());
        AutomationProperties.SetAcceleratorKey(_shuffle, "Ctrl+H");
        AutomationProperties.SetAcceleratorKey(_previous, "Ctrl+B");
        AutomationProperties.SetAcceleratorKey(_next, "Ctrl+F");
        AutomationProperties.SetAcceleratorKey(_backTen, Pick("Ctrl+Left", "Ctrl+向左键"));
        AutomationProperties.SetAcceleratorKey(_forwardThirty, Pick("Ctrl+Right", "Ctrl+向右键"));
        AutomationProperties.SetAcceleratorKey(_repeat, "Ctrl+T");
        AutomationProperties.SetAcceleratorKey(_play, "Ctrl+P");
        AutomationProperties.SetAcceleratorKey(_caption, "Ctrl+L");
        AutomationProperties.SetAcceleratorKey(_compact, "Ctrl+M");
        AutomationProperties.SetAutomationId(_caption, "TransportCaptions");
        AutomationProperties.SetAutomationId(_screen, "TransportFullscreen");
        AutomationProperties.SetAutomationId(_compact, "TransportMini");
        AutomationProperties.SetAutomationId(_more, "TransportMore");
        _right.HorizontalAlignment = H.Right;
        actions.Place(_right, 2);
        SetupVolume();
        InstallFlyout(_more, DynamicMenu(menu => MoreCommands(menu, false)));
        InstallFlyout(_caption, CaptionMenu());
        var context = DynamicMenu(menu => MoreCommands(menu, true));
        TrackPopup(context);
        _stage.ContextFlyout = context;

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_seek, Pick("Seek", "定位"));
        _seek.ThumbToolTipValueConverter = new SeekTime();
        _seek.IsThumbToolTipEnabled = true;
        _seek.ValueChanged += (_, _) =>
        {
            if (_updating || _stillImage || _player is not { CanSeek: true } p) return;
            _position.Text = Clock(_seek.Value);
            if (_scrub.Active) _scrub.Move(_seek.Value);
            else CommitSeek(p, _seek.Value);
        };
        // Slider thumbs handle these routed events themselves. Keep the transport present
        // even when a pointer captured by the thumb leaves the control bounds.
        _seek.AddHandler(UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => _scrub.Begin(Environment.TickCount64)), true);
        foreach (var ended in new[] { UIElement.PointerReleasedEvent, UIElement.PointerCaptureLostEvent, UIElement.PointerCanceledEvent })
            _seek.AddHandler(ended, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => FinishScrub()), true);
        _transport.PointerEntered += (_, _) => _overControls = true;
        _transport.PointerExited += (_, _) => _overControls = false;
        _titleBar.PointerEntered += (_, _) => _overControls = true;
        _titleBar.PointerExited += (_, _) => _overControls = false;
        _transport.RenderTransform = _footerSlide;
        _titleBar.RenderTransform = _headerSlide;
        _root.AddHandler(UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, args) =>
        {
            if (_playingView && args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
                CheckMouseMovement();
        }), true);
        IdleTransport();
    }

    private void InstallFlyout(Button button, FlyoutBase flyout)
    {
        flyout.ShouldConstrainToRootBounds = false;
        button.Flyout = flyout;
        _flyouts[button] = false;
        flyout.Opening += (_, _) => RevealControls();
        flyout.Opened += (_, _) => _flyouts[button] = true;
        flyout.Closed += (_, _) => { _flyouts[button] = false; RevealControls(); };
    }

    private void FitTransport()
    {
        var width = _layout?.Transport ?? 0;
        bool active = CurrentFile != null;
        static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Collapsed;
        _timeline.Margin = active ? new(14, 0, 14, 0) : new(16, 0, 16, 0);
        _timeline.Visibility = _play.Visibility = VisibleIf(!_stillImage);
        _transport.RowDefinitions[0].Height = new GridLength(_stillImage ? 0 : 32);
        _transport.Height = (_mini ? 90 : 117) - (_stillImage ? 32 : 0);
        _pictureIndex.Visibility = VisibleIf(_stillImage);
        if (_stillImage) _pictureIndex.Text = $"{_index + 1} / {_files.Length}";
        FitNowPlaying(width);
        _shuffle.Visibility = _repeat.Visibility = VisibleIf(!_stillImage && width >= 620);
        _previous.Visibility = _next.Visibility = VisibleIf(_stillImage || width >= 390);
        _backTen.Visibility = _forwardThirty.Visibility = VisibleIf(!_stillImage && active && _playingView && width >= 740);
        var tight = active && width < 1000;
        _play.Margin = new(tight ? -3 : 0, 0, tight ? -3 : 0, 0);
        _backTen.Margin = _forwardThirty.Margin = new(tight ? -4 : 0, 0, tight ? -4 : 0, 0);
        _caption.Visibility = VisibleIf(!_stillImage && active && width >= 830);
        _volumeButton.Visibility = VisibleIf(!_stillImage && width >= 490);
        _screen.Visibility = VisibleIf(width >= 580);
        _compact.Visibility = VisibleIf(_mini || width >= 680);
        _right.Spacing = _center.Spacing = width < 740 ? 2 : 8;
        _compact.IsEnabled = active || _mini;
        _screen.IsEnabled = active || _full;
        _play.IsEnabled = !_stillImage && (active ? _player?.Loaded == true : _files.Length > 0);
        _shuffle.IsEnabled = _files.Length > 0;
        if (_random) _shuffle.Content = _shuffle.IsEnabled ? _shuffleIcon : _shuffleOff;
        _back.IsEnabled = _playingView || _trail.Count > 0;
    }

    private void IdleTransport()
    {
        _updating = true;
        UpdateSegmentButton(null);
        _nowPlaying.Text = _duration.Text = "";
        _playCore.Child = _playIcon;
        _playAction = Pick("Play", "播放");
        Label(_play, Pick("Play  Space", "播放  空格"));
        _seek.Value = 0;
        ResetSeek();
        _position.Text = Clock(0);
        _ring.Stroke = Brush(0x31AAAAAA);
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
            UpdateSegmentButton(p.Loaded ? p.Segment : null);
            _previous.IsEnabled = !_pictureFile && p.CanSeek && p.Position >= 3 ||
                (_random ? _played.Count > 0 : _index > 0 || _loop == 1 && _files.Length > 1);
            _next.IsEnabled = _random && _shuffled.Count > 0 || !_random && _index + 1 < _files.Length ||
                _loop == 1 && _files.Length > 1;
            if (_stillImage)
            {
                _play.IsEnabled = _seek.IsEnabled = false;
                ResetSeek();
                return;
            }
            _play.IsEnabled = p.Loaded;
            if (p.Loaded) PrepareCaptionMenu(p);
            if (p.Loaded && _ring.Stroke != _gradient) _ring.Stroke = _gradient;
            _seek.IsEnabled = _backTen.IsEnabled = _forwardThirty.IsEnabled = p.CanSeek;
            // Consume the newest drag position only when mpv can take it.
            // Otherwise a stationary thumb could stay on a stale preview.
            if (_scrub.Active && p.CanPreviewSeek && !MpvPlayer.IsWebMedia(CurrentFile) &&
                _scrub.TakePreview(now) is double preview && preview < p.Duration)
            {
                if (_scrub.PauseForPreview(p.Paused)) p.SetPaused(true);
                p.PreviewSeek(preview);
            }
            if (!_scrub.Active && (now >= _holdSeekUntil || !p.ExactSeekPending))
            {
                _seek.Maximum = p.CanSeek ? Math.Max(p.Duration, .1) : 1;
                _seek.Value = p.CanSeek ? Math.Clamp(p.Position, 0, _seek.Maximum) : 0;
                _position.Text = Clock(p.Position);
            }
            _duration.Text = Clock(p.Duration);
            SyncVolume(p, now);
            var glyph = p.DisplayPaused ? _playIcon : _pauseIcon;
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
                            From = .25, To = 1, Duration = TimeSpan.FromMilliseconds(83),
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
            var action = p.Ended ? Pick("Replay", "重新播放") : p.DisplayPaused ? Pick("Play", "播放") : Pick("Pause", "暂停");
            if (_playAction != action)
            {
                _playAction = action;
                Label(_play, action + Pick("  Space", "  空格"));
            }
        }
        finally { _updating = false; }
    }

    private void Shuffle()
    {
        _random = !_random;
        _shuffle.Content = _random ? _shuffleIcon : _shuffleOff;
        Label(_shuffle, _random ? Pick("Turn shuffle off", "关闭随机播放") : Pick("Shuffle", "随机播放"));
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
        if (_player?.Segment.A != null) { ClearSegment(); return; }
        _loop = (_loop + 1) % 3;
        UpdateRepeatButton();
    }

    private void UpdateRepeatButton()
    {
        _repeatIcon.Glyph = _loop switch { 1 => "\uE8EE", 2 => "\uE8ED", _ => "\uF5E7" };
        if (_loop == 0) _repeatIcon.ClearValue(IconElement.ForegroundProperty);
        else _repeatIcon.Foreground = Accent;
        Label(_repeat, _loop switch { 1 => Pick("Repeat all", "重复播放全部"), 2 => Pick("Repeat one", "重复播放单个"), _ => Pick("Repeat off", "重复播放已关闭") });
    }

    private bool Advance(int direction)
    {
        if (_files.Length == 0 || CurrentFile == null) return false;
        // Both the system media key and the transport button return to
        // the start first. A second press selects the previous item.
        if (!_pictureFile && direction < 0 && _player is { CanSeek: true, Position: >= 3 } && _seek.Value >= 3)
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
        if (_pictureFile && _player?.IsStillImage == true) return;
        if (_scrub.DeferEnd()) return;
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
        if (_stillImage || _player?.Loaded != true) return;
        FinishScrub();
        _player.TogglePause();
        RevealControls();
    }

    private void ResetSeek()
    {
        _scrub.Finish();
        _holdSeekUntil = 0;
    }

    private void FinishScrub()
    {
        if (!_scrub.Active) return;
        bool resume = _scrub.ResumeOnRelease;
        var (target, atEnd) = _scrub.Finish();
        if (_player is { CanSeek: true } p && target is double seconds && (!atEnd || seconds < p.Duration))
        {
            CommitSeek(p, seconds);
            if (resume || atEnd) p.SetPaused(false);
        }
        else if (atEnd) Ended();
        RevealControls();
    }

    private void CommitSeek(MpvPlayer p, double target)
    {
        // Hold the readout briefly so an older time-pos event cannot pull
        // the thumb back while the decoder is preparing the requested frame.
        _holdSeekUntil = Environment.TickCount64 + 3000;
        _timelineAt = 0;
        p.Seek(target);
    }

    private void ShowSeekTarget(MpvPlayer p, double target)
    {
        _updating = true;
        try
        {
            _seek.Maximum = Math.Max(p.Duration, .1);
            _seek.Value = target;
            _position.Text = Clock(target);
        }
        finally { _updating = false; }
    }

    private void Jump(int seconds)
    {
        if (_stillImage) { Advance(Math.Sign(seconds)); return; }
        if (_player is not { CanSeek: true } p) return;
        _seek.Value = Math.Clamp(_seek.Value + seconds, 0, p.Duration);
        RevealControls();
    }

    private void ToggleFullScreen()
    {
        if (CurrentFile != null || _full) SetFullScreen(!_full);
    }

    private void SetFullScreen(bool enabled)
    {
        if (_mini) MiniMode();
        if (enabled && !_playingView) ShowVideo(true);
        RevealControls();
        AppWindow.SetPresenter(enabled ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        _full = enabled;
        _fullIcon.Glyph = enabled ? "\uE73F" : "\uE740";
        Label(_screen, enabled ? Pick("Exit full screen  Esc", "退出全屏  Esc") : Pick("Full screen  F11", "全屏  F11"));
        RevealControls();
    }

    private void MiniMode()
    {
        if (_full) SetFullScreen(false);
        if (!_playingView && CurrentFile != null) ShowVideo(true);
        RevealControls();
        try
        {
            AppWindow.SetPresenter(_mini ? AppWindowPresenterKind.Default : AppWindowPresenterKind.CompactOverlay);
            _mini = !_mini;
            _miniIcon.Glyph = _mini ? "\uEE47" : "\uEE49";
            Label(_compact, _mini ? Pick("Exit mini player", "退出最小播放器") : Pick("Mini player", "最小播放器"));
        }
        catch (Exception) { Notify(Pick("This device doesn't support the mini player.", "此设备不支持最小播放器。"), true); }
        FitTransport();
    }

    [DllImport("user32")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private bool _captionHidden;

    private readonly ChromeMotion _motion = new();
    private readonly System.Diagnostics.Stopwatch _chromeClock = System.Diagnostics.Stopwatch.StartNew();
    private readonly TranslateTransform _footerSlide = new(), _headerSlide = new();
    private bool _renderingChrome;
    private Storyboard? _slide;

    private void RevealControls()
    {
        if (_closing) return;
        _hideControlsAt = Environment.TickCount64 + 3000;
        if (_captionHidden && !_customCaptions)
        {
            try
            {
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
                _captionHidden = false;
            }
            catch (Exception) { /* Retry when the presenter finishes changing. */ }
        }
        _titleBar.Visibility = _full ? Collapsed : Visibility.Visible;
        if (!_motion.Visible || (!_playingView && _motion.Running)) AnimateChrome(true);
    }

    private void AnimateChrome(bool visible)
    {
        // Keep both rows measured. An opacity or transform change must never
        // result in a second layout pass that changes the video aspect ratio.
        var now = _chromeClock.ElapsedMilliseconds;
        _motion.Tick(now);
        _motion.Target(visible, now, _playingView && _accessibility.AnimationsEnabled);
        StopSlide();
        UpdateSnapRegion();
        _transport.IsHitTestVisible = _titleBar.IsHitTestVisible = visible;
        if (!_motion.Running) { DrawChrome(); return; }
        BeginSlide();
        if (visible) MoveVideo();
        StartChromeRendering();
    }

    // Translation and opacity can run on the compositor independently of
    // XAML layout, mpv polling and subtitle updates. Both rows use the same
    // timeline, including when movement reverses during auto-hide.
    private void BeginSlide()
    {
        var slide = new Storyboard();
        var duration = TimeSpan.FromMilliseconds(_motion.DurationMs);
        double level = _motion.Level, end = _motion.Visible ? 1 : 0;
        void Animate(DependencyObject target, string property, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from, To = to, Duration = duration,
                EasingFunction = new CubicEase { EasingMode = _motion.Visible ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            slide.Children.Add(animation);
        }
        Animate(_titleBar, "Opacity", level, end);
        Animate(_transport, "Opacity", level, end);
        Animate(_headerSlide, "Y", _titleBar.ActualHeight * (level - 1), _titleBar.ActualHeight * (end - 1));
        Animate(_footerSlide, "Y", _transport.ActualHeight * (1 - level), _transport.ActualHeight * (1 - end));
        try
        {
            slide.Begin();
            _slide = slide;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            // DrawChrome also handles Windows sessions without independent animations.
            StartupLog.Mark($"Chrome animation fallback {e.HResult:X8}");
        }
    }

    private void StopSlide()
    {
        _slide?.Stop();
        _slide = null;
    }

    private void StartChromeRendering()
    {
        if (_renderingChrome) return;
        _renderingChrome = true;
        CompositionTarget.Rendering += RenderChrome;
    }

    private void RenderChrome(object? sender, object args)
    {
        _videoLayoutPending = false;
        long now = _chromeClock.ElapsedMilliseconds;
        if (_accessibility.AnimationsEnabled) _motion.Tick(now);
        else _motion.Target(_motion.Visible, now, animate: false);
        DrawChrome();
    }

    private void StopChromeAnimation()
    {
        StopSlide();
        if (!_renderingChrome) return;
        CompositionTarget.Rendering -= RenderChrome;
        _renderingChrome = false;
    }

    private void DrawChrome()
    {
        if (!_motion.Running && !_videoLayoutPending) StopChromeAnimation();
        var level = _motion.Level;
        if (!_motion.Running) UpdateSnapRegion();
        if (level == 0 && !_full && !_customCaptions && !_captionHidden)
        {
            try
            {
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
                _captionHidden = AppWindow.TitleBar.PreferredHeightOption == TitleBarHeightOption.Collapsed;
            }
            catch (Exception) { _captionHidden = false; }
        }
        if (_slide == null || !_motion.Running)
        {
            var scale = _root.XamlRoot?.RasterizationScale ?? 1;
            _footerSlide.Y = VideoLayout.Slide(_transport.ActualHeight, scale, level);
            _headerSlide.Y = -VideoLayout.Slide(_titleBar.ActualHeight, scale, level);
            _titleBar.Opacity = _transport.Opacity = level;
        }
        MoveVideo();
    }

    private void CheckMouseMovement()
    {
        // Moving the clip can synthesize PointerMoved without moving the
        // mouse. Another window can also cover part or all of this player.
        if (StartupLog.Diagnostic || !GetCursorPos(out var point) || _cursor == point) return;
        _cursor = point;
        var hit = WindowFromPoint(point);
        if (hit == _hwnd || hit != 0 && IsChild(_hwnd, hit)) RevealControls();
    }

    private void UpdateChrome(long now)
    {
        if (!_playingView) return;
        // Native video and caption buttons can consume pointer messages.
        CheckMouseMovement();
        if (_overControls || (_motion.Visible && _overCaption) || _notice.IsOpen || _scrub.Active ||
            _picking || _modal || _flyouts.ContainsValue(true) || _otherFlyouts > 0 ||
            _seek.PointerCaptures is { Count: > 0 } ||
            _player is not { Loaded: true, Width: > 0, Height: > 0 } ||
            !_stillImage && (_player.Paused || _player.Ended))
        {
            if (!_motion.Visible) RevealControls();
            _hideControlsAt = now + 3000;
            return;
        }
        if (_motion.Visible && now >= _hideControlsAt) AnimateChrome(false);
    }
}
