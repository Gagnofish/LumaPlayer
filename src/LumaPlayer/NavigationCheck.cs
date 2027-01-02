using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // The hosted Windows test uses an actual WinUI window and the bundled
    // clip with mpv null outputs. No GPU, audio device or input injection.
    private readonly bool _checkNavigation = StartupLog.Diagnostic &&
        Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_NAVIGATION") == "1";

    private async Task CheckNavigationAsync()
    {
        static void Require(bool ok, string action)
        {
            if (!ok) throw new InvalidOperationException(action);
        }
        static async Task Wait(Func<bool> ready, string action)
        {
            for (int i = 0; i < 100; i++)
            {
                if (ready()) return;
                await Task.Delay(80);
            }
            throw new TimeoutException(action);
        }

        try
        {
            var p = _player ?? throw new InvalidOperationException("Missing engine");
            var sample = Path.Combine(AppContext.BaseDirectory, "Luma-test.mkv");
            Require(CurrentFile == sample, "Bundled sample required");
            await Wait(() =>
            {
                Require(_audio.Visibility == Collapsed, "Album artwork visible while opening a video");
                return p.PlaybackReady && !p.Paused && p.Position > 0 && p.CanStepFrame && _seek.IsEnabled &&
                    _surface is { Frame: not null, ProjectionPending: false };
            }, "Video ready");
            Require(_launchCover == null && _launchFade == null && _launchProgress == null &&
                _switchHeader.Visibility == Collapsed && _titleBar.Background is SolidColorBrush { Color.A: > 0 } &&
                _timer.Interval == PlaybackInterval && !p.WaitingForPresentation &&
                _seek.Visibility == Visibility.Visible && _duration.Visibility == Visibility.Visible &&
                _nowSlot.IsHitTestVisible && _nowPlaying.Text == FileLabel(sample) &&
                _heading.Opacity == 1 && _back.IsHitTestVisible && _homeOnBack &&
                _backing.RequestedTheme == ElementTheme.Dark,
                "File launch did not restore the controls and file name");
            p.SetPaused(true);
            await Wait(() => p.Paused, "Pause");
            ShowResumeNotice(1237);
            await Wait(() => _resumeNotice.ActualWidth > 0 && _resumeNotice.ActualHeight > 0, "Resume notice");
            var offset = _resumeNotice.TransformToVisual(_notifications).TransformPoint(new());
            Require(Math.Abs(_notifications.ActualWidth - _resumeNotice.ActualWidth - 2 * offset.X) <= 1 &&
                Math.Abs(_notifications.ActualHeight - _resumeNotice.ActualHeight - 2 * offset.Y) <= 1 &&
                !_resumeNotice.IsHitTestVisible && !_notice.IsOpen &&
                _resumeLabel.Text.Contains("0:20:37"), "Resume notice layout");
            await Wait(() => !NoticeVisible && _notifications.ActualHeight == 0, "Resume notice auto-dismiss");
            StartupLog.Mark($"PASS resume notice {UiText.LanguageTag} centered, auto-dismissed");
            ShowUpdateReminder("Luma Player 1.0.0");
            ShowResumeNotice(1237);
            await Wait(() => _updateBar is { IsLoaded: true, IsOpen: true, ActualHeight: > 0 } &&
                _resumeNotice.ActualHeight > 0 && !_videoLayoutPending, "Playback notices");
            var bar = _updateBar!;
            double top = bar.TransformToVisual(_root).TransformPoint(new()).Y;
            double resume = _resumeNotice.TransformToVisual(_root).TransformPoint(new()).Y;
            Require(top >= _titleBar.ActualHeight && resume >= top + bar.ActualHeight &&
                resume + _resumeNotice.ActualHeight <= _stage.TransformToVisual(_root).TransformPoint(new()).Y + 1,
                "Update and resume notices overlap");
            DismissResumeNotice();
            bar.IsOpen = false;
            await Wait(() => _notifications.ActualHeight == 0, "Update notice leaves no empty row");
            await CheckResizeAsync();
            Require(!_homeOnBack && _backing.RequestedTheme == _root.RequestedTheme &&
                SystemBackdrop is not LaunchBackdrop && ReferenceEquals(_navigation.Content, _body) &&
                _destinations.ContainsKey(Location.Home),
                "File launch did not restore the library and its background");
            await CheckChromeAsync();
            await CheckPageMotionAsync();
            await CheckNowPlayingAsync();
            await CheckCaptionCacheAsync(p);
            var more = new MenuFlyout();
            MoreCommands(more, false);
            var commands = more.Items.OfType<MenuFlyoutSubItem>().Single(s => s.Text == SeekMenuTitle);
            Require(commands.Items.OfType<MenuFlyoutItem>().Select(i => i.KeyboardAcceleratorTextOverride)
                .SequenceEqual(new[] { "G", ",", ".", "L" }), "Seek menu shortcuts");

            ShowTimeEntry();
            var body = (StackPanel)_timeEntry!.Content;
            var row = body.Children.OfType<Grid>().Single();
            var input = row.Children.OfType<TextBox>().Single();
            var go = row.Children.OfType<Button>().Single();
            await Wait(() => input.IsLoaded && input.ActualWidth > 0 && go.ActualWidth > 0, "Time entry layout");
            var inputEnd = input.TransformToVisual(row).TransformPoint(new(input.ActualWidth, input.ActualHeight / 2));
            var goStart = go.TransformToVisual(row).TransformPoint(new(0, go.ActualHeight / 2));
            Require(goStart.X - inputEnd.X >= 6 && Math.Abs(goStart.Y - inputEnd.Y) <= 1.5 &&
                go.Content is TextBlock { IsTextTrimmed: false }, "Time entry button alignment");
            input.Text = "1:72";
            await Wait(() => !go.IsEnabled, "Reject invalid timestamp");
            input.Text = "0:04.500";
            await Wait(() => go.IsEnabled, "Allow fractional seconds");
            if (FrameworkElementAutomationPeer.CreatePeerForElement(go)?.GetPattern(PatternInterface.Invoke)
                is not IInvokeProvider invoke) throw new InvalidOperationException("Missing Go button");
            invoke.Invoke();
            await Wait(() => _timeEntry == null && p.Paused && Math.Abs(p.Position - 4.5) < .02, "Go to time");
            double baseline = p.Position;
            StepVideo(false);
            await Wait(() => p.Paused && Math.Abs(p.Position - baseline - 1d / 24) < .02, "Step forward");
            StepVideo(true);
            await Wait(() => p.Paused && Math.Abs(p.Position - baseline) < .02, "Step backward");
            for (int i = 0; i < 3; i++) StepVideo(false);
            Require(p.DisplayPaused, "Paused transport during rapid steps");
            await Wait(() => p.Paused && !p.FrameStepsPending &&
                Math.Abs(p.Position - baseline - 3d / 24) < .02, "Three rapid forward steps");
            for (int i = 0; i < 3; i++) StepVideo(true);
            await Wait(() => p.Paused && !p.FrameStepsPending && _frameTimer?.IsEnabled != true &&
                Math.Abs(p.Position - baseline) < .02, "Rapid backsteps stop the temporary poll timer");
            StepVideo(true);
            await Task.Delay(75);
            StepVideo(false);
            await Task.Delay(75);
            StepVideo(true);
            await Wait(() => p.Paused && !p.FrameStepsPending &&
                Math.Abs(p.Position - baseline + 1d / 24) < .02, "Reverse after a backstep");
            StepVideo(false);
            await Wait(() => p.Paused && !p.FrameStepsPending &&
                Math.Abs(p.Position - baseline) < .02, "Return to A");

            CycleSegment();
            await Wait(() => _repeat.Content is TextBlock { Text: "A" }, "Mark A");
            _seek.Value = 8;
            await Wait(() => p.Paused && Math.Abs(p.Position - 8) < .08, "Set slider");
            CycleSegment();
            await Wait(() => p.Segment.Active && _repeat.Content is TextBlock { Text: "A–B" } &&
                p.Paused && Math.Abs(p.Position - 4.5) < .08, "Activate A-B");
            if (_repeat.Visibility == Visibility.Visible)
                await Wait(() => _repeat.Content is TextBlock { ActualWidth: > 0, IsTextTrimmed: false },
                    "A-B label fits the repeat button");
            CycleRepeat();
            await Wait(() => p.Segment.A == null && ReferenceEquals(_repeat.Content, _repeatIcon) && _loop == 0,
                "Clear A-B");

            p.SetPaused(false);
            await Wait(() => !p.Paused, "Play before dragging");
            _scrub.Begin(Environment.TickCount64);
            _seek.Value = 15;
            await Wait(() => p.Paused && _scrub.ResumeOnRelease, "Silent preview");
            _seek.Value = 11;
            var released = System.Diagnostics.Stopwatch.StartNew();
            FinishScrub();
            await Wait(() => !p.Paused && p.Position >= 10.95 && p.Position < 11.3 + released.Elapsed.TotalSeconds,
                "Resume at release position");

            _files = [sample, Path.Combine(AppContext.BaseDirectory, "Luma-missing-test-item.mkv")];
            StartAt(1);
            await Wait(() => _page == Location.Queue && CurrentFile == null, "Recover broken item");
            Require(_files.Length == 2 && _files[0] == sample, "Preserve queue");
            StartAt(0);
            Require(_viewSwitch != null && _navigation.Visibility == Visibility.Visible,
                "Keep queue visible while opening local video");
            await Wait(() => p.CanSeek && p.Position > 0 && !p.Paused && p.Segment.A == null &&
                !p.WaitingForPresentation && _viewSwitch == null &&
                _surface is { Frame: not null, ProjectionPending: false }, "Play after recovery");
            bool projected = _surface!.Composited;
            StartAt(0);
            Require(!projected || _surface is { Frame: not null, ProjectionPending: false, Composited: true },
                "Retain the playback surface between local videos");
            await Wait(() => p.PlaybackReady && p.Position > 0 && !p.Paused && !p.WaitingForPresentation,
                "Present the replacement video");
            StartupLog.Mark($"PASS playback navigation {UiText.LanguageTag}");
        }
        catch (Exception e)
        {
            StartupLog.Mark($"FAIL playback navigation 0x{e.HResult:X8} {e}");
            Environment.ExitCode = 1;
        }
        finally { await ShutDownAsync(); }
    }
}
