using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    [DllImport("user32")]
    private static extern bool GetClientRect(nint hwnd, out System.Drawing.Rectangle rect);

    // The bundled diagnostic clip has two subtitle tracks. Changes must not
    // replace rows under the pointer, but must be reflected on the next open.
    private async Task CheckCaptionCacheAsync(MpvPlayer p)
    {
        static async Task Wait(Func<bool> ready, string message)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(32);
            if (!ready()) throw new TimeoutException("Caption menu " + message);
        }

        var menu = (MenuFlyout)_caption.Flyout;
        var original = p.ShowingSubtitles ? p.SubtitleTrackId : null;
        int alternate = p.Tracks.First(t => t.Type == "sub" && t.Id != original).Id;
        bool Ready() => !_captionsOpen && _captionState == CaptionSnapshot(p);
        await Wait(Ready, "preparation");
        var first = menu.Items[0];
        int entries = _flyoutEntrances;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var intervals = new List<double>();
        double previous = 0;
        void Frame(object? sender, object args)
        {
            var now = clock.Elapsed.TotalMilliseconds;
            if (previous > 0) intervals.Add(now - previous);
            previous = now;
        }
        CompositionTarget.Rendering += Frame;
        try
        {
            ShowCaptions();
            double showMs = clock.Elapsed.TotalMilliseconds;
            await Wait(() => first.IsLoaded && first.ActualHeight > 0, "layout");
            double layoutMs = clock.Elapsed.TotalMilliseconds;
            await Task.Delay(300);
            if (_flyoutEntrances - entries != (_accessibility.AnimationsEnabled ? 1 : 0))
                throw new InvalidOperationException("Unexpected caption menu animation count");
            p.SetSubtitleTrack(alternate);
            await Wait(() => p.ShowingSubtitles && p.SubtitleTrackId == alternate, "track change");
            if (!ReferenceEquals(first, menu.Items[0]))
                throw new InvalidOperationException("Caption rows replaced while open");
            intervals.Sort();
            var pacing = intervals.Count == 0 ? "no UI samples" :
                $"{intervals.Count} UI intervals, median={intervals[intervals.Count / 2]:F1}ms max={intervals[^1]:F1}ms";
            StartupLog.Mark($"Caption menu {UiText.LanguageTag} ShowAt={showMs:F1}ms observed layout={layoutMs:F1}ms, {pacing}");
        }
        finally
        {
            CompositionTarget.Rendering -= Frame;
            menu.Hide();
        }
        await Wait(Ready, "refresh after track change");
        var refreshed = menu.Items[0];
        var ids = p.Tracks.Where(t => t.Type == "sub").Select(t => t.Id).ToList();
        var rows = menu.Items.OfType<ToggleMenuFlyoutItem>().Take(ids.Count + 1).ToList();
        if (ReferenceEquals(first, refreshed) || rows.Count != ids.Count + 1 ||
            rows.Count(r => r.IsChecked) != 1 || !rows[ids.IndexOf(alternate) + 1].IsChecked)
            throw new InvalidOperationException("Caption selection is stale");

        clock.Restart();
        ShowCaptions();
        double reopenMs = clock.Elapsed.TotalMilliseconds;
        try
        {
            await Wait(() => refreshed.IsLoaded && refreshed.ActualHeight > 0 && _flyouts[_caption], "reopen");
            if (_flyoutEntrances - entries != (_accessibility.AnimationsEnabled ? 2 : 0))
                throw new InvalidOperationException("Unexpected caption menu animation on reopen");
            if (!ReferenceEquals(refreshed, menu.Items[0]))
                throw new InvalidOperationException("Prepared caption rows were discarded");
        }
        finally { menu.Hide(); }
        await Wait(() => !_captionsOpen, "close");
        p.SetSubtitleTrack(original);
        await Wait(() => (p.ShowingSubtitles ? p.SubtitleTrackId : null) == original && Ready(), "restore");
        StartupLog.Mark($"PASS caption menu {UiText.LanguageTag} reuse and live track refresh, reopen ShowAt={reopenMs:F1}ms");
    }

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
            if (Viewport() != size || _aboutDialog != null || size.Item1 <= 0 || size.Item2 <= 0)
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
        static IEnumerable<string> Entries(IList<MenuFlyoutItemBase> items)
        {
            foreach (var item in items)
            {
                yield return $"{item.GetType().Name} {Name(item)} {item.IsEnabled} {(item as ToggleMenuFlyoutItem)?.IsChecked}";
                if (item is MenuFlyoutSubItem sub)
                    foreach (var entry in Entries(sub.Items)) yield return "  " + entry;
            }
        }
        var captionsTitle = Pick("Languages and captions", "语言和字幕");
        var captionSettings = Pick("Caption settings", "字幕设置");
        var audioSettings = Pick("Audio settings", "音频设置");
        var captionEntries = Array.Empty<string>();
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
            int entries = _flyoutEntrances;
            menu.ShowAt(anchor);
            try
            {
                await Task.Delay(250);
                var items = menu.Items;
                if (menu == _caption.Flyout)
                    Require(Entries(items).SequenceEqual(captionEntries), "Caption button and shortcut menus differ");
                foreach (string name in path)
                {
                    var parent = Sub(items, name);
                    var peer = FrameworkElementAutomationPeer.CreatePeerForElement(parent);
                    if (peer?.GetPattern(PatternInterface.ExpandCollapse) is not IExpandCollapseProvider expand)
                        throw new InvalidOperationException("No expand pattern " + name);
                    expand.Expand();
                    await Task.Delay(280);
                    items = parent.Items;
                    for (DependencyObject? node = items[0]; node != null; node = VisualTreeHelper.GetParent(node))
                    {
                        if (node is not MenuFlyoutPresenter panel) continue;
                        Require(VisualTreeHelper.GetChild(panel, 0) is not Border { Transitions.Count: > 0 } &&
                            panel.Parent is not Microsoft.UI.Xaml.Controls.Primitives.Popup { ChildTransitions.Count: > 0 },
                            "Duplicate submenu transition " + name);
                        break;
                    }
                    if (name == captionsTitle)
                        Require(Entries(items).SequenceEqual(captionEntries), "Compact caption menu differs");
                }
                int expected = _accessibility.AnimationsEnabled ? path.Length + 1 : 0;
                Require(_flyoutEntrances - entries == expected,
                    $"Expected {expected} panel entrances, got {_flyoutEntrances - entries} for {string.Join("/", path)}");
                Require(items.Count > 0 && items.All(i => i.IsLoaded && i.ActualHeight > 0), "Unmeasured " + string.Join("/", path));
                if (path.LastOrDefault() is { } current &&
                    new[] { Pick("Speed", "速度"), captionSettings, audioSettings, Pick("Chapters", "章节") }.Contains(current))
                    Rail(items);
                var first = items[0];
                var presenter = VisualTreeHelper.GetParent(first) as FrameworkElement;
                var scale = _root.XamlRoot.RasterizationScale;
                string label = path.Length == 0 ? Name(first) : string.Join("/", path);
                var grid = Root(first);
                var xOffsets = items.Where(i => i is not MenuFlyoutSeparator).Select(item =>
                {
                    var text = RowText(Root(item)) ?? throw new InvalidOperationException("No menu label");
                    if (!item.IsHitTestVisible && !_captionAccessibility.HighContrast)
                    {
                        bool dark = item.ActualTheme == ElementTheme.Dark;
                        Require(text.Foreground is SolidColorBrush ink && ink.Color.A >= 140 &&
                            (dark ? ink.Color.R > 180 : ink.Color.R < 80), "Unreadable group label " + Name(item));
                    }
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
        Labels(Sub(tree.Items, Pick("Speed", "速度")).Items, "0.25 ×", "0.5 ×", "0.75 ×", "1 ×", "1.25 ×",
            "1.5 ×", "1.75 ×", "2 ×", "3 ×");
        Labels(Sub(tree.Items, Pick("Video settings", "视频设置")).Items, Pick("Rotate video", "旋转视频"),
            Pick("Zoom", "画面缩放"), Pick("Zoom to fill", "缩放填充"), Pick("Video enhancements", "视频增强功能"));
        var subtitleTiming = Pick("Subtitle sync and position", "字幕同步与位置");
        var more = new MenuFlyout();
        MoreCommands(more, false);
        foreach (var menu in new[] { tree, more })
        {
            Require(!menu.Items.Any(item => Name(item) == Pick("Playback options", "播放选项") ||
                Name(item) == captionsTitle || Name(item) == Pick("Media info", "媒体信息")),
                "Duplicated playback commands");
            Labels(Sub(menu.Items, SeekMenuTitle).Items, TimeTitle, Pick("Previous frame", "上一帧"),
                Pick("Next frame", "下一帧"), "-", StartSegmentTitle);
            var chapters = Sub(menu.Items, Pick("Chapters", "章节")).Items;
            Require(chapters.Count == 6 && chapters[1] is ToggleMenuFlyoutItem
                { Text: "Center and LFE", KeyboardAcceleratorTextOverride: "0:00:04" }, "Chapter labels");
        }
        var library = new MenuFlyout();
        FileCommands(library, CurrentFile!, () => { });
        Labels(Sub(library.Items, Pick("Add to", "添加到")).Items.Take(3).ToList(), Pick("Play queue", "播放队列"), "-", Pick("New playlist", "新建播放列表"));
        // Invoke the keyboard handler in-process. The direct button and nested
        // menu are opened separately below and must match down to track state.
        var tracks = (MenuFlyout)_caption.Flyout;
        ShowCaptions();
        try
        {
            await Task.Delay(250);
            Require(tracks.Items.Count > 0 && tracks.Items.All(i => i.IsLoaded), "Missing shared caption menu");
            captionEntries = Entries(tracks.Items).ToArray();
        }
        finally { tracks.Hide(); }
        await Task.Delay(180);
        Labels(tracks.Items.Where(i => i is not ToggleMenuFlyoutItem).ToList(), Pick("Captions", "字幕"),
            Pick("Choose subtitle file", "选择字幕文件"), captionSettings, "-", Pick("Audio", "音频"), audioSettings);
        Labels(Sub(tracks.Items, captionSettings).Items, subtitleTiming, "-", Pick("Caption style", "字幕样式"),
            Pick("Default", "默认"), Pick("White on black", "黑底白字"), Pick("Small caps", "小型大写字母"),
            Pick("Large text", "大号文本"), Pick("Yellow on blue", "蓝底黄字"), "-", Pick("Windows caption settings", "Windows 字幕设置"));
        var audio = Sub(tracks.Items, audioSettings).Items;
        Labels(audio.Where(i => i is not ToggleMenuFlyoutItem).ToList(), Pick("Audio sync", "音画同步"),
            "-", Pick("Audio output device", "音频输出设备"));
        Require(audio.OfType<ToggleMenuFlyoutItem>().First().Text == Pick("System default device", "系统默认设备"),
            "No default audio device");
        Require(tracks.Items.OfType<ToggleMenuFlyoutItem>().Count() == 1 + _player!.Tracks.Count, "Track list mismatch");
        StartupLog.Mark("PASS menu hierarchy");
        await Inspect((MenuFlyout)_more.Flyout, _more, Pick("Speed", "速度"));
        await Inspect((MenuFlyout)_more.Flyout, _more, Pick("Video settings", "视频设置"));
        await Inspect((MenuFlyout)_caption.Flyout, _caption);
        await Inspect((MenuFlyout)_caption.Flyout, _caption, captionSettings);
        await Inspect((MenuFlyout)_caption.Flyout, _caption, audioSettings);
        await Inspect((MenuFlyout)_stage.ContextFlyout, _more, Pick("Chapters", "章节"));
        await Inspect((MenuFlyout)_stage.ContextFlyout, _more, SeekMenuTitle);
        await CheckTimingAsync(_player!);
        Stable();
        await Inspect(DynamicMenu(menu => FileCommands(menu, CurrentFile!, () => { })), _more, Pick("Add to", "添加到"));
        _caption.Visibility = Collapsed;
        try
        {
            await Inspect((MenuFlyout)_more.Flyout, _more, captionsTitle, captionSettings);
            await Inspect((MenuFlyout)_more.Flyout, _more, captionsTitle, audioSettings);
        }
        finally { FitTransport(); }
        StartupLog.Mark("PASS shared caption menu, button, shortcuts and compact overflow");

        var open = OpenCommands();
        open.ShouldConstrainToRootBounds = false;
        await Inspect(open, _more);
        Labels(open.Items, Pick("Open file", "打开文件"), Pick("Open folder", "打开文件夹"), Pick("Open URL", "打开 URL"));
        foreach (var target in new[] { QueueTarget, new AddTarget("Test") })
        {
            var menu = OpenCommands(target);
            Labels(menu.Items, Pick("Files", "文件"), Pick("Folder", "文件夹"), "URL");
            Require(menu.Items.OfType<MenuFlyoutItem>().All(item =>
                string.IsNullOrEmpty(item.KeyboardAcceleratorTextOverride) && item.KeyboardAccelerators.Count == 0),
                "Unexpected shortcut in the Add files menu");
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

    private async Task CheckTimingAsync(MpvPlayer player)
    {
        static void Invoke(Button button)
        {
            if (FrameworkElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke)
                is not IInvokeProvider invoke) throw new InvalidOperationException("Missing invocation pattern");
            invoke.Invoke();
        }
        static async Task WaitUntil(Func<bool> ready, string action)
        {
            for (int i = 0; i < 40; i++)
            {
                if (ready()) return;
                await Task.Delay(75);
            }
            throw new InvalidOperationException("Timing check: " + action);
        }
        foreach (bool audio in new[] { true, false })
        {
            var body = TimingControls(player, audio);
            var popup = ShowAdjustment(body);
            try
            {
                await Task.Delay(300);
                var row = (Grid)body.Children[1];
                var buttons = row.Children.OfType<Button>().ToArray();
                if (!body.IsLoaded || row.ActualWidth < 200 || buttons.Any(b => b.ActualHeight < 20) ||
                    row.Children.OfType<TextBlock>().Single().IsTextTrimmed)
                    throw new InvalidOperationException("Timing controls clipped");
                Invoke(buttons[1]);
                await WaitUntil(() => audio ? Math.Abs(player.AudioDelay - .05) < .001 :
                    Math.Abs(player.SubtitleDelay - .1) < .001, "delay");
                Invoke(buttons[2]);
                if (!audio)
                {
                    var slider = body.Children.OfType<Slider>().Single();
                    slider.Value = 8;
                    await WaitUntil(() => player.SubtitleLift == 8, "lift");
                    Invoke(((Grid)body.Children[3]).Children.OfType<Button>().Single());
                }
                await WaitUntil(() => player.AudioDelay == 0 && player.SubtitleDelay == 0 &&
                    player.SubtitleLift == 0, "reset");
                StartupLog.Mark($"PASS {(audio ? "audio" : "subtitle")} timing controls {body.ActualWidth}x{body.ActualHeight}");
            }
            finally { popup.Hide(); }
            await Task.Delay(180);
        }
    }
}
