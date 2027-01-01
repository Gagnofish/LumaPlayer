using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private void DefaultAppSettings(StackPanel sections, Action<string> heading)
    {
        heading(Pick("Default apps", "默认应用"));
        var hint = Text(Pick("Choose the file types to open with Luma Player in Windows Settings.",
            "在 Windows 设置中选择默认用 Luma Player 打开的文件类型。"), opacity: .75);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextTrimming = TextTrimming.None;
        sections.Children.Add(hint);
        var actions = ButtonRow(IsChinese ? 270 : 335,
            CommandButton(Pick("Video", "视频"), () => OpenDefaults("Video"), "\uE8B2"),
            CommandButton(Pick("Music", "音乐"), () => OpenDefaults("Music"), "\uE8D6"),
            CommandButton(Pick("Pictures", "图片"), () => OpenDefaults("Pictures"), "\uEB9F"));
        actions.Margin = new(0, 8, 0, 0);
        sections.Children.Add(actions);
    }

    private async void OpenDefaults(string group)
    {
        // The three per-user registrations point to the same player. Windows
        // owns the choice of default program for each extension.
        const string settings = "ms-settings:defaultapps";
        string name = Uri.EscapeDataString($"Luma Player - {group}");
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri($"{settings}?registeredAppUser={name}"))) return;
        }
        catch (Exception) { }
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri(settings))) return;
        }
        catch (Exception) { }
        Notify(Pick("Open Settings > Apps > Default apps in Windows and search for Luma Player.",
            "请在 Windows 设置的“应用 > 默认应用”中搜索 Luma Player。"), true);
    }
}
