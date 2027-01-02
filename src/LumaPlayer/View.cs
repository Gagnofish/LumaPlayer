using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace LumaPlayer;

internal static class View
{
    public static SolidColorBrush Brush(uint color) => new(Color.FromArgb(
        (byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
    public static SolidColorBrush Accent { get; } = Brush(0xFFFF8533);
    public static SolidColorBrush AccentHover { get; } = Brush(0xFFFF964B);
    public static SolidColorBrush Ink => Brush(0xFF111111);
    public static SolidColorBrush Clear => Brush(0);
    public static SolidColorBrush White => Brush(0xFFFFFFFF);

    public static TextBlock Text(string value, double size = 14, bool bold = false, double opacity = 1) =>
        new()
        {
            Text = value, FontSize = size, Opacity = opacity,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = V.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };

    public static TextBlock WrappedText(string value, double size = 14, bool bold = false, double opacity = 1)
    {
        var text = Text(value, size, bold, opacity);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        return text;
    }

    // Glyphs share fixed-size cells with paths. Text zoom can enlarge menu
    // labels independently, while display scaling still applies to all icons.
    public static FontIcon Icon(string glyph, double size = 16) => new()
    {
        Glyph = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons"),
        IsTextScaleFactorEnabled = false, HorizontalAlignment = H.Center, VerticalAlignment = V.Center
    };

    public static void Label(FrameworkElement element, string text)
    {
        AutomationProperties.SetName(element, text);
        ToolTipService.SetToolTip(element, text);
    }

    public static Button ButtonOf(object content, string label, Action onClick, double width = 40, double height = 40)
    {
        var button = new Button
        {
            Background = Clear, BorderBrush = Clear, BorderThickness = new(0),
            Content = content, Padding = new(0), CornerRadius = new(6), Width = width, Height = height,
            VerticalAlignment = V.Center
        };
        button.Resources["ButtonBackgroundDisabled"] = Clear;
        button.Resources["ButtonBorderBrushDisabled"] = Clear;
        if (label.Length > 0) Label(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button Tool(string glyph, string label, Action onClick) => ButtonOf(Icon(glyph), label, onClick);

    public static Button ActionButton(object content, string label, Action onClick, double width, double height)
    {
        var b = ButtonOf(content, label, onClick, width, height);
        b.Background = Accent;
        b.Foreground = Ink;
        b.Resources["ButtonBackgroundPointerOver"] = Brush(0xFFFF984A);
        b.Resources["ButtonBackgroundPressed"] = Brush(0xFFF47B25);
        b.Resources["ButtonForegroundPointerOver"] = Ink;
        b.Resources["ButtonForegroundPressed"] = Ink;
        return b;
    }

    public static StackPanel Row(double spacing, params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = V.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    // Wait for a full gap before returning to one line. A one-pixel change at
    // the breakpoint must not keep moving the controls between rows.
    public static bool StackControls(double width, double minimumWidth, bool stacked) =>
        width < minimumWidth + (stacked ? 8 : 0);

    // These rows are hosted in a width-constrained grid or vertical stack.
    // Keep both buttons accessible if the localized labels need another line.
    public static StackPanel ButtonRow(double minimumWidth, params UIElement[] items)
    {
        var row = Row(8, items);
        row.SizeChanged += (_, e) =>
        {
            bool stacked = row.Orientation == Orientation.Vertical;
            bool narrow = StackControls(e.NewSize.Width, minimumWidth, stacked);
            if (narrow != stacked)
                row.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
        };
        return row;
    }

    public static Grid Columns(params double[] sizes)
    {
        var grid = new Grid();
        foreach (var size in sizes)
            grid.ColumnDefinitions.Add(new() { Width = size < 0 ? GridLength.Auto :
                size == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(size) });
        return grid;
    }

    public static T Place<T>(this Grid grid, T child, int column = 0, int row = 0) where T : FrameworkElement
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        grid.Children.Add(child);
        return child;
    }

    public static string Clock(double seconds)
    {
        var n = double.IsFinite(seconds) && seconds > 0 ? (long)seconds : 0;
        return $"{n / 3600}:{n / 60 % 60:00}:{n % 60:00}";
    }

    public static LinearGradientBrush Gradient(uint a, uint b, bool diagonal = false) => new()
    {
        StartPoint = new(0, 0), EndPoint = new(diagonal ? 1 : 0, 1),
        GradientStops =
        {
            new GradientStop { Color = Brush(a).Color, Offset = 0 },
            new GradientStop { Color = Brush(b).Color, Offset = 1 }
        }
    };

    public static FontFamily MenuFont { get; } = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei, ms-appx:///Assets/LumaFallback.otf#Luma UI Fallback");

    // Use WinUI's narrow desktop padding also when a submenu is opened by
    // keyboard or automation, without shrinking the track pickers or split buttons.
    public static Thickness MenuPadding => new(11, 4, 11, 5);

    public static MenuFlyoutSubItem Submenu(string text, string? glyph = null)
    {
        var item = new MenuFlyoutSubItem { Text = text, FontFamily = MenuFont, Language = UiText.LanguageTag, Padding = MenuPadding };
        if (glyph != null) item.Icon = Icon(glyph);
        return item;
    }

    public static MenuFlyoutItem Menu(string text, Action action, string? glyph = null)
    {
        var item = new MenuFlyoutItem
        {
            Text = text, Language = UiText.LanguageTag, Padding = MenuPadding,
            FontFamily = MenuFont
        };
        if (glyph != null) item.Icon = Icon(glyph);
        item.Click += (_, _) => action();
        return item;
    }

    public static string FileLabel(string path)
    {
        if (!MpvPlayer.IsWebMedia(path)) return Path.GetFileNameWithoutExtension(path);
        var url = new Uri(path);
        string title = Path.GetFileNameWithoutExtension(url.LocalPath);
        return title.Length > 0 ? title : url.Host;
    }
    public static string Extension(string path) => Path.GetExtension(MpvPlayer.IsWebMedia(path) ? new Uri(path).LocalPath : path).TrimStart('.').ToUpperInvariant();

    public static async Task<BitmapImage> LoadAsset(string file)
    {
        var bitmap = new BitmapImage();
        using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", file));
        using var stream = source.AsRandomAccessStream();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
