namespace LumaPlayer;

internal static class VideoLayout
{
    // All dimensions are physical pixels. The native mpv child must stay inside
    // the free stage, including while the title and transport bars are changing.
    public static (int Top, int Height) CenterWideFrame(int windowHeight, int top, int width, int height,
        int videoWidth, int videoHeight)
    {
        if (width <= 0 || height <= 0 || top < 0 || windowHeight < height || top > windowHeight - height ||
            videoHeight <= 0 || videoWidth * 9L < videoHeight * 16L)
            return (top, height);

        // Trim only unused letterbox space. Equal insets hold the picture at
        // the window center without taking any pixels from the video or subtitles.
        int inset = Math.Max(top, windowHeight - top - height);
        int available = windowHeight - inset - inset;
        return (long)width * videoHeight <= (long)available * videoWidth
            ? (inset, available)
            : (top, height);
    }
}
