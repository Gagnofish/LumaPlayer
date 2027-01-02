namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private Button Tool(string glyph, string label, Action onClick) => SubtleButton(Icon(glyph), label, onClick);

    // Give the entire hit target one WinUI background, including when the
    // pointer moves between the image, title and empty space in a file row.
    private Button SubtleButton(FrameworkElement content, string label, Action onClick,
        double width = 40, double height = 40)
    {
        var button = ButtonOf(content, label, onClick, width, height);
        if (Application.Current.Resources.TryGetValue("SubtleButtonStyle", out var resource) && resource is Style style)
        {
            button.Style = style;
            button.ClearValue(Control.BackgroundProperty);
        }
        content.IsHitTestVisible = false;
        button.Loaded += ConfigureButtonFeedback;
        // A collapsed control can load before it has a presenter. Its first
        // non-zero arrangement is when the visual actually becomes available.
        button.SizeChanged += ConfigureButtonFeedback;
        return button;
    }

    private void ConfigureButtonFeedback(object sender, object args)
    {
        var button = (Button)sender;
        if (VisualTreeHelper.GetChildrenCount(button) == 0 ||
            VisualTreeHelper.GetChild(button, 0) is not ContentPresenter presenter) return;
        var duration = TimeSpan.FromMilliseconds(167);
        if (!_accessibility.AnimationsEnabled || _captionAccessibility.HighContrast)
            presenter.BackgroundTransition = null;
        else if (presenter.BackgroundTransition?.Duration != duration)
            presenter.BackgroundTransition = new BrushTransition { Duration = duration };
    }
}
