using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Opt-in test for a non-interactive test desktop. Inspect the arranged XAML
    // tree directly so no focus, cursor movement or screen capture is required.
    private async Task CheckVolumeAsync(bool video)
    {
        static double Center(FrameworkElement child, FrameworkElement parent) =>
            child.TransformToVisual(parent).TransformPoint(new(0, child.ActualHeight / 2)).Y;

        // Verify the Border that paints the open flyout. A presenter setter
        // alone does not prove the active template uses the radius or stroke.
        static Border VolumeBorder(DependencyObject node)
        {
            while (VisualTreeHelper.GetParent(node) is { } parent)
            {
                if (parent is FlyoutPresenter && node is Border border) return border;
                node = parent;
            }
            throw new InvalidOperationException("Missing volume presenter border");
        }

        static Thumb? FindThumb(DependencyObject node)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Thumb thumb && thumb.ActualHeight > 0) return thumb;
                if (FindThumb(child) is { } nested) return nested;
            }
            return null;
        }

        try
        {
            if (video)
            {
                for (int i = 0; i < 80 && _player is not { Loaded: true, Width: > 0 }; i++)
                    await Task.Delay(100);
                if (_player is not { Loaded: true, Width: > 0 }) throw new InvalidOperationException("No test video");
                _player.SetPaused(true);
            }
            await Task.Delay(350);
            _root.UpdateLayout();
            if (!video && (_openFile.FocusState != FocusState.Unfocused || !_openFile.IsTabStop || !_openFile.IsEnabled ||
                Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox))
                throw new InvalidOperationException("Unexpected initial focus in Open file or Search");
            int Hit(double x, double y)
            {
                var dpi = _root.XamlRoot.RasterizationScale;
                var point = new System.Drawing.Point((int)Math.Round(x * dpi), (int)Math.Round(y * dpi));
                if (!ClientToScreen(_hwnd, ref point)) throw new InvalidOperationException("Missing caption");
                return (int)SendMessageW(_hwnd, 0x84, 0, (point.X & 0xffff) | (point.Y << 16));
            }
            var hits = new[] { 175, _root.ActualWidth - 115, _root.ActualWidth - 69, _root.ActualWidth - 23 }
                .Select(x => Hit(x, 16)).ToArray();
            StartupLog.Mark($"Window buttons custom={_customCaptions} snap={_snapRect?.X} hits (title/min/max/close) " +
                string.Join(",", hits));
            // HTCAPTION, HTCLIENT, HTMAXBUTTON, HTCLIENT. Windows handles
            // dragging and snap layouts. The two other buttons belong to WinUI.
            if (_customCaptions && !hits.SequenceEqual(new[] { 2, 1, 9, 1 }))
                throw new InvalidOperationException("Unexpected window caption targets");
            if (_root.KeyboardAcceleratorPlacementMode != Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden ||
                ToolTipService.GetToolTip(_root) != null || ToolTipService.GetToolTip(_back) != null ||
                ToolTipService.GetToolTip(_close) == null || ToolTipService.GetToolTip(_more) == null)
                throw new InvalidOperationException("Automatic or missing caption tooltips");
            if (video && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_CURSOR") == "1")
            {
                CheckPointer();
                await CheckSubtitlesAsync();
                if (Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_MENUS") != "1") return;
            }
            var scale = _root.XamlRoot.RasterizationScale;
            var buttons = _right.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).ToArray();
            foreach (var button in buttons.Append(_back))
            {
                if (VisualTreeHelper.GetChildrenCount(button) == 0 ||
                    VisualTreeHelper.GetChild(button, 0) is not ContentPresenter face ||
                    button.Content is not FrameworkElement { IsHitTestVisible: false })
                    throw new InvalidOperationException("Missing single hover target");
                var duration = face.BackgroundTransition?.Duration.TotalMilliseconds ?? 0;
                if (_accessibility.AnimationsEnabled && !_captionAccessibility.HighContrast
                    ? duration < 150 || duration > 200 : duration != 0)
                    throw new InvalidOperationException($"Unexpected hover transition {duration} ms on " +
                        Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button));
            }
            var centers = buttons.Select(b => Center((FrameworkElement)b.Content, _right) * scale).ToArray();
            if (centers.Length < (video ? 5 : 4) || centers.Min() <= 0 || centers.Max() - centers.Min() > 1)
                throw new InvalidOperationException($"Transport centers {string.Join(", ", centers)}");
            int entries = _flyoutEntrances;
            _volumeButton.Flyout.ShowAt(_volumeButton);
            await Task.Delay(450);
            if (_flyoutEntrances - entries != (_accessibility.AnimationsEnabled ? 1 : 0))
                throw new InvalidOperationException("Unexpected volume animation count");
            var row = (Grid)((Flyout)_volumeButton.Flyout).Content;
            row.UpdateLayout();
            var border = VolumeBorder(row);
            var corners = border.CornerRadius;
            var stroke = border.BorderThickness;
            if (corners.TopLeft != 8 || corners.TopRight != 8 || corners.BottomLeft != 8 || corners.BottomRight != 8
                || border.Background == null || border.BorderBrush == null
                || stroke.Left <= 0 || stroke.Top <= 0 || stroke.Right <= 0 || stroke.Bottom <= 0)
                throw new InvalidOperationException($"Volume corners {corners}, stroke {stroke}");
            // Keep the original 266 by 42 DIP row, 9 DIP padding and system stroke.
            if (Math.Abs(border.ActualWidth - 284 - stroke.Left - stroke.Right) > 2 ||
                Math.Abs(border.ActualHeight - 60 - stroke.Top - stroke.Bottom) > 2 ||
                Math.Abs(Center(row, border) - border.ActualHeight / 2) * scale > 1)
                throw new InvalidOperationException($"Volume bounds {border.ActualWidth} x {border.ActualHeight}");
            StartupLog.Mark($"Volume flyout {border.ActualWidth * scale:0} x {border.ActualHeight * scale:0} px, radius {corners.TopLeft} DIP, {border.Background.GetType().Name}");
            var thumb = FindThumb(_volume) ?? throw new InvalidOperationException("No volume thumb");
            var y = new[] { Center(_popupSpeaker, row), Center(thumb, row), Center(_volumeValue, row) };
            double delta = (y.Max() - y.Min()) * scale;
            StartupLog.Mark($"Volume test {scale:P0}, {buttons.Length} buttons, speaker/track/text {string.Join(", ", y)} DIP");
            if (delta > 1) throw new InvalidOperationException($"Volume offset {delta} px");

            if (_volume.Value != 80 || _volumeValue.Text != "80" || _muted || _lastAudible != 80)
                throw new InvalidOperationException("Expected 80% startup volume");
            foreach (int value in new[] { 100, 8, 50 })
            {
                _volume.Value = value;
                row.UpdateLayout();
                var left = _popupSpeaker.TransformToVisual(border).TransformPoint(new()).X;
                var right = border.ActualWidth + VolumeDigitBearing - _volumeValue.TransformToVisual(border)
                    .TransformPoint(new(_volumeValue.ActualWidth, 0)).X;
                if (Math.Abs(left - right) * scale > 1.1 || _volumeValue.IsTextTrimmed)
                    throw new InvalidOperationException($"Volume {value} side insets {left} and {right}");
            }
            _volume.Value = 30;
            Mute();
            if (!_muted || _volumeValue.Text != "30" || _muteIcon.Glyph != _popupSpeaker.Glyph)
                throw new InvalidOperationException("Mute mismatch");
            _volume.Value = 0;
            Mute();
            if (_muted || _volume.Value != 30 || _volumeValue.Text != "30" ||
                _muteIcon.Glyph != _popupSpeaker.Glyph || _muteIcon.Glyph != VolumeDisplay.Glyph(30, false))
                throw new InvalidOperationException("Restore mismatch");
            _volumeButton.Flyout.Hide();
            var menu = new MenuFlyout();
            MoreCommands(menu, false);
            StartupLog.Mark("Overflow " + string.Join(" / ", menu.Items.Select(item => item switch
            {
                MenuFlyoutItem command => command.Text, MenuFlyoutSubItem sub => sub.Text, _ => "-"
            })));
            StartupLog.Mark("PASS volume test");
            if (video && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_MENUS") == "1")
                await CheckPlaybackMenusAsync();
        }
        catch (Exception error)
        {
            StartupLog.Mark("FAIL controls test " + error.Message);
            Environment.ExitCode = 1;
        }
        finally { await ShutDownAsync(); }
    }
}
