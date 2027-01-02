using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media.Animation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Grid _notifications = new();
    private readonly Border _resumeNotice = new()
    {
        HorizontalAlignment = H.Center, Margin = new(12, 8, 12, 8), Padding = new(12, 8, 12, 8),
        Background = Brush(0xEA242424), CornerRadius = new(6), RequestedTheme = ElementTheme.Dark,
        IsHitTestVisible = false, Visibility = Collapsed
    };
    private readonly TextBlock _resumeLabel = Text("");
    private double _resumeFrom;
    private Storyboard? _resumeFade;
    private bool NoticeVisible => _notice.IsOpen || _resumeNotice.Visibility == Visibility.Visible;

    private void SetupResumeNotice()
    {
        // Keep the update actions still when temporary feedback fades out.
        _notifications.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _notifications.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var info = Icon("\uE946", 16);
        info.Foreground = Accent;
        _resumeNotice.Child = Row(8, info, _resumeLabel);
        AutomationProperties.SetLiveSetting(_resumeLabel, AutomationLiveSetting.Polite);
        _notifications.Place(_resumeNotice, row: 1);
    }

    private void ShowResumeNotice(double seconds)
    {
        DismissResumeNotice();
        if (_notice.IsOpen || !_playingView) return;
        _resumeLabel.Text = Pick($"Resumed at {Clock(seconds)}", $"已从 {Clock(seconds)} 继续播放");
        _resumeNotice.Visibility = Visibility.Visible;
        var fade = _resumeFade = new Storyboard();
        var opacity = new DoubleAnimation
        {
            BeginTime = TimeSpan.FromSeconds(2), From = 1, To = 0,
            Duration = TimeSpan.FromMilliseconds(_accessibility.AnimationsEnabled ? 160 : 0)
        };
        Storyboard.SetTarget(opacity, _resumeNotice);
        Storyboard.SetTargetProperty(opacity, "Opacity");
        fade.Children.Add(opacity);
        fade.Completed += (_, _) => { if (_resumeFade == fade) DismissResumeNotice(); };
        fade.Begin();
    }

    private void DismissResumeNotice()
    {
        _resumeFrom = 0;
        _resumeNotice.Visibility = Collapsed;
        _resumeFade?.Stop();
        _resumeFade = null;
    }
}
