using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Let WinUI position the popup and own focus, light dismissal, shadow
    // and acrylic. Animate a single content visual inside the fixed border,
    // without repeatedly moving the popup HWND or arranging its items.
    private Flyout WithMotion(Flyout popup)
    {
        popup.AreOpenCloseAnimationsEnabled = false;
        if (popup.Content is FrameworkElement content) content.Loaded += EnterFlyout;
        return popup;
    }

    private void PreparePanel(IList<MenuFlyoutItemBase> items, bool nested = false)
    {
        // Attach once when building rows, including cached track lists.
        // Each submenu creates its own presenter only when opened.
        if (items.Count == 0) return;
        if (nested) items[0].Loading += PrepareSubmenu;
        items[0].Loaded += EnterFlyout;
        foreach (var child in items.OfType<MenuFlyoutSubItem>()) PreparePanel(child.Items, nested: true);
    }

    private int _flyoutEntrances;

    private static void PrepareSubmenu(FrameworkElement sender, object args)
    {
        // MenuFlyoutSubItem adds a theme transition in its first SizeChanged
        // handler, independently of the flyout's AreOpenCloseAnimationsEnabled.
        // Loaded is too late: the compositor has already queued that motion.
        for (DependencyObject? node = sender; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not MenuFlyoutPresenter presenter) continue;
            presenter.SizeChanged -= OnSubmenuMeasured;
            presenter.SizeChanged += OnSubmenuMeasured;
            return;
        }
    }

    private static void OnSubmenuMeasured(object sender, SizeChangedEventArgs args)
    {
        var presenter = (MenuFlyoutPresenter)sender;
        presenter.SizeChanged -= OnSubmenuMeasured;
        // Windowed popups animate the inner border. Constrained popups
        // animate the presenter's parent instead.
        if (VisualTreeHelper.GetChildrenCount(presenter) == 1 &&
            VisualTreeHelper.GetChild(presenter, 0) is Border { Transitions.Count: > 0 } border)
            border.Transitions.Clear();
        else if (presenter.Parent is Popup popup) popup.ChildTransitions?.Clear();
    }

    private void EnterFlyout(object sender, RoutedEventArgs args)
    {
        if (!_accessibility.AnimationsEnabled || _closing) return;
        var node = (DependencyObject)sender;
        while (VisualTreeHelper.GetParent(node) is { } parent)
        {
            if (parent is MenuFlyoutPresenter or FlyoutPresenter)
            {
                if (node is not Border { Child: ScrollViewer panel }) return;
                AnimatePanel(panel);
                return;
            }
            node = parent;
        }
    }

    private void AnimatePanel(ScrollViewer panel)
    {
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(panel, true);
            var visual = ElementCompositionPreview.GetElementVisual(panel);
            var compositor = visual.Compositor;
            // Don't spend most of the curve in the first two frames. A
            // shallow flyout needs less travel than a list of tracks.
            var ease = compositor.CreateCubicBezierEasingFunction(new(.21f, .31f), new(.4f, 1));
            float distance = Math.Clamp((float)panel.ActualHeight * .12f, 16, 24);
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0, new Vector3(0, distance, 0));
            move.InsertKeyFrame(1, Vector3.Zero, ease);
            move.Duration = TimeSpan.FromMilliseconds(250);
            move.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, 1, ease);
            fade.Duration = TimeSpan.FromMilliseconds(175);
            fade.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            panel.Unloaded -= ResetPanel;
            panel.Unloaded += ResetPanel;
            visual.StartAnimation("Translation", move);
            visual.StartAnimation("Opacity", fade);
            _flyoutEntrances++;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or ArgumentException)
        {
            StartupLog.Mark($"Flyout motion unavailable ({error.HResult:X8})");
        }
    }

    private static void ResetPanel(object sender, RoutedEventArgs args)
    {
        var panel = (ScrollViewer)sender;
        panel.Unloaded -= ResetPanel;
        if (panel.IsLoaded) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(panel);
            visual.StopAnimation("Translation");
            visual.StopAnimation("Opacity");
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            // The popup's composition host may already be gone at shutdown.
        }
    }
}
