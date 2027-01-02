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
        return button;
    }

    private void ConfigureButtonFeedback(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        if (VisualTreeHelper.GetChildrenCount(button) > 0 &&
            VisualTreeHelper.GetChild(button, 0) is ContentPresenter presenter)
            presenter.BackgroundTransition = _accessibility.AnimationsEnabled && !_captionAccessibility.HighContrast
                ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(167) } : null;
    }
}
