using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    [DllImport("user32")]
    private static extern int GetWindowRgnBox(nint hwnd, out System.Drawing.Rectangle box);

    // Run only against the installed diagnostic clip. Compare the WinUI rows
    // with the actual child window and its clipping region, including frames
    // where the two rows are moving but the video must not be resized.
    private async Task CheckChromeAsync()
    {
        var surface = _surface ?? throw new InvalidOperationException("Missing surface");
        // Wait for both the app window and its XAML island to finish the
        // restore from the final resize before taking the first sample.
        await Task.Delay(140);
        var size = AppWindow.ClientSize;
        if (!GetClientRect(surface.Handle, out var initial) ||
            Math.Abs(initial.Width - size.Width) > 1 || Math.Abs(initial.Height - size.Height) > 1)
            throw new InvalidOperationException($"Initial viewport {initial}, window {size.Width}x{size.Height}, frame {surface.Frame}");
        double scale = _root.XamlRoot.RasterizationScale;
        int samples = 0;
        void Sample()
        {
            var frame = surface.Frame ?? throw new InvalidOperationException("Missing frame during motion");
            if (!GetClientRect(surface.Handle, out var client) ||
                client != initial || frame.X != 0 || frame.Width != initial.Width || frame.Height != initial.Height)
                throw new InvalidOperationException($"Viewport {initial} to {client} during motion at {_motion.Level:F3}, frame {frame}");
            // Win32 RECT stores left, top, right, bottom in these four slots.
            int region = GetWindowRgnBox(surface.Handle, out var box);
            int top = region == 0 ? 0 : box.Y;
            // The restored app window includes a thin non-XAML border on
            // Windows 11. A cleared region reveals the child client itself.
            int bottom = region == 0 ? initial.Height : box.Height;
            if (surface.Composited)
            {
                if (region != 0) throw new InvalidOperationException("Composited video was clipped");
                top = frame.Top;
                bottom = frame.Bottom;
            }
            double Edge(FrameworkElement row, double y = 0) =>
                row.TransformToVisual(_root).TransformPoint(new(0, y)).Y * scale;
            double header = _notice.IsOpen ? Edge(_stage) : Edge(_titleBar, _titleBar.ActualHeight);
            double footer = Edge(_transport);
            // A compositor storyboard advances between XAML callbacks. Check
            // its endpoints exactly and compare the two independent rows in flight.
            bool inFlight = _slide != null && _motion.Running;
            if (top != frame.Top || bottom != frame.Bottom || _motion.CaptionLevel < _motion.Level ||
                (inFlight ? Math.Abs(_transport.Opacity - _titleBar.Opacity) > .03 :
                    Math.Abs(top - header) > 1 || Math.Abs(bottom - footer) > 1 ||
                    Math.Abs(_titleBar.Opacity - _motion.Level) > .001 ||
                    Math.Abs(_transport.Opacity - _motion.Level) > .001))
                throw new InvalidOperationException($"Clip {top}..{bottom}, rows {header:F1}..{footer:F1}, level {_motion.Level:F3}");
            samples++;
        }

        async Task<long> Observe(bool show)
        {
            long start = _chromeClock.ElapsedMilliseconds;
            double previous = _motion.Level;
            while (true)
            {
                long elapsed = _chromeClock.ElapsedMilliseconds - start;
                if (_motion.Visible != show || _transport.IsHitTestVisible != show || _titleBar.IsHitTestVisible != show ||
                    (show ? _motion.Level < previous : _motion.Level > previous))
                    throw new InvalidOperationException($"Unexpected chrome direction or input state, show={show}");
                previous = _motion.Level;
                // IsOpen changes before the InfoBar row is measured. Wait for
                // the stage and its clip to reflect the new row together.
                double stageTop = _stage.TransformToVisual(_root).TransformPoint(new(0, 0)).Y;
                if (!_videoLayoutPending && (stageTop > _titleBar.ActualHeight + 1) == _notice.IsOpen)
                {
                    Sample();
                    if (!_motion.Running) return elapsed;
                }
                if (elapsed > 1800) throw new TimeoutException($"Chrome did not settle, show={show}");
                await Task.Delay(12);
            }
        }

        // Measure UI callback spacing, not the video's decode rate. The
        // compositor may present additional frames between these callbacks.
        var gaps = new List<double>();
        double last = 0;
        void OnFrame(object? sender, object args)
        {
            var now = _chromeClock.Elapsed.TotalMilliseconds;
            if (last > 0) gaps.Add(now - last);
            last = now;
        }
        // Pause only the normal playback poll, which would otherwise reveal
        // controls on a paused video. Keep the real composition callback live.
        _timer.Stop();
        CompositionTarget.Rendering += OnFrame;
        try
        {
            Sample();
            AnimateChrome(false);
            bool independent = _slide != null;
            long hide = await Observe(false);
            last = 0;
            Notify("Motion check");
            long show = await Observe(true);
            if (gaps.Count > 0)
            {
                gaps.Sort();
                StartupLog.Mark($"Chrome pacing compositor={independent}, {gaps.Count} UI intervals, " +
                    $"median={gaps[gaps.Count / 2]:F1}ms p95={gaps[(gaps.Count - 1) * 95 / 100]:F1}ms max={gaps[^1]:F1}ms");
            }
            if (surface.Frame!.Value.Top <= _titleBar.ActualHeight * scale)
                throw new InvalidOperationException("Video overlaps notification");
            _notice.IsOpen = false;
            _root.UpdateLayout();
            QueueVideoLayout();
            await Observe(true);

            // A hosted compositor may skip intermediate frames or respect a
            // reduced-motion preference. Also force a reproducible mid-slide
            // reversal through the same drawing code, on this same HWND.
            const int turn = 410;
            _motion.Target(false, 0, true);
            for (int i = 1; i <= 10; i++)
            {
                _motion.Tick(turn * i / 10);
                DrawChrome();
                Sample();
            }
            double level = _motion.Level;
            _motion.Target(true, turn, true);
            if (level <= 0 || level >= 1 || _motion.Level != level)
                throw new InvalidOperationException("Chrome jumped at reversal");
            for (int i = 0; i <= 10; i++)
            {
                _motion.Tick(turn + ChromeMotion.ShowMs * i / 10);
                DrawChrome();
                Sample();
            }
            if (_motion.Running || _motion.Level != 1) throw new InvalidOperationException("Reversal incomplete");
            StartupLog.Mark($"PASS chrome motion {UiText.LanguageTag} overlay={surface.Composited} animations={_accessibility.AnimationsEnabled} " +
                $"hide={hide}ms show={show}ms, {samples} samples, viewport {initial.Width}x{initial.Height}");
        }
        finally
        {
            CompositionTarget.Rendering -= OnFrame;
            _notice.IsOpen = false;
            RevealControls();
            _timer.Start();
        }
    }

    // Use a real video row even on a fresh installation with an empty library.
    // A decoded image must not push the thumbnail up against the hover edge.
    private void CheckVideoRow()
    {
        var file = CurrentFile ?? throw new InvalidOperationException("No library test clip");
        var row = FileRow([file], file, null);
        row.IsHitTestVisible = false;
        row.Opacity = 0;
        var play = row.Children.OfType<Button>().Single(b => b.Content is Grid);
        var tile = ((Grid)play.Content).Children.OfType<Grid>().Single();
        tile.Children.OfType<Image>().Single().Source = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(160, 90);
        _root.Place(row, row: 2);
        try
        {
            _root.UpdateLayout();
            if (ToolTipService.GetToolTip(play) != null ||
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(play) != file)
                throw new InvalidOperationException("Visible media title should expose its path only to accessibility");
            var box = tile.TransformToVisual(play).TransformBounds(new(0, 0, tile.ActualWidth, tile.ActualHeight));
            var scale = _root.XamlRoot.RasterizationScale;
            var gaps = new[] { box.X, box.Y, play.ActualHeight - box.Bottom }.Select(x => Math.Round(x * scale)).ToArray();
            if (box.Height < 43 || box.Width < 79 || gaps.Min() < 4 || gaps.Max() != gaps.Min())
                throw new InvalidOperationException($"Library thumbnail {box}, gaps {string.Join("/", gaps)}px");
            StartupLog.Mark($"PASS library thumbnail {string.Join("/", gaps)}px");
        }
        finally { _root.Children.Remove(row); }
    }

    private async Task CheckPageMotionAsync()
    {
        async Task Settle(Location page)
        {
            for (int i = 0; i < 80 && _pageMotion != null; i++) await Task.Delay(20);
            if (_pageMotion != null || _page != page || _content.Content == null ||
                ReferenceEquals(_content.Content, _home) != (page == Location.Home) ||
                !_content.IsHitTestVisible || _content.Opacity < .999 || _content.RenderTransform is TranslateTransform { Y: not 0 })
                throw new InvalidOperationException($"Page transition did not settle on {page}");
        }
        ShowVideo(false);
        await Settle(Location.Home);
        Navigate(Location.Music);
        await Settle(Location.Music);
        Back();
        await Settle(Location.Home);
        Navigate(Location.Videos);
        CheckVideoRow();
        await Task.Delay(45);
        Back();
        await Settle(Location.Home);
        ShowVideo(true);
        StartupLog.Mark($"PASS page motion {UiText.LanguageTag} forward, back and interrupted navigation");
    }
}
