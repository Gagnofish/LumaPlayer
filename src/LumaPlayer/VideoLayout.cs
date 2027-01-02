namespace LumaPlayer;

// Only the window and any docked panel determine the render target. The two
// bars reveal pixels of that same frame, even for portrait and rotated media.
internal readonly record struct VideoLayout(int X, int Width, int Height, int Top, int Bottom)
{
    public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Top && y < Bottom;

    // Align both XAML translations and the HWND region to one physical pixel
    // grid, including when a fractional DPI rounds up the original row height.
    internal static int CoveredPixels(double dip, double scale, double level) =>
        (int)Math.Round(Math.Round(dip * scale) * Math.Clamp(level, 0, 1));

    internal static double Slide(double dip, double scale, double level) =>
        (Math.Round(dip * scale) - CoveredPixels(dip, scale, level)) / scale;

    public static VideoLayout Measure(double x, double width, double height, double header, double footer,
        double scale, double visible, bool notice = false)
    {
        int Pixels(double value) => (int)Math.Round(value * scale);
        int h = Math.Max(0, Pixels(height));
        // The notification occupies its own stationary row below the title.
        // A partially translated header must not expose video over that row.
        int top = Math.Clamp(CoveredPixels(header, scale, notice ? 1 : visible), 0, h);
        int bottom = Math.Clamp(h - CoveredPixels(footer, scale, visible), top, h);
        return new(Pixels(x), Math.Max(0, Pixels(x + width) - Pixels(x)), h, top, bottom);
    }
}

// A reversal continues from the last rendered frame. Pointer moves while the
// controls are appearing must not restart the clock.
internal sealed class ChromeMotion
{
    public const int HideMs = 520, ShowMs = 333;
    private long _start;
    private double _from = 1;
    public double Level { get; private set; } = 1;
    public double CaptionLevel { get; private set; } = 1;
    public bool Visible { get; private set; } = true;
    public bool Running => Level != (Visible ? 1 : 0);

    public void Target(bool visible, long now, bool animate)
    {
        if (!animate) Level = CaptionLevel = visible ? 1 : 0;
        if (Visible == visible) return;
        Visible = visible;
        _from = Level;
        _start = now;
        CaptionLevel = visible && Running ? At(now + CaptionLeadMs) : Level;
    }

    public void Tick(long now)
    {
        if (!Running) return;
        Level = At(now);
        CaptionLevel = Visible && Running ? At(now + CaptionLeadMs) : Level;
    }

    // sub-pos is applied asynchronously by mpv on the next decoded frame.
    // Allow a frame at 24 fps for a rising bar. Never lower captions early.
    private const int CaptionLeadMs = 42;

    private double At(long now)
    {
        // Timing and easing fitted to the bottom seek track of Media Player
        // 11.2610.16 at 150% scaling. Keep the actual frame cadence independent.
        double distance = Visible ? 1 - _from : _from;
        double duration = (Visible ? ShowMs : HideMs) * distance;
        double t = Math.Clamp((now - _start) / duration, 0, 1);
        double remaining = Visible ? 1 - t : t;
        double cube = remaining * remaining * remaining;
        return Visible ? 1 - distance * cube : distance * (1 - cube);
    }
}
