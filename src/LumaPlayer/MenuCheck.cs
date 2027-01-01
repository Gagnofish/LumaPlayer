using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    [DllImport("user32")]
    private static extern bool GetClientRect(nint hwnd, out System.Drawing.Rectangle rect);

    // Called only by the explicitly opted-in, silent test clip. No cursor or
    // keyboard simulation. Read the real WinUI layout inside the test process.
    private async Task CheckPlaybackMenusAsync()
    {
        var surface = _surface ?? throw new InvalidOperationException("No video surface");
        (int, int) Viewport()
        {
            if (!GetClientRect(surface.Handle, out var rect)) throw new InvalidOperationException("No viewport");
            return (rect.Width, rect.Height);
        }
        var size = Viewport();
        void Stable()
        {
            if (Viewport() != size || _panel.Visibility != Collapsed || size.Item1 <= 0 || size.Item2 <= 0)
                throw new InvalidOperationException("Video viewport changed");
        }
        static void Require(bool ok, string note)
        {
            if (!ok) throw new InvalidOperationException(note);
        }
        static string Name(MenuFlyoutItemBase item) => item switch
        {
            MenuFlyoutItem command => command.Text, MenuFlyoutSubItem nested => nested.Text, _ => "-"
        };
        static MenuFlyoutSubItem Sub(IList<MenuFlyoutItemBase> items, string name) =>
            items.OfType<MenuFlyoutSubItem>().Single(sub => sub.Text == name);
        static void Labels(IList<MenuFlyoutItemBase> items, params string[] expected)
        {
            Require(items.Select(Name).SequenceEqual(expected), "Menu mismatch " + string.Join("/", items.Select(Name)));
        }
        static Grid Root(MenuFlyoutItemBase item) =>
            VisualTreeHelper.GetChild(item, 0) as Grid ?? throw new InvalidOperationException("Menu not arranged");
        static TextBlock? RowText(DependencyObject node)
        {
            if (node is TextBlock { Name: "TextBlock" } text) return text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (RowText(VisualTreeHelper.GetChild(node, i)) is { } nested) return nested;
            return null;
        }
        static void Rail(IList<MenuFlyoutItemBase> items)
        {
            var active = items.OfType<ToggleMenuFlyoutItem>().Single(row => row.IsChecked);
            var grid = Root(active);
            Require(grid.Children.OfType<Border>().Any(bar => bar.Name == "SelectionBar" && bar.ActualHeight > 0)
                && grid.Children.OfType<FontIcon>().All(icon => icon.Name != "CheckGlyph" || icon.Visibility == Collapsed),
                "Missing selection rail");
        }
        async Task Inspect(MenuFlyout menu, Button anchor, params string[] path)
        {
            menu.ShowAt(anchor);
            try
            {
                await Task.Delay(250);
                var items = menu.Items;
                foreach (string name in path)
                {
                    var parent = Sub(items, name);
                    var peer = FrameworkElementAutomationPeer.CreatePeerForElement(parent);
                    if (peer?.GetPattern(PatternInterface.ExpandCollapse) is not IExpandCollapseProvider expand)
                        throw new InvalidOperationException("No expand pattern " + name);
                    expand.Expand();
                    await Task.Delay(280);
                    items = parent.Items;
                }
                Require(items.Count > 0 && items.All(i => i.IsLoaded && i.ActualHeight > 0), "Unmeasured " + string.Join("/", path));
                if (path.LastOrDefault() is "速度" or "字幕样式" or "音频输出设备") Rail(items);
                var first = items[0];
                var presenter = VisualTreeHelper.GetParent(first) as FrameworkElement;
                var scale = _root.XamlRoot.RasterizationScale;
                string label = path.Length == 0 ? Name(first) : string.Join("/", path);
                var grid = Root(first);
                var xOffsets = items.Where(i => i is not MenuFlyoutSeparator).Select(item =>
                {
                    var text = RowText(Root(item)) ?? throw new InvalidOperationException("No menu label");
                    return Math.Round(text.TransformToVisual(presenter).TransformPoint(new()).X * scale);
                }).ToArray();
                Require(xOffsets.Max() - xOffsets.Min() <= 1, "Menu text not aligned " + label);
                StartupLog.Mark($"Menu {label} rows={items.Count} content={grid.ActualWidth*scale:0}x{grid.ActualHeight*scale:0} height={presenter?.ActualHeight*scale:0} left={string.Join(",", xOffsets)}");
                Stable();
            }
            finally { menu.Hide(); }
            await Task.Delay(180);
        }

        await Task.Delay(200);
        var tree = new MenuFlyout();
        MoreCommands(tree, true);
        Labels(Sub(tree.Items, "速度").Items, "0.25 ×", "0.5 ×", "1 ×", "1.5 ×", "2 ×");
        Labels(Sub(tree.Items, "视频设置").Items, "旋转视频", "缩放填充", "视频增强功能");
        var extra = Sub(tree.Items, "播放选项").Items;
        Labels(extra, "音频输出设备", "字幕同步", "更多速度", "画面缩放", "媒体信息");
        Labels(Sub(extra, "更多速度").Items, "0.75 ×", "1.25 ×", "1.75 ×", "3 ×");
        Require(Sub(extra, "音频输出设备").Items[0] is ToggleMenuFlyoutItem { Text: "系统默认设备" }, "No default device");
        var library = new MenuFlyout();
        FileCommands(library, CurrentFile!, () => { });
        Labels(Sub(library.Items, "添加到").Items.Take(3).ToList(), "播放队列", "-", "新建播放列表");
        var tracks = new MenuFlyout();
        CaptionCommands(tracks.Items);
        Labels(Sub(tracks.Items, "字幕样式").Items, "Default", "White on black", "Small caps", "Large text", "Yellow on blue", "字幕设置");
        Require(tracks.Items.OfType<ToggleMenuFlyoutItem>().Count() == 1 + _player!.Tracks.Count, "Track list mismatch");
        StartupLog.Mark("PASS menu hierarchy");
        await Inspect((MenuFlyout)_more.Flyout, _more, "速度");
        await Inspect((MenuFlyout)_more.Flyout, _more, "视频设置");
        await Inspect((MenuFlyout)_caption.Flyout, _caption);
        await Inspect((MenuFlyout)_caption.Flyout, _caption, "字幕样式");
        await Inspect((MenuFlyout)_stage.ContextFlyout, _more, "播放选项", "音频输出设备");
        await Inspect((MenuFlyout)_stage.ContextFlyout, _more, "播放选项", "更多速度");
        await Inspect(library, _more, "添加到");
        _caption.Visibility = Collapsed;
        try { await Inspect((MenuFlyout)_more.Flyout, _more, "语言和字幕", "字幕样式"); }
        finally { FitTransport(); }

        foreach (bool queue in new[] { false, true })
        {
            var open = OpenCommands(queue);
            open.ShouldConstrainToRootBounds = false;
            await Inspect(open, _more);
            if (queue) Labels(open.Items, "添加文件到播放队列", "添加文件夹到播放队列", "从 URL 将媒体添加到播放队列");
            else Labels(open.Items, "打开文件", "打开文件夹", "打开 URL");
        }
        var dialog = EqualizerDialog();
        _modal = true;
        _surface?.Hide();
        try
        {
            var closing = dialog.ShowAsync();
            await Task.Delay(440);
            var eq = (StackPanel)((StackPanel)dialog.Content).Children[1];
            var row = (StackPanel)((ScrollViewer)eq.Children[1]).Content;
            var bands = row.Children.OfType<StackPanel>().Select(band => (Slider)band.Children[0]).ToList();
            Require(bands.Count == 9 && bands.All(slider => slider.ActualHeight >= 119), "Equalizer height");
            var preset = (ComboBox)((StackPanel)eq.Children[0]).Children[1];
            Require(preset.SelectedIndex == 0 && preset.ActualWidth >= 85, "Preset width");
            StartupLog.Mark($"PASS equalizer {bands.Count} bands, height {bands[0].ActualHeight:0} DIP");
            dialog.Hide();
            await closing;
        }
        finally { _modal = false; MoveVideo(); }
        var body = EnhancementControls();
        var popup = ShowAdjustment(body);
        await Task.Delay(250);
        double compact = body.ActualHeight;
        var box = ((Grid)body.Children.Last()).Children.OfType<CheckBox>().Single();
        box.IsChecked = true;
        await Task.Delay(250);
        var expanded = body.ActualHeight;
        Require(expanded > compact, "Advanced controls did not expand");
        Stable();
        box.IsChecked = false;
        popup.Hide();
        await Task.Delay(200);
        StartupLog.Mark($"PASS menus, enhancements {compact:0} to {expanded:0} DIP");

        // Advance the production animation through both curves on the UI
        // thread. Compositor frames can be throttled on an inactive desktop.
        foreach (bool show in new[] { false, true })
        {
            long now = Environment.TickCount64;
            _motion.Target(show, now, true);
            int duration = show ? ChromeMotion.ShowMs : ChromeMotion.HideMs;
            for (int step = 0; step <= 10; step++)
            {
                _motion.Tick(now + duration * step / 10);
                DrawChrome();
                Stable();
            }
            Require(!_motion.Running, "Animation did not complete");
        }
        RevealControls();
        StartupLog.Mark($"PASS 22 chrome samples, viewport {size}");
    }
}
