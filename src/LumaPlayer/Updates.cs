using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly ReleaseCheck _updates = new(typeof(PlayerWindow).Assembly.GetName().Version!);
    private InfoBar? _updateBar;
    private bool _checking, _hasUpdate;
    private string _updateStatus = "";

    private async void StartUpdateCheck()
    {
        if (StartupLog.Diagnostic) return;
        // Leave first paint and command-line playback alone.
        await Task.Delay(TimeSpan.FromSeconds(3));
        CheckUpdates(automatic: true);
    }

    private void UpdateSection()
    {
        Heading($"Luma 播放器   {_updates.Installed}");
        var check = ButtonOf(Text(_checking ? "正在检查…" : "检查更新"), "检查更新",
            () => CheckUpdates(automatic: false), 100);
        check.Background = Brush(0x208F80BC);
        check.IsEnabled = !_checking;
        _options.Children.Add(_hasUpdate ? Row(8, check, ReleaseButton()) : check);
        if (_updateStatus.Length > 0) Detail(_updateStatus);
        var automatic = new CheckBox { Content = "每天自动检查更新", IsChecked = _updates.Automatic };
        automatic.Click += (_, _) =>
        {
            if (_updates.SetAutomatic(automatic.IsChecked == true)) return;
            automatic.IsChecked = _updates.Automatic;
            _updateStatus = "无法保存设置，请检查本机写入权限。";
            RefreshUpdates();
        };
        _options.Children.Add(automatic);
        Detail("通过 GitHub 检查版本，不会自动下载或安装。");
    }

    private async void CheckUpdates(bool automatic)
    {
        if (_checking || _closing) return;
        _checking = true;
        RefreshUpdates();
        var result = await Task.Run(() => _updates.CheckAsync(automatic));
        _checking = false;
        if (_closing) return;
        if (!automatic || _updates.Automatic)
        {
            _updateStatus = result.Status switch
            {
                ReleaseStatus.Available => $"发现新版本 {result.Version}",
                ReleaseStatus.Current => "已是最新版本。",
                ReleaseStatus.Unpublished => "暂无可下载的正式版。",
                ReleaseStatus.Failed when !automatic => "检查失败，请稍后重试。",
                _ => _updateStatus
            };
            if (result.Status != ReleaseStatus.Skipped)
                _hasUpdate = result.Status == ReleaseStatus.Available;
            if (!_hasUpdate && _updateBar != null) _updateBar.IsOpen = false;
            if (automatic && result.Status == ReleaseStatus.Available)
            {
                // A separate row on Home keeps messages out of the video and error bar.
                _home.RowDefinitions.Add(new() { Height = GridLength.Auto });
                _updateBar = _home.Place(new InfoBar
                {
                    Message = _updateStatus, ActionButton = ReleaseButton(),
                    Margin = new(0, 10, 0, 0), IsOpen = true
                }, row: _home.RowDefinitions.Count - 1);
            }
        }
        RefreshUpdates();
    }

    private Button ReleaseButton() => ActionButton(Text("查看新版", 14, true), "在 GitHub 查看新版", async () =>
    {
        try { if (await Launcher.LaunchUriAsync(ReleaseCheck.ReleasePage)) return; }
        catch (Exception) { /* Show a selectable address when no browser is available. */ }
        if (_closing) return;
        _updateStatus = $"请在浏览器中打开 {ReleaseCheck.ReleasePage}";
        if (_updateBar != null) _updateBar.Message = _updateStatus;
        RefreshUpdates();
    }, 102, 36);

    private void RefreshUpdates()
    {
        if (_selected != PanelKind.Info) return;
        _panelState = null;
        RefreshPanel();
    }
}
