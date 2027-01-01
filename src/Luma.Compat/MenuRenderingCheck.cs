using Luma.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma.Compat;

public partial class PlayerShell
{
    // Called only by the dedicated Windows UI diagnostic. The popup must be
    // attached to the real button, since that affects inherited typography.
    private async Task CheckMenuRenderingAsync()
    {
        await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.ContextIdle);
        await CheckVideoClipAsync();
        if (Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_MENUS") == "1") CheckCascadingMenus();
        if (Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_CURSOR") == "1" &&
            Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_PLAYBACK") == "1")
            await CheckPlaybackAsync();
        var menu = SubtitleMenu(null);
        // The normal track row mixes a user label, a language and a codec.
        Choice(menu, "简体中文  ·  zh  ·  SRT 2", () => { }, false);
        var previous = Sub.Visibility;
        try
        {
            Sub.Visibility = Visibility.Visible;
            UpdateLayout();
            await CheckVolumeAsync();
            Popup(Sub, menu);
            await Dispatcher.InvokeAsync(menu.UpdateLayout, DispatcherPriority.ContextIdle);
            await Dispatcher.InvokeAsync(() => VerifyMenuGlyphs(menu), DispatcherPriority.ApplicationIdle);
            StartupLog.Mark("菜单字形检查通过");
        }
        finally
        {
            menu.IsOpen = false;
            Sub.Visibility = previous;
        }
    }

    private async Task CheckPlaybackAsync()
    {
        // Use a silent test player without selecting an item in the library.
        // The normal UI timer drains mpv events while this method is awaiting.
        static async Task WaitUntil(Func<bool> ready, string action)
        {
            for (int i = 0; i < 80; i++)
            {
                if (ready()) return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException("Playback check: " + action);
        }
        Video.Visibility = Visibility.Visible;
        try
        {
            UpdateLayout();
            SetupPlayer();
            var p = _mpv!;
            var surface = (Surface)Video.Children[0];
            UpdateLayout();
            p.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "Luma-test.mkv"));
            await WaitUntil(() => p.CanAdjustAudio && p.Chapters.Count == 6 && surface.Frame != null, "load");
            p.SetPaused(true);
            p.SetSubtitleTrack(p.Tracks.First(t => t.Type == "sub").Id);
            var options = new MenuItem();
            AdditionalOptions(options, p);
            var rows = options.Items.OfType<MenuItem>().ToArray();
            if (!rows.Select(row => row.Header as string).SequenceEqual(
                    ["音频输出设备", "音画同步", "字幕同步", "章节", "更多速度", "画面缩放", "媒体信息"]) ||
                rows[3].Items[1] is not MenuItem { Header: "中置与低频", InputGestureText: "0:00:04" } chapter)
                throw new InvalidOperationException("Playback options");
            chapter.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitUntil(() => p.Paused && p.Chapter == 1 && Math.Abs(p.Position - 4) < .12, "chapter");
            if (!Video.ForceCursor || Video.Cursor != System.Windows.Input.Cursors.Arrow)
                throw new InvalidOperationException("Playback pointer");
            foreach (double progress in new[] { 1, .5, 0, 1 })
            {
                SetValue(ChromeProgressProperty, progress);
                UpdateLayout();
                var frame = surface.Frame!.Value;
                await WaitUntil(() => p.SubtitleTrackId != null &&
                    Math.Abs(p.SubtitlePosition - 100d * frame.Bottom / frame.Height) <= .06, "subtitle placement");
            }
            foreach (bool audio in new[] { true, false })
            {
                SyncTiming(p, audio);
                await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.ContextIdle);
                if (_adjustments?.Child is not Border { Child: ScrollViewer { Content: StackPanel body } } ||
                    !body.IsVisible || body.ActualWidth < 200)
                    throw new InvalidOperationException("Timing panel");
                var buttons = ((StackPanel)body.Children[1]).Children.OfType<Button>().ToArray();
                buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntil(() => audio ? Math.Abs(p.AudioDelay - .05) < .001 :
                    Math.Abs(p.SubtitleDelay - .1) < .001, "timing");
                buttons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!audio)
                {
                    var slider = body.Children.OfType<Slider>().Single();
                    slider.Value = 8;
                    await WaitUntil(() => p.SubtitleLift == 8, "lift");
                    slider.Value = 0;
                }
                await WaitUntil(() => p.AudioDelay == 0 && p.SubtitleDelay == 0, "reset");
                _adjustments.IsOpen = false;
            }
            StartupLog.Mark("PASS WPF cursor, chapter, sync, lift and subtitle placement");
        }
        finally
        {
            if (_adjustments != null) _adjustments.IsOpen = false;
            if (_mpv != null) await _mpv.DisposeAsync();
            _mpv = null;
            SetValue(ChromeProgressProperty, 1d);
            Video.Visibility = Visibility.Hidden;
        }
    }

    private void CheckCascadingMenus()
    {
        // Inspect the compact three-level structure without invoking system commands.
        var menu = NewMenu();
        var languages = Add(menu, "语言和字幕", icon: "\uED1F");
        AddTracks(languages, null);
        var styles = languages.Items.OfType<MenuItem>().Single(row => row.Header as string == "字幕样式");
        var rows = styles.Items.OfType<MenuItem>().ToArray();
        if (!rows.Select(row => row.Header as string).SequenceEqual(CaptionStyles.Append("字幕设置")) ||
            rows.Count(row => row.IsChecked) != 1 || !rows[0].IsChecked)
            throw new InvalidOperationException("三级字幕样式菜单异常。");
        var queue = PlaylistTargets(menu, ["example.mp4"], offerQueue: true);
        if (queue.Items.Count < 3 || queue.Items[0] is not MenuItem { Header: "播放队列" } ||
            queue.Items[1] is not Separator || queue.Items[2] is not MenuItem { Header: "新建播放列表" })
            throw new InvalidOperationException("添加到子菜单异常。");
        var idle = PlaybackMenu(context: false);
        if (!idle.Items.OfType<MenuItem>().Select(row => row.InputGestureText).SequenceEqual(["Ctrl+O", "Ctrl+Q"]))
            throw new InvalidOperationException("空闲菜单的快捷键异常。");
        StartupLog.Mark("二级、三级菜单检查通过");
    }

    private async Task CheckVolumeAsync()
    {
        static double Center(FrameworkElement element) =>
            element.PointToScreen(new Point(0, element.ActualHeight / 2)).Y;
        static void Aligned(Button button, FrameworkElement reference)
        {
            if (button.Content is not FrameworkElement glyph || !glyph.IsVisible ||
                Math.Abs(Center(glyph) - Center(reference)) > 1)
                throw new InvalidOperationException($"图标位置异常 {button.Name}");
        }

        foreach (Button button in RightKeys.Children)
            if (button.IsVisible) Aligned(button, RightKeys);
        Sound.IsOpen = true;
        try
        {
            await Dispatcher.InvokeAsync(Volume.UpdateLayout, DispatcherPriority.ContextIdle);
            if (Volume.Template.FindName("PART_Track", Volume) is not Track track || !track.Thumb.IsVisible)
                throw new InvalidOperationException("音量滑块未显示。");
            Aligned(MuteToggle, track.Thumb);
            Volume.Value = 30;
            MuteClick(MuteToggle, new RoutedEventArgs());
            if (!_muted || Level.Text != "30" || Mute.Content is not FrameworkElement speaker ||
                MuteToggle.Content is not FrameworkElement toggle || !Equals(speaker.Tag, toggle.Tag))
                throw new InvalidOperationException("音量图标未同步。");
            Volume.Value = 0;
            MuteClick(MuteToggle, new RoutedEventArgs());
            if (_muted || Volume.Value != 30) throw new InvalidOperationException("无法恢复音量。");
            StartupLog.Mark("音量图标检查通过");
        }
        finally
        {
            Sound.IsOpen = false;
            Volume.Value = 100;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);

    [DllImport("user32")]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

    [DllImport("user32")]
    private static extern int GetWindowRgnBox(nint hwnd, out NativeRect rect);

    // Exercise the actual HWND and layout in the existing Windows diagnostic.
    // No decoder or test media is required and disabled animations are fine.
    private async Task CheckVideoClipAsync()
    {
        using var host = new Surface { Focusable = false };
        Video.Children.Add(host);
        Video.Visibility = Visibility.Visible;
        try
        {
            ArrangeChrome();
            await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.ContextIdle);
            if (!GetWindowRect(host.Handle, out var initial) || initial.Bottom <= initial.Top)
                throw new InvalidOperationException("视频窗口不可用。");
            int fullHeight = initial.Bottom - initial.Top;
            foreach (double progress in new[] { 1, .5, 0, .25, 1 })
            {
                SetValue(ChromeProgressProperty, progress);
                UpdateLayout();
                if (!GetWindowRect(host.Handle, out var current) || current != initial)
                    throw new InvalidOperationException("播放栏显隐时视频窗口大小或位置发生变化。");
                var region = GetWindowRgnBox(host.Handle, out var bounds);
                var bottom = region == 0 ? 0 : fullHeight - bounds.Bottom;
                double expected = Controls.ActualHeight * progress * fullHeight / host.ActualHeight;
                if (Math.Abs(bottom - expected) > 1)
                    throw new InvalidOperationException("播放栏与视频窗口显示区域不一致。");
            }
        }
        finally
        {
            SetValue(ChromeProgressProperty, 1d);
            Video.Visibility = Visibility.Hidden;
            Video.Children.Remove(host);
        }
    }

    private static void VerifyMenuGlyphs(ContextMenu menu)
    {
        if (!menu.IsOpen || !menu.IsVisible)
            throw new InvalidOperationException("字幕菜单未显示。");

        var entries = menu.Items.OfType<MenuItem>().ToArray();
        if (!entries.Any(entry => entry.Header as string == "关" && entry.IsChecked) ||
            !entries.Any(entry => entry.Header as string == "无可用音频" && !entry.IsEnabled))
            throw new InvalidOperationException("未找到字幕菜单中的中文选项。");

        foreach (var entry in entries)
        {
            if (entry.Header is not string label || label.Length == 0) continue;
            // Restrict the check to the actual header, excluding check marks
            // and other icon glyphs supplied by the active control template.
            var blocks = HeaderBlocks(entry).Where(t => t.IsVisible && t.Text == label);
            var runs = blocks.SelectMany(t => Runs(VisualTreeHelper.GetDrawing(t))).ToArray();
            if (!runs.Any(r => r.GlyphIndices.Count != 0))
                throw new InvalidOperationException($"无法读取菜单项“{label}”的渲染字形。");
            foreach (var run in runs)
            {
                if (run.GlyphIndices.Contains((ushort)0))
                    throw new InvalidOperationException($"菜单项“{label}”出现缺字，字体 {run.GlyphTypeface.FontUri}。");
            }
        }
    }

    private static IEnumerable<TextBlock> HeaderBlocks(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock block) yield return block;
            else foreach (var nested in HeaderBlocks(child)) yield return nested;
        }
    }

    private static IEnumerable<GlyphRun> Runs(Drawing? drawing)
    {
        if (drawing is GlyphRunDrawing { GlyphRun: { } run }) yield return run;
        else if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var nested in Runs(child)) yield return nested;
    }
}
