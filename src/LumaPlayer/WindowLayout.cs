namespace LumaPlayer;

internal readonly record struct TitleLayout(double Height, double Top, double Bottom, int Back, int Brand)
{
    public static TitleLayout Measure(bool playback, bool maximized, double scale)
    {
        // Keep the same horizontal anchors as Home and center the heading
        // on the full 30 DIP caption row (22.5 physical pixels at 150%).
        if (playback) return new(30, 0, 0, 48, 40);
        // In a restored window the title, search and navigation all start
        // lower. The extra inset is 8 physical pixels on the 150% reference.
        var inset = maximized ? 0 : Math.Round(5 * scale, MidpointRounding.AwayFromZero) / scale;
        return new(34 + inset, 2 + inset, 0, 48, 40);
    }
}

// Retain the current layout in a small band around each breakpoint. During
// interactive resize, DPI rounding can alternate between adjacent widths.
internal readonly record struct WindowLayout(int Transport, bool Expanded)
{
    public static WindowLayout Measure(double width, WindowLayout? previous)
    {
        ReadOnlySpan<int> stops = [390, 490, 580, 620, 680, 740, 830, 1000];
        int transport = 0;
        foreach (int stop in stops)
        {
            if (width < stop - (previous?.Transport >= stop ? 8 : 0)) break;
            transport = stop;
        }
        double threshold = previous?.Expanded switch { true => 928, false => 952, null => 940 };
        return new(transport, width >= threshold);
    }
}
