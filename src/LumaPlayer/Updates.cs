using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly ReleaseCheck _updates = new(typeof(PlayerWindow).Assembly.GetName().Version!);
    private InfoBar? _updateBar;
    private bool _checking;
    private UpdateReport? _updateReport;
    private string _updateStatus = "";
    private CancellationTokenSource? _updateDownload;
    private TextBlock? _downloadText;
    private UpdateOutcome? _pendingInstaller;
    private bool _launchingInstaller;

    private async void StartUpdateCheck()
    {
        if (StartupLog.Diagnostic) return;
        // Leave first paint and command-line playback alone.
        await Task.Delay(TimeSpan.FromSeconds(3));
        CheckUpdates(automatic: true);
    }

    private void UpdateSection()
    {
        Heading(Pick("Player and playback engine", "播放器和播放内核"));
        Detail(_updateReport?.PlayerText ?? $"Luma Player   {_updates.Installed}");
        Detail(_updateReport?.EngineText ?? MpvDistribution.CurrentDescription);
        _downloadText = null;
        if (_launchingInstaller)
        {
            Detail(Pick("Verifying installer…", "正在验证安装程序…"));
        }
        else if (_updateDownload != null)
        {
            _downloadText = WrappedText(_updateStatus, 13);
            _options.Children.Add(_downloadText);
            _options.Children.Add(CommandButton(Pick("Cancel download", "取消下载"), () => _updateDownload?.Cancel()));
        }
        else
        {
            if (_updateStatus.Length > 0) Detail(_updateStatus);
            var check = CommandButton(_checking ? Pick("Checking…", "正在检查…") : Pick("Check for updates", "检查更新"), () => CheckUpdates(automatic: false));
            check.IsEnabled = !_checking;
            if (!_checking && _pendingInstaller != null)
            {
                var label = Pick("Run installer", "启动安装程序");
                var launch = ActionButton(Text(label, 14, true), label, LaunchPending, 118, 36);
                _options.Children.Add(ButtonRow(IsChinese ? 216 : 284, launch, check));
            }
            else if (!_checking && _updateReport is { HasUpdate: true } report)
            {
                var apply = ActionButton(Text(report.ActionLabel, 14, true), report.ActionLabel, ApplyUpdates, 118, 36);
                _options.Children.Add(ButtonRow(IsChinese ? 216 : 284, apply, check));
            }
            else _options.Children.Add(check);
        }
        var automatic = new CheckBox { Content = Pick("Check for updates daily", "每天自动检查更新"), IsChecked = _updates.Automatic };
        automatic.Click += (_, _) =>
        {
            if (_updates.SetAutomatic(automatic.IsChecked == true))
            {
                if (!_updates.Automatic && _updateBar != null) _updateBar.IsOpen = false;
                return;
            }
            automatic.IsChecked = _updates.Automatic;
            Notify(Pick("Couldn't save settings. Check your write permissions.", "无法保存设置，请检查本机写入权限。"), true);
        };
        _options.Children.Add(automatic);
        Detail(Pick("Check for stable releases of Luma Player and mpv on their official GitHub pages. Updates download only after you confirm.", "同时检查 Luma Player 和 mpv 官方 GitHub 的正式版。确认后才会下载更新。"));
    }

    private async void CheckUpdates(bool automatic)
    {
        if (_checking || _launchingInstaller || _updateDownload != null || _closing || StartupLog.Diagnostic) return;
        if (automatic && _pendingInstaller != null) return;
        _checking = true;
        if (!automatic)
        {
            _updateStatus = "";
            _pendingInstaller = null;
        }
        RefreshUpdates();
        try
        {
            var report = await Task.Run(() => _updates.CheckAllAsync(automatic, _shutdownToken.Token));
            if (_closing || report.Skipped || (automatic && !_updates.Automatic)) return;
            _updateReport = report;
            _updateStatus = "";
            if (_updateBar != null) _updateBar.IsOpen = false;
            if (automatic && report.HasUpdate)
            {
                // Keep automatic notices on Home, outside the video viewport.
                if (_updateBar == null)
                {
                    _home.RowDefinitions.Add(new() { Height = GridLength.Auto });
                    _updateBar = _home.Place(new InfoBar
                    {
                        ActionButton = CommandButton(Pick("View updates", "查看更新"), () =>
                        {
                            OpenPanel(PanelKind.Info);
                            if (_updateBar != null) _updateBar.IsOpen = false;
                        }),
                        Margin = new(0, 10, 0, 0)
                    }, row: _home.RowDefinitions.Count - 1);
                }
                _updateBar.Message = report.Summary;
                _updateBar.IsOpen = true;
            }
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception)
        {
            _updateReport = null;
            _updateStatus = Pick("Couldn't check for updates. Try again later.", "暂时无法检查更新，请稍后重试。");
        }
        finally
        {
            _checking = false;
            RefreshUpdates();
        }
    }

    private async void ApplyUpdates()
    {
        if (_closing || _checking || _launchingInstaller || _updateDownload != null || _updateReport is not { HasUpdate: true } report) return;
        if (_installing) { Notify(Pick("The playback engine is being set up. Try again later.", "正在准备播放内核，请稍后重试。")); return; }
        if (!await Confirm(Pick("Install updates", "安装更新"), report.Confirmation, report.ActionLabel) || _closing) return;
        if (_updateBar != null) _updateBar.IsOpen = false;
        using var download = CancellationTokenSource.CreateLinkedTokenSource(_shutdownToken.Token);
        _updateDownload = download;
        _updateStatus = Pick("Preparing updates…", "正在准备更新…");
        RefreshUpdates();
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_closing || _updateDownload != download) return;
                _updateStatus = message;
                if (_downloadText != null) _downloadText.Text = message;
            });
            var outcome = await Task.Run(() => _updates.ApplyAsync(report, progress, download.Token));
            if (_closing) return;
            _updateStatus = outcome.Message;
            if (outcome.InstallerPath != null)
            {
                _pendingInstaller = outcome;
                _updateDownload = null;
                if (!download.IsCancellationRequested && CanLaunchAutomatically)
                    await LaunchInstallerAsync(outcome, automatic: true);
            }
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested)
        {
            _updateStatus = Pick("Download canceled. You can check for updates again.", "下载已取消。可重新检查更新。");
        }
        catch (Exception) { _updateStatus = Pick("Update incomplete. Check for updates again.", "更新未完成，请重新检查更新。"); }
        finally
        {
            _updateDownload = null;
            _downloadText = null;
            // An individual component may have succeeded. Do not offer stale versions.
            _updateReport = null;
            RefreshUpdates();
            if (!_closing && !_playingView && _selected != PanelKind.Info) Notify(_updateStatus);
        }
    }

    private void RefreshUpdates()
    {
        if (_closing || _selected != PanelKind.Info) return;
        _panelState = null;
        RefreshPanel();
    }

    [DllImport("user32")]
    private static extern nint GetForegroundWindow();

    private bool CanLaunchAutomatically => _selected == PanelKind.Info && !_playingView &&
        !_modal && !_picking && !_loading && GetForegroundWindow() == _hwnd &&
        _player is not { Loaded: true, Paused: false, Ended: false };

    private async void LaunchPending()
    {
        if (_pendingInstaller is { } outcome)
            await LaunchInstallerAsync(outcome, automatic: false);
    }

    private async Task LaunchInstallerAsync(UpdateOutcome outcome, bool automatic)
    {
        if (_closing || _launchingInstaller || _checking || _updateDownload != null) return;
        _launchingInstaller = true;
        RefreshUpdates();
        using var launch = CancellationTokenSource.CreateLinkedTokenSource(_shutdownToken.Token);
        // Rechecking the downloaded EXE can take time. If the user starts
        // watching or switches away, leave the installer ready for later.
        var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        guard.Tick += (_, _) => { if (!CanLaunchAutomatically) launch.Cancel(); };
        try
        {
            if (automatic)
            {
                if (!CanLaunchAutomatically) return;
                guard.Start();
            }
            await outcome.LaunchInstallerAsync(launch.Token);
            _pendingInstaller = null;
        }
        catch (OperationCanceledException) when (launch.IsCancellationRequested) { }
        catch (Exception)
        {
            _pendingInstaller = null;
            _updateStatus += Pick("\nCouldn't verify or run the installer. Check for updates again.", "\n无法验证或启动安装程序，请重新检查更新。");
        }
        finally
        {
            guard.Stop();
            _launchingInstaller = false;
            RefreshUpdates();
        }
    }
}
