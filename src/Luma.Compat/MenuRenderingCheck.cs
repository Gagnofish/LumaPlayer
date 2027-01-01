using Luma.Core;
using System.Windows;
using System.Windows.Controls;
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
        var menu = SubtitleMenu(null);
        // The normal track row mixes a user label, a language and a codec.
        Add(menu, "简体中文  ·  zh  ·  SRT 2", () => { });
        var previous = Sub.Visibility;
        try
        {
            Sub.Visibility = Visibility.Visible;
            UpdateLayout();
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

    private static void VerifyMenuGlyphs(ContextMenu menu)
    {
        if (!menu.IsOpen || !menu.IsVisible)
            throw new InvalidOperationException("字幕菜单未显示。");

        var entries = menu.Items.OfType<MenuItem>().ToArray();
        if (!entries.Any(entry => entry.Header as string == "关闭字幕"))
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
