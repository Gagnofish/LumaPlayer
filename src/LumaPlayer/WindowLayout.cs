namespace LumaPlayer;

// Retain the current layout in a small band around each breakpoint. During
// interactive resize, DPI rounding can alternate between adjacent widths.
internal readonly record struct WindowLayout(int Transport, bool Expanded)
{
    public static WindowLayout Measure(double width, double navigationWidth, WindowLayout? previous)
    {
        ReadOnlySpan<int> stops = [390, 490, 580, 620, 680, 740, 830, 1000];
        int transport = 0;
        foreach (int stop in stops)
        {
            if (width < stop - (previous?.Transport >= stop ? 8 : 0)) break;
            transport = stop;
        }
        double threshold = previous?.Expanded switch { true => 928, false => 952, null => 940 };
        return new(transport, navigationWidth >= threshold);
    }
}
