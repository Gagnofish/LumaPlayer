using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Grid _audio = new() { RequestedTheme = ElementTheme.Dark };
    private readonly Image _audioImage = new() { Stretch = Stretch.UniformToFill, Opacity = .72 };
    private readonly ProgressRing _progressRing = new() { Width = 36, Height = 36, HorizontalAlignment = H.Left };
    private readonly TextBlock _audioTitle = Text("", 30, true);
    private readonly TextBlock _audioDetail = Text("", 15, opacity: .8);
    private readonly TextBlock _position = Text("00:00", 12);
    private readonly TextBlock _duration = Text("00:00", 12, opacity: .7);
    private readonly Slider _seek = new() { StepFrequency = .1, IsThumbToolTipEnabled = false, Margin = new(14, 0, 14, 0) };
    private readonly Slider _volume = new() { Maximum = 100, Value = 100, Width = 104 };
    private readonly FontIcon _playIcon = Icon("\uE768", 22);
    private readonly FontIcon _muteIcon = Icon("\uE767");
    private readonly FontIcon _fullIcon = Icon("\uE740");
    private readonly TextBlock _speedText = Text("1×", 14, true);
    private Button _play = null!, _mute = null!, _previous = null!, _next = null!, _screen = null!;
    private bool _updating;
    private long _seekDue, _holdSeekUntil;
    private System.Drawing.Point _cursor;

    private void SetupTransport()
    {
        _stage.Place(_audio);
        _audio.Place(_audioImage);
        var summary = new StackPanel
        {
            Margin = new(44, 0, 44, 0), VerticalAlignment = V.Center, Spacing = 12,
            Children = { _progressRing, _audioTitle, _audioDetail }
        };
        _audio.Place(summary);
        _transport.Padding = new(20, 2, 20, 16);
        _transport.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _transport.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var timeline = _transport.Place(Columns(-1, 0, -1));
        timeline.Place(_position);
        timeline.Place(_seek, 1);
        timeline.Place(_duration, 2);

        var actions = _transport.Place(Columns(0, -1, 0), row: 1);
        _mute = ButtonOf(_muteIcon, "静音  M", Mute);
        actions.Place(Row(6, _mute, _volume, ButtonOf(_speedText, "播放速度", () => Toggle(PanelKind.Speed), 56)));
        _previous = Tool("\uE892", "上一个", () => StartAt(_index - 1));
        _next = Tool("\uE893", "下一个", () => StartAt(_index + 1));
        _play = ActionButton(_playIcon, "播放  空格", PlayPause, 52, 52);
        _play.CornerRadius = new(26);
        actions.Place(Row(6, _previous, Tool("\uEB9E", "后退 10 秒  ←", () => Jump(-10)),
            _play, Tool("\uEB9D", "前进 10 秒  →", () => Jump(10)), _next), 1);
        _screen = ButtonOf(_fullIcon, "全屏  F11", ToggleFullScreen);
        var tools = Row(4, Tool("\uEA37", "播放队列  Ctrl+L", () => Toggle(PanelKind.Queue)),
            Tool("\uE7F5", "音轨和输出设备  A", () => Toggle(PanelKind.Audio)),
            Tool("\uE7F0", "字幕  S", () => Toggle(PanelKind.Subs)), _screen);
        tools.HorizontalAlignment = H.Right;
        actions.Place(tools, 2);
        Label(_seek, "播放进度");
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
        _transport.PointerEntered += (_, _) => _overControls = true;
        _transport.PointerExited += (_, _) => _overControls = false;
    }

    private void UpdateControls(long now)
    {
        var p = _player!;
        _updating = true;
        try
        {
            _previous.IsEnabled = _index > 0;
            _next.IsEnabled = _index + 1 < _files.Length;
            _play.IsEnabled = p.Loaded;
            _seek.IsEnabled = p.Loaded && p.Duration > 0;
            if (_seekDue != 0 && now >= _seekDue)
            {
                _seekDue = 0;
                p.Seek(_seek.Value);
            }
            if (now >= _holdSeekUntil)
            {
                _seek.Maximum = Math.Max(p.Duration, .1);
                _seek.Value = Math.Clamp(p.Position, 0, _seek.Maximum);
                _position.Text = Clock(p.Position);
            }
            _duration.Text = Clock(p.Duration);
            _volume.Value = p.Volume;
            _speedText.Text = $"{p.Speed:0.##}×";
            var glyph = p.Ended ? "\uEF3B" : p.Paused ? "\uE768" : "\uE769";
            if (glyph != _playIcon.Glyph)
            {
                _playIcon.Glyph = glyph;
                Label(_play, (p.Ended ? "重新播放" : p.Paused ? "播放" : "暂停") + "  空格");
            }
            var volume = p.Muted || p.Volume <= 0 ? "\uE74F" : "\uE767";
            if (_muteIcon.Glyph != volume)
            {
                _muteIcon.Glyph = volume;
                Label(_mute, p.Muted ? "取消静音  M" : "静音  M");
            }
        }
        finally { _updating = false; }
    }

    private void PlayPause()
    {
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
        if (_player is not { Loaded: true } p) return;
        p.SetMuted(!p.Muted);
        RevealControls();
    }

    private void SetVolume(double value)
    {
        if (_player is not { Loaded: true } p) return;
        if (p.Muted) p.SetMuted(false);
        p.SetVolume(value);
        RevealControls();
    }

    private void ToggleFullScreen()
    {
        if (CurrentFile != null) SetFullScreen(!_full);
    }

    private void SetFullScreen(bool enabled)
    {
        _full = enabled;
        AppWindow.SetPresenter(enabled ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        _fullIcon.Glyph = enabled ? "\uE73F" : "\uE740";
        Label(_screen, enabled ? "退出全屏  Esc" : "全屏  F11");
        RevealControls();
    }

    [DllImport("user32")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private bool _overControls;
    private void RevealControls()
    {
        _hideControlsAt = Environment.TickCount64 + 2700;
        _titleBar.Visibility = Visibility.Visible;
        _transport.Visibility = CurrentFile == null ? Collapsed : Visibility.Visible;
    }

    private void UpdateFullScreen(long now)
    {
        if (!_full) return;
        if (GetCursorPos(out var point) && _cursor != point)
        {
            _cursor = point;
            RevealControls();
        }
        if (_selected == PanelKind.None && now >= _hideControlsAt && !_overControls &&
            !_picking && _player is { Loaded: true, Paused: false, Ended: false, Width: > 0 })
            _titleBar.Visibility = _transport.Visibility = Collapsed;
    }
}
