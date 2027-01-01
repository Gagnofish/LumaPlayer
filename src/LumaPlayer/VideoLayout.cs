namespace LumaPlayer;

// Only the window and any docked panel determine the render target. The two
// bars reveal pixels of that same frame, even for portrait and rotated media.
internal readonly record struct VideoLayout(int X, int Width, int Height, int Top, int Bottom)
{
    public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Top && y < Bottom;

    public static VideoLayout Measure(double x, double width, double height, double header, double footer,
        double scale, double visible)
    {
        int Pixels(double value) => (int)Math.Round(value * scale);
        int h = Math.Max(0, Pixels(height));
        double fraction = Math.Clamp(visible, 0, 1);
        int top = Math.Clamp(Pixels(header * fraction), 0, h);
        int bottom = Math.Clamp(Pixels(height - footer * fraction), top, h);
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
    public bool Visible { get; private set; } = true;
    public bool Running => Level != (Visible ? 1 : 0);

    public void Target(bool visible, long now, bool animate)
    {
        if (!animate) Level = visible ? 1 : 0;
        if (Visible == visible) return;
        Visible = visible;
        _from = Level;
        _start = now;
    }

    public void Tick(long now)
    {
        if (!Running) return;
        // Timing and easing fitted to the bottom seek track of Media Player
        // 11.2610.16 at 150% scaling. Keep the actual frame cadence independent.
        double distance = Visible ? 1 - _from : _from;
        double duration = (Visible ? ShowMs : HideMs) * distance;
        double t = Math.Clamp((now - _start) / duration, 0, 1);
        double remaining = Visible ? 1 - t : t;
        double cube = remaining * remaining * remaining;
        Level = Visible ? 1 - distance * cube : distance * (1 - cube);
    }
}
