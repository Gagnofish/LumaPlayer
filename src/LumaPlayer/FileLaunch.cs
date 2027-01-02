using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Animation;
using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private Border? _launchCover;
    private ProgressBar? _launchProgress;
    private Storyboard? _launchFade;
    private readonly Task<string[]>? _launchFiles;
    private readonly Task<bool>? _launchEngine;
    private bool _homeOnBack;

    // Validate the selection before mapping any native code. Both steps can
    // overlap the construction of the WinUI window, even on a cold launch.
    private static async Task<bool> PrepareLaunchEngineAsync(Task<string[]> selection, CancellationToken token)
    {
        var files = await selection.ConfigureAwait(false);
        return files.Any(f => !IsSubtitle(f)) && await MpvDistribution.PrepareAsync(token).ConfigureAwait(false);
    }

    // Mica can paint its light system fallback before XAML has presented
    // even one frame. Supply the video window's color at composition level.
    private sealed partial class LaunchBackdrop : SystemBackdrop
    {
        private Windows.UI.Composition.Compositor? _compositor;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
        {
            base.OnTargetConnected(target, root);
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().EnsureSystemDispatcherQueue();
            _compositor = new Windows.UI.Composition.Compositor();
            target.SystemBackdrop = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(255, 32, 32, 32));
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            target.SystemBackdrop = null;
            _compositor?.Dispose();
            _compositor = null;
            base.OnTargetDisconnected(target);
        }
    }

    private void SetBackdrop(bool launching)
    {
        try { SystemBackdrop = launching ? new LaunchBackdrop() : new MicaBackdrop(); }
        catch (Exception) { StartupLog.Mark("System backdrop unavailable"); }
    }

    // Only a new video window opened from the shell has this first view.
    // Opening from the library or changing tracks never replays the logo.
    private void PrepareFileLaunch()
    {
        _homeOnBack = true;
        _back.Content = new FontIcon
        {
            Glyph = "\uE80F", FontSize = 14, IsHitTestVisible = false, IsTextScaleFactorEnabled = false
        };
        AutomationProperties.SetName(_back, Pick("Home", "主页"));
        _seek.Visibility = _duration.Visibility = Collapsed;
        _backTen.IsEnabled = _forwardThirty.IsEnabled = false;
        _nowSlot.Opacity = 0;
        _nowSlot.IsHitTestVisible = false;
        _launchProgress = _timeline.Place(new ProgressBar
        {
            VerticalAlignment = V.Center, Foreground = Accent, Background = Clear,
            IsHitTestVisible = false
        }, 1);
        if (!_accessibility.AnimationsEnabled) return;

        // Leave the real caption buttons and window dragging available.
        _heading.Opacity = 0;
        _back.IsHitTestVisible = false;
        Canvas.SetZIndex(_titleBar, 1);
        _launchCover = _root.Place(new Border { Background = Brush(0xFF202020), Child = TitleMark(96) });
        Grid.SetRowSpan(_launchCover, _root.RowDefinitions.Count);
    }

    private async Task BeginFileLaunchAsync()
    {
        if (_launchCover == null) return;
        // Slow sources still get the loading bar. A committed first frame
        // can start the same transition earlier.
        try { await Task.Delay(450, _shutdownToken.Token); }
        catch (OperationCanceledException) { return; }
        FadeLaunchCover();
    }

    private void FadeLaunchCover()
    {
        if (_launchCover == null || _launchFade != null) return;
        if (_launchProgress != null) _launchProgress.IsIndeterminate = true;
        // Independent animations can finish a composition frame before
        // Completed is dispatched. Their base values must already match
        // the final frame or the centered logo briefly reappears.
        _launchCover.Opacity = 0;
        _heading.Opacity = 1;
        var motion = _launchFade = new Storyboard();
        AddEntrance(motion, _launchCover, "Opacity", 1, 0);
        AddEntrance(motion, _heading, "Opacity", 0, 1);
        if (_launchProgress == null) AddTitleEntrance(motion);
        motion.Completed += (_, _) =>
        {
            if (_launchFade != motion) return;
            RemoveLaunchCover();
            // Update the title and timeline on this frame, without waiting
            // for the next normal playback timer tick.
            Poll();
        };
        try { motion.Begin(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { RemoveLaunchCover(); }
    }

    private void RemoveLaunchCover()
    {
        if (_launchCover == null) return;
        _launchFade?.Stop();
        _launchFade = null;
        _root.Children.Remove(_launchCover);
        _launchCover = null;
        _heading.Opacity = 1;
        _back.IsHitTestVisible = true;
        Canvas.SetZIndex(_titleBar, 0);
        if (_viewSwitch == null) _surface?.ProjectPage(false);
        if (!_closing) TintChrome();
    }

    private void EndFileLaunch()
    {
        if (!_playingView && _homeOnBack)
        {
            _homeOnBack = false;
            var arrow = TitleBackIcon();
            arrow.IsHitTestVisible = false;
            _back.Content = arrow;
            AutomationProperties.SetName(_back, Pick("Back", "返回"));
        }
        RemoveLaunchCover();
        RestoreLaunchControls(animate: false);
    }

    private void RestoreLaunchControls(bool animate)
    {
        if (_launchProgress == null) return;
        _launchProgress.IsIndeterminate = false;
        _timeline.Children.Remove(_launchProgress);
        _launchProgress = null;
        _seek.Visibility = _duration.Visibility = Visibility.Visible;
        _nowSlot.Opacity = 1;
        _nowSlot.IsHitTestVisible = true;
        if (_closing) return;
        TintChrome();
        // If the frame arrived early, the title joins the logo's timeline.
        if (!animate || !_accessibility.AnimationsEnabled || _launchCover != null && _launchFade == null) return;
        var entrance = new Storyboard();
        AddTitleEntrance(entrance);
        try { entrance.Begin(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
    }

    private void AddTitleEntrance(Storyboard entrance)
    {
        // The clip on the outer slot keeps the file name inside the footer.
        // Leave the text transform free for the library/playing transition.
        var slide = new TranslateTransform();
        _nowSlot.RenderTransform = slide;
        AddEntrance(entrance, _nowSlot, "Opacity", 0, 1);
        AddEntrance(entrance, slide, "Y", 16, 0);
    }

    private static void AddEntrance(Storyboard motion, DependencyObject target, string property, double from, double to)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromMilliseconds(167), FillBehavior = FillBehavior.Stop
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        motion.Children.Add(animation);
    }
}
