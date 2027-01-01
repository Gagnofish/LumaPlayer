using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace LumaPlayer;

internal static class View
{
    public static SolidColorBrush Brush(uint color) => new(Color.FromArgb(
        (byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
    public static SolidColorBrush Lavender => Brush(0xFFD1B9FF);
    public static SolidColorBrush Ink => Brush(0xFF211333);
    public static SolidColorBrush Clear => Brush(0);
    public static SolidColorBrush White => Brush(0xFFFFFFFF);

    public static TextBlock Text(string value, double size = 14, bool bold = false, double opacity = 1) =>
        new()
        {
            Text = value, FontSize = size, Opacity = opacity,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = V.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };

    public static FontIcon Icon(string glyph, double size = 17) =>
        new() { Glyph = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons") };

    public static void Label(FrameworkElement element, string text)
    {
        AutomationProperties.SetName(element, text);
        ToolTipService.SetToolTip(element, text);
    }

    public static Button ButtonOf(object content, string label, Action onClick, double width = 38, double height = 36)
    {
        var button = new Button
        {
            Background = Clear, BorderBrush = Clear, BorderThickness = new(0),
            Content = content, Padding = new(0), CornerRadius = new(6), Width = width, Height = height,
            VerticalAlignment = V.Center
        };
        if (label.Length > 0) Label(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button Tool(string glyph, string label, Action onClick) => ButtonOf(Icon(glyph), label, onClick);

    public static Button ActionButton(object content, string label, Action onClick, double width, double height)
    {
        var b = ButtonOf(content, label, onClick, width, height);
        b.Background = Lavender;
        b.Foreground = Ink;
        b.Resources["ButtonBackgroundPointerOver"] = Brush(0xFFE1D1FF);
        b.Resources["ButtonBackgroundPressed"] = Brush(0xFFC7A4FF);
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
        if (!double.IsFinite(seconds) || seconds <= 0) return "00:00";
        var n = (long)seconds;
        return n >= 3600 ? $"{n / 3600}:{n / 60 % 60:00}:{n % 60:00}" : $"{n / 60:00}:{n % 60:00}";
    }

    public static string FileLabel(string path) => Path.GetFileNameWithoutExtension(path);
    public static string Extension(string path) => Path.GetExtension(path).TrimStart('.').ToUpperInvariant();

    public static async Task<BitmapImage> LoadAsset(string file)
    {
        var bitmap = new BitmapImage();
        using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", file));
        using var stream = source.AsRandomAccessStream();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
