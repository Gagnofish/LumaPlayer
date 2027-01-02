using Microsoft.UI.Xaml.Automation;
using Windows.Foundation;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private DefaultAppsPanel DefaultAppSettings()
    {
        var choices = new DefaultAppsPanel();
        void Add(string group, string title, string glyph, string examples)
        {
            var content = Columns(24, 0, 14);
            content.ColumnSpacing = 10;
            content.Place(Icon(glyph, 20));
            var labels = content.Place(new StackPanel { Spacing = 2, VerticalAlignment = V.Center }, 1);
            labels.Children.Add(WrappedText(title));
            labels.Children.Add(WrappedText(examples, 12, opacity: .68));
            content.Place(Icon("\uE8A7", 12), 2).Opacity = .75;

            var button = new Button
            {
                Content = content, MinHeight = 70, MinWidth = 0, Padding = new(14, 10, 14, 10),
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                VerticalAlignment = V.Stretch, VerticalContentAlignment = V.Center
            };
            var help = Pick($"Choose default apps for {title.ToLowerInvariant()} in Windows Settings.",
                $"在 Windows 设置中选择{title}文件的默认应用。");
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetHelpText(button, help);
            AutomationProperties.SetAutomationId(button, "Defaults" + group);
            ToolTipService.SetToolTip(button, help);
            button.Click += (_, _) => OpenDefaults(group);
            choices.Children.Add(button);
        }

        Add("Video", Pick("Video", "视频"), "\uE8B2", "MP4 · MKV");
        Add("Music", Pick("Music", "音乐"), "\uE8D6", "MP3 · FLAC");
        Add("Pictures", Pick("Pictures", "图片"), "\uE8B9", "JPG · PNG");
        return choices;
    }

    private async void OpenDefaults(string group)
    {
        // The three per-user registrations point to the same player. Windows
        // owns the choice of default program for each extension.
        const string settings = "ms-settings:defaultapps";
        string name = Uri.EscapeDataString($"Luma Player - {group}");
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri($"{settings}?registeredAppUser={name}"))) return;
        }
        catch (Exception) { }
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri(settings))) return;
        }
        catch (Exception) { }
        Notify(Pick("Open Settings > Apps > Default apps in Windows and search for Luma Player.",
            "请在 Windows 设置的“应用 > 默认应用”中搜索 Luma Player。"), true);
    }
}

// Measure localized text at the user's text scale before choosing a layout.
// Keep all three targets equal and never leave a single button on a second line.
internal sealed partial class DefaultAppsPanel : Panel
{
    private const double Gap = 8;
    private bool _stack;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count == 0) return default;
        double widest = 0;
        foreach (var item in Children)
        {
            item.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, Math.Ceiling(item.DesiredSize.Width));
        }
        var gaps = Gap * (Children.Count - 1);
        var rowWidth = widest * Children.Count + gaps;
        _stack = available.Width < rowWidth;
        double height = 0;
        foreach (var item in Children)
        {
            if (_stack) item.Measure(new(available.Width, double.PositiveInfinity));
            height = Math.Max(height, item.DesiredSize.Height);
        }
        return _stack ? new(available.Width, height * Children.Count + gaps) : new(rowWidth, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Children.Count == 0) return size;
        double gaps = Gap * (Children.Count - 1);
        double width = _stack ? size.Width : Math.Max(0, size.Width - gaps) / Children.Count;
        double height = _stack ? Math.Max(0, size.Height - gaps) / Children.Count : size.Height;
        for (var i = 0; i < Children.Count; i++)
            Children[i].Arrange(new(_stack ? 0 : i * (width + Gap), _stack ? i * (height + Gap) : 0, width, height));
        return size;
    }
}
