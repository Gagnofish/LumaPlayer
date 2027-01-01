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
            if (video && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_CURSOR") == "1")
            {
                CheckPointer();
                await CheckSubtitlesAsync();
                if (Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_MENUS") != "1") return;
            }
            var scale = _root.XamlRoot.RasterizationScale;
            var buttons = _right.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).ToArray();
            var centers = buttons.Select(b => Center((FrameworkElement)b.Content, _right) * scale).ToArray();
            if (centers.Length < (video ? 5 : 4) || centers.Min() <= 0 || centers.Max() - centers.Min() > 1)
                throw new InvalidOperationException($"Transport centers {string.Join(", ", centers)}");
            _volumeButton.Flyout.ShowAt(_volumeButton);
            await Task.Delay(450);
            var row = (Grid)((Flyout)_volumeButton.Flyout).Content;
            row.UpdateLayout();
            var thumb = FindThumb(_volume) ?? throw new InvalidOperationException("No volume thumb");
            var y = new[] { Center(_popupSpeaker, row), Center(thumb, row), Center(_volumeValue, row) };
            double delta = (y.Max() - y.Min()) * scale;
            StartupLog.Mark($"Volume test {scale:P0}, {buttons.Length} buttons, speaker/track/text {string.Join(", ", y)} DIP");
            if (delta > 1) throw new InvalidOperationException($"Volume offset {delta} px");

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
