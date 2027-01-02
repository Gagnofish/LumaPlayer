using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    // Run on the installed diagnostic window. Invoke the actual Settings and
    // dialog buttons without sending input to the desktop.
    private async Task CheckAboutAsync()
    {
        static IEnumerable<FrameworkElement> Descendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element) yield return element;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
        static void Invoke(Button button)
        {
            if (FrameworkElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke)
                is not IInvokeProvider invoke) throw new InvalidOperationException("Missing dialog button peer");
            invoke.Invoke();
        }
        static async Task Wait(Func<bool> ready, string label)
        {
            for (int i = 0; i < 80 && !ready(); i++) await Task.Delay(32);
            if (!ready()) throw new TimeoutException(label);
        }

        _page = Location.Settings;
        RenderPage(false);
        var page = (ScrollViewer)_content.Content;
        await Wait(() => page.ScrollableHeight > 0, "Settings layout");
        // Inspect the rendered header, where the pointer states actually paint
        // the stroke. Checking the Expander alone misses header overrides.
        if (!_captionAccessibility.HighContrast)
        {
            foreach (string id in new[] { "SettingsMusicFolders", "SettingsVideoFolders", "SettingsRefresh" })
            {
                var card = Descendants(page).OfType<Expander>().Single(c => AutomationProperties.GetAutomationId(c) == id);
                var header = Descendants(card).OfType<ToggleButton>().Single(b => b.Content == card.Header);
                if (VisualTreeHelper.GetChild(header, 0) is not Grid surface ||
                    surface.BackgroundSizing != BackgroundSizing.InnerBorderEdge || surface.BorderThickness.Left <= 0 ||
                    surface.BorderBrush is not SolidColorBrush outline || outline.Color.A == 0 ||
                    card.BorderBrush is not SolidColorBrush body || body.Color != outline.Color)
                    throw new InvalidOperationException("Inconsistent settings card border on " + id);
                if (card.ActualTheme == ElementTheme.Dark &&
                    (outline.Color.A != 255 || surface.Background is not SolidColorBrush { Color.A: 255 } ||
                     card.Background is not SolidColorBrush { Color.A: 255 }))
                    throw new InvalidOperationException("Translucent dark card corners on " + id);
            }
        }
        page.ChangeView(null, page.ScrollableHeight, null, true);
        await Wait(() => page.VerticalOffset > 0 && Math.Abs(page.VerticalOffset - page.ScrollableHeight) < 2, "About section");
        var offset = page.VerticalOffset;
        var width = page.ActualWidth;
        void CheckPage(string action)
        {
            if (!ReferenceEquals(_content.Content, page) || Math.Abs(page.ActualWidth - width) > 1 ||
                Math.Abs(page.VerticalOffset - offset) > 1)
                throw new InvalidOperationException($"Settings moved during {action} at {_root.ActualWidth} DIP");
        }

        foreach (var (id, title, label) in new[]
        {
            ("AboutShortcuts", Pick("Keyboard shortcuts", "快捷键"), "Ctrl + O"),
            ("AboutUpdates", Pick("Version and updates", "版本与更新"), "Luma Player")
        })
        {
            var button = Descendants(page).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
            button.Focus(FocusState.Programmatic);
            Invoke(button);
            await Wait(() => _aboutDialog?.Content is FrameworkElement { IsLoaded: true, ActualHeight: > 0 }, "Open " + id);
            var dialog = _aboutDialog!;
            var body = (FrameworkElement)dialog.Content;
            if (!Equals(dialog.Title, title) || !Descendants(body).OfType<TextBlock>().Any(t => t.Text.Contains(label)))
                throw new InvalidOperationException("Unexpected dialog content for " + id);
            if (dialog.Parent is not Grid host || host.Parent != _root ||
                host.Background is not SolidColorBrush { Color.A: 0 } || !host.IsHitTestVisible ||
                host.TabFocusNavigation != Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Cycle ||
                host.Children.Count != 1 ||
                Math.Abs(host.ActualWidth - _root.ActualWidth) > 1 ||
                Math.Abs(host.ActualHeight - _root.ActualHeight) > 1)
                throw new InvalidOperationException("Expected a transparent full-window input shield for " + id);

            // Check the applied template as well as the hit target. A smoke
            // layer here would still dim the whole window during the transition.
            DependencyObject? node = body;
            while (node != null && node is not Border { Name: "BackgroundElement" })
                node = VisualTreeHelper.GetParent(node);
            if (node is not Border surface || VisualTreeHelper.GetParent(surface) is not Grid overlay)
                throw new InvalidOperationException("Missing dialog surface for " + id);
            await Wait(() => overlay.Visibility == Visibility.Visible && surface.ActualHeight > 0 &&
                (surface.RenderTransform is not ScaleTransform zoom || Math.Abs(zoom.ScaleX - 1) < .001), "Settle " + id);
            if (Descendants(overlay).OfType<Microsoft.UI.Xaml.Shapes.Rectangle>().Any(r =>
                r.Name == "SmokeLayerBackground" && r.Visibility == Visibility.Visible &&
                r.Fill is not (null or SolidColorBrush { Color.A: 0 })))
                throw new InvalidOperationException("Dialog dimmed the player behind " + id);
            if (overlay.ActualWidth > surface.ActualWidth + 1 || overlay.ActualHeight > surface.ActualHeight + 1)
                throw new InvalidOperationException("Animated layer extends beyond the dialog for " + id);
            void CheckDialogEdge()
            {
                if (surface.Shadow != null || surface.BorderBrush == null || surface.BorderThickness.Left <= 0)
                    throw new InvalidOperationException("Expected a native dialog border without an outer shadow for " + id);
            }
            CheckDialogEdge();
            var center = surface.TransformToVisual(_root).TransformPoint(new(surface.ActualWidth / 2, surface.ActualHeight / 2));
            if (Math.Abs(center.X - _root.ActualWidth / 2) > 2 || Math.Abs(center.Y - _root.ActualHeight / 2) > 2 ||
                surface.ActualWidth > _root.ActualWidth + 1 || surface.ActualHeight > _root.ActualHeight + 1)
                throw new InvalidOperationException("Off-center or clipped dialog " + id);
            if (id == "AboutShortcuts")
            {
                var list = (ScrollViewer)body;
                await Wait(() => list.ScrollableHeight > 0, "Shortcut list viewport");
                list.ChangeView(null, list.ScrollableHeight, null, true);
                await Wait(() => list.VerticalOffset > 0 && Math.Abs(list.VerticalOffset - list.ScrollableHeight) < 2,
                    "Scroll shortcuts to the last row");
            }
            CheckPage(id);
            var close = Descendants(surface).OfType<Button>().Single(b => b.Name == "CloseButton" && b.ActualHeight > 0 &&
                VisualTreeHelper.GetParent(b) is Grid { Name: "CommandSpace" });
            if (id == "AboutUpdates")
            {
                if (Descendants(body).OfType<CheckBox>().Any() ||
                    !Descendants(body).OfType<Button>().Any(b => b.IsEnabled &&
                        AutomationProperties.GetName(b) == Pick("Check for updates", "检查更新")))
                    throw new InvalidOperationException("Expected manual check without an automatic update toggle");
                // Simulate an available release and cancel it without a network
                // request or writing update preferences on the test machine.
                var report = _updateReport = new UpdateReport(_updates.Installed, MpvDistribution.Store,
                    new(ReleaseStatus.Available, new Version(1, 0, 0)), new(ReleaseStatus.Current));
                RefreshUpdates();
                await Wait(() => Descendants(body).OfType<Button>().Any(b => b.IsLoaded &&
                    AutomationProperties.GetName(b) == report.ActionLabel), "Update action");
                Invoke(Descendants(body).OfType<Button>().Single(b => AutomationProperties.GetName(b) == report.ActionLabel));
                await Wait(() => _confirmation == report && dialog.PrimaryButtonText == report.ActionLabel, "Confirm update");
                _root.UpdateLayout();
                CheckDialogEdge();
                Invoke(close);
                await Wait(() => _confirmation == null && Equals(dialog.Title, title), "Cancel update");
                _root.UpdateLayout();
                CheckDialogEdge();
                if (!ReferenceEquals(_aboutDialog, dialog) || _updateDownload != null)
                    throw new InvalidOperationException("Update dialog changed after cancel");
                _updateReport = null;
                RefreshUpdates();
            }
            Invoke(close);
            await Wait(() => _aboutDialog == null && !_modal && !_picking, "Close " + id);
            if (_root.Children.Contains(host)) throw new InvalidOperationException("Stale dialog backdrop after " + id);
            CheckPage("closing " + id);
        }
        _page = Location.Home;
        RenderPage(false);
        StartupLog.Mark($"PASS About dialogs {UiText.LanguageTag}, {_root.ActualWidth} DIP, Settings offset {offset:0}");
    }
}
