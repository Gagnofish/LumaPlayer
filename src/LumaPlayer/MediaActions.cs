using Windows.Storage;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private async void EditInClipchamp()
    {
        const string package = "Clipchamp.Clipchamp_yxz26nhyzhsrt";
        if (_closing) return;
        if (CurrentFile is not { } path || MpvPlayer.IsWebMedia(path))
        {
            Notify("请先打开本地视频文件。", true);
            return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            // Never fall back to the default file handler, which may be LumaPlayer itself.
            var support = await Launcher.QueryFileSupportAsync(file, package);
            if (_closing) return;
            if (support != LaunchQuerySupportStatus.Available)
            {
                Notify("未安装 Microsoft Clipchamp，或它不支持编辑此文件。", true);
                return;
            }
            var options = new LauncherOptions { TargetApplicationPackageFamilyName = package };
            if (await Launcher.LaunchFileAsync(file, options)) return;
        }
        catch (Exception) { /* A removed file or blocked app can also fail during activation. */ }
        if (!_closing) Notify("无法在 Microsoft Clipchamp 中打开文件。请检查文件和应用是否可用。", true);
    }

    private async void CastToDevice()
    {
        if (_closing) return;
        // Windows' wireless display picker (Win+K). Only the user can choose a device.
        var picker = new Uri("ms-settings-connectabledevices:devicediscovery");
        try
        {
            var support = await Launcher.QueryUriSupportAsync(picker, LaunchQuerySupportType.Uri);
            if (_closing) return;
            if (support == LaunchQuerySupportStatus.Available && await Launcher.LaunchUriAsync(picker)) return;
        }
        catch (Exception) { /* Some Windows configurations block protocol activation. */ }
        if (!_closing) Notify("无法打开系统投放面板。请按 Win + K 选择无线显示器。", true);
    }
}
