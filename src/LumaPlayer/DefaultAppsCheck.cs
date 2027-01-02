using Microsoft.UI.Xaml.Automation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Inspect the installed controls without opening Windows Settings or changing file associations.
    private async Task CheckDefaultAppsAsync()
    {
        try
        {
            _page = Location.Settings;
            RenderPage(false);
            await Task.Delay(250);
            var scroll = (ScrollViewer)_content.Content;
            var page = (StackPanel)scroll.Content;
            var panel = page.Children.OfType<StackPanel>().SelectMany(s => s.Children)
                .OfType<DefaultAppsPanel>().Single();
            var buttons = panel.Children.OfType<Button>().ToArray();
            if (!buttons.Select(AutomationProperties.GetAutomationId)
                    .SequenceEqual(new[] { "DefaultsVideo", "DefaultsMusic", "DefaultsPictures" }))
                throw new InvalidOperationException("Unexpected category order");

            // Match the installed per-user capabilities against the exact
            // executable that is running. Never open Settings in diagnostics.
            if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted")
            {
                foreach (var group in Enum.GetValues<MediaGroup>())
                {
                    var app = new DefaultAppRegistration(group, Environment.ProcessPath!);
                    var remaining = app.Remaining();
                    if (!app.Installed() || remaining.Except(app.Extensions).Any())
                        throw new InvalidOperationException($"Unexpected {group} registration");
                    var button = buttons.Single(b => AutomationProperties.GetAutomationId(b) == "Defaults" + group);
                    var count = ((Grid)button.Content).Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 2);
                    var expected = $"{app.Extensions.Count - remaining.Length}/{app.Extensions.Count}";
                    for (int i = 0; i < 80 && count.Text != expected; i++) await Task.Delay(50);
                    if (count.Text != expected) throw new InvalidOperationException($"Incorrect {group} status: {count.Text}");
                    var consent = DefaultConsent(app, group.ToString(), app.Extensions.ToArray());
                    var details = consent.Children.OfType<Expander>().Single();
                    if (details.IsExpanded || details.Content is not DefaultFormatList formats ||
                        !formats.Children.OfType<TextBlock>().Select(t => t.Text).SequenceEqual(app.Extensions))
                        throw new InvalidOperationException($"Incomplete {group} confirmation");
                }
                StartupLog.Mark($"PASS default apps confirmation and registration {UiText.LanguageTag}");
            }

            // Use a constrained content area so the same test can run on a small desktop.
            foreach (var width in new[] { 720, 310, 720 })
            {
                panel.Width = width;
                _root.UpdateLayout();
                await Task.Delay(50);
                bool stacked = width == 310;
                var first = buttons[0];
                double x = 0, y = 0;
                foreach (var button in buttons)
                {
                    var origin = button.TransformToVisual(panel).TransformPoint(new());
                    if (button.ActualHeight < 51 || Math.Abs(first.ActualHeight - button.ActualHeight) > 1 ||
                        Math.Abs(first.ActualWidth - button.ActualWidth) > 1 ||
                        Math.Abs(origin.X - x) > 2 || Math.Abs(origin.Y - y) > 2)
                        throw new InvalidOperationException($"Uneven buttons at {width} DIP ({origin.X}, {origin.Y})");
                    var content = (Grid)button.Content;
                    var title = content.Children.OfType<TextBlock>().Single(t => Grid.GetColumn(t) == 1);
                    if (title.Text != AutomationProperties.GetName(button) ||
                        content.Children.OfType<TextBlock>().Any(t => t.ActualWidth <= 0 || t.IsTextTrimmed))
                        throw new InvalidOperationException($"Clipped category name or count at {width} DIP");
                    if (content.Children.Cast<FrameworkElement>().Any(item => Math.Abs(
                            item.TransformToVisual(button).TransformPoint(new(0, item.ActualHeight / 2)).Y
                            - button.ActualHeight / 2) > 1.5))
                        throw new InvalidOperationException($"Misaligned content at {width} DIP");
                    if (stacked) y += button.ActualHeight + 8;
                    else x += button.ActualWidth + 8;
                }
                if (Math.Abs((stacked ? first.ActualWidth : x - 8) - width) > 2)
                    throw new InvalidOperationException($"Incomplete row at {width} DIP");
            }

            panel.ClearValue(FrameworkElement.WidthProperty);
            _root.UpdateLayout();
            await Task.Delay(100);
            double bottom = panel.TransformToVisual(page).TransformPoint(new(0, panel.ActualHeight)).Y;
            if (bottom + 20 > scroll.ViewportHeight)
                scroll.ChangeView(null, bottom + 20 - scroll.ViewportHeight, null, true);
            StartupLog.Mark($"PASS default apps layout {UiText.LanguageTag}");
        }
        catch (Exception e)
        {
            StartupLog.Mark("FAIL default apps layout " + e.Message);
            Environment.ExitCode = 1;
        }
    }
}
