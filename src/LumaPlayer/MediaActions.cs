using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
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
        if (!_closing) Notify(Pick("Couldn't open Cast. Press Windows key + K to choose a wireless display.", "无法打开系统投放面板。请按 Win + K 选择无线显示器。"), true);
    }
}
