using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Slider _volume = new()
    {
        Minimum = 0, Maximum = 100, Value = MpvPlayer.DefaultVolume, StepFrequency = 1,
        Height = 32, Width = 182, VerticalAlignment = V.Center,
        IsThumbToolTipEnabled = false
    };
    private readonly FontIcon _muteIcon = Icon(VolumeDisplay.Glyph(MpvPlayer.DefaultVolume, false));
    private readonly FontIcon _popupSpeaker = Icon(VolumeDisplay.Glyph(MpvPlayer.DefaultVolume, false));
    private readonly TextBlock _volumeValue = Text(MpvPlayer.DefaultVolume.ToString(), 12);
    // The level's last digit leaves about one DIP of blank space in its advance.
    private const double VolumeDigitBearing = 1;
    private Button _muteButton = null!;
    private bool _muted, _syncingVolume;
    private double _lastAudible = MpvPlayer.DefaultVolume;
    private long _volumeDue;
    private string MuteAction => _muted || _volume.Value <= 0 ? Pick("Unmute", "取消静音") : Pick("Mute", "静音");

    private void SetupVolume()
    {
        // A stretched WinUI Slider grows beyond its 32 DIP template, but the
        // track stays at the top. Give it its measured height and center the
        // three controls independently within the same 42 DIP row.
        // Mirror the two end cells around the slider. Align the last digit
        // with the opposite edge of the 16 DIP speaker, even for one digit.
        const double end = 36;
        var row = Columns(end, 6, 182, 6, end);
        row.Height = 42;
        _muteButton = row.Place(SubtleButton(_popupSpeaker, MuteAction, Mute, end, 42));
        _muteButton.HorizontalContentAlignment = H.Center;
        _muteButton.VerticalContentAlignment = V.Center;
        row.Place(_volume, 2);
        row.Place(_volumeValue, 4);
        _volumeValue.HorizontalAlignment = H.Right;
        _volumeValue.Margin = new(0, 0, (end - _popupSpeaker.FontSize) / 2 - VolumeDigitBearing, 0);
        _volumeValue.TextTrimming = TextTrimming.None;
        AutomationProperties.SetAutomationId(_volumeButton, "TransportVolume");
        AutomationProperties.SetAutomationId(_muteButton, "VolumeMute");
        AutomationProperties.SetAutomationId(_volume, "VolumeSlider");
        AutomationProperties.SetAutomationId(_volumeValue, "VolumeValue");
        AutomationProperties.SetAcceleratorKey(_muteButton, "Ctrl+0");
        AutomationProperties.SetName(_volume, Pick("Volume", "音量"));
        // Keep WinUI's acrylic, contrast-aware stroke and rounded Border template.
        // Only the inset and the Windows 11 overlay radius are specific here.
        var style = new Style(typeof(FlyoutPresenter));
        if (Application.Current.Resources.TryGetValue("DefaultFlyoutPresenterStyle", out var resource)
            && resource is Style theme)
            style.BasedOn = theme;
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
        InstallFlyout(_volumeButton, WithMotion(new Flyout
        {
            Content = row, FlyoutPresenterStyle = style, Placement = FlyoutPlacementMode.Top
        }));
        _volume.ValueChanged += (_, _) =>
        {
            if (!_syncingVolume) SetVolume(_volume.Value);
        };
    }

    private void DisplayVolume(double value, bool muted)
    {
        _syncingVolume = true;
        try { _volume.Value = value; }
        finally { _syncingVolume = false; }
        _muted = muted;
        if (value > 0) _lastAudible = value;
        _volumeValue.Text = $"{value:0}";
        _muteIcon.Glyph = _popupSpeaker.Glyph = VolumeDisplay.Glyph(value, muted);
        Label(_muteButton, MuteAction);
    }

    private void SyncVolume(MpvPlayer player, long now)
    {
        // mpv acknowledges volume and mute independently. Don't overwrite a
        // gesture with the previous poll's state while those replies arrive.
        if (now < _volumeDue || _volume.PointerCaptures is { Count: > 0 }) return;
        double value = Math.Clamp(player.Volume, 0, 100);
        if (_muted != player.Muted || Math.Abs(value - _volume.Value) > .001)
            DisplayVolume(value, player.Muted);
    }

    private void Mute()
    {
        if (_stillImage) return;
        if (_volume.Value <= 0)
        {
            SetVolume(_lastAudible);
            return;
        }
        _volumeDue = Environment.TickCount64 + 250;
        DisplayVolume(_volume.Value, !_muted);
        _player?.SetMuted(_muted);
        RevealControls();
    }

    private void SetVolume(double value)
    {
        if (_stillImage) return;
        _volumeDue = Environment.TickCount64 + 250;
        value = Math.Clamp(value, 0, 100);
        if (_muted) _player?.SetMuted(false);
        DisplayVolume(value, false);
        _player?.SetVolume(value);
        RevealControls();
    }
}
