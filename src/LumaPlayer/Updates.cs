using System.Runtime.InteropServices;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly ReleaseCheck _updates = new(typeof(PlayerWindow).Assembly.GetName().Version!);
    private InfoBar? _updateBar;
    private bool _checking;
    private UpdateReport? _updateReport, _confirmation;
    private string _updateStatus = "";
    private CancellationTokenSource? _updateDownload;
    private TextBlock? _downloadText;
    private UpdateOutcome? _pendingInstaller;
    private bool _launchingInstaller;

    private async void StartUpdateCheck()
    {
        if (StartupLog.Diagnostic) return;
        // Restore an outstanding notice on every launch. Only the network
        // check waits for startup and the daily reservation.
        var reminder = await Task.Run(_updates.PendingReminder);
        if (_closing) return;
        if (reminder.Length > 0 && !_checking && _updateReport == null) ShowUpdateReminder(reminder);
        await Task.Delay(TimeSpan.FromSeconds(3));
        CheckUpdates(automatic: true);
    }

    private void RefreshUpdates()
    {
        if (_closing || _updateOptions is not { } body || _confirmation != null) return;
        body.Children.Clear();
        void Detail(string text)
        {
            var line = WrappedText(text, 13, opacity: .78);
            line.IsTextSelectionEnabled = true;
            body.Children.Add(line);
        }

        body.Children.Add(Text(Pick("Player and playback engine", "播放器和播放内核"), 14, true));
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
            body.Children.Add(_downloadText);
            body.Children.Add(CommandButton(Pick("Cancel download", "取消下载"), () => _updateDownload?.Cancel()));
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
                body.Children.Add(ButtonRow(IsChinese ? 216 : 284, launch, check));
            }
            else if (!_checking && _updateReport is { HasUpdate: true } report)
            {
                var apply = ActionButton(Text(report.ActionLabel, 14, true), report.ActionLabel, () => ConfirmUpdate(report), 118, 36);
                body.Children.Add(ButtonRow(IsChinese ? 216 : 284, apply, check));
            }
            else body.Children.Add(check);
        }
        Detail(Pick("Luma Player automatically checks GitHub for stable releases of the player and mpv. Updates download only after you confirm.", "播放器会自动检查 Luma Player 和 mpv 官方 GitHub 上的正式版。确认后才会下载更新。"));
        Detail("WinUI 3   ·   x64   ·   libmpv + FFmpeg");
        Detail(Pick("See docs/libmpv.md for the official mpv build's LGPL license and source code.", "官方 LGPL 内核的许可与源码见 docs/libmpv.md。"));
        Detail(Pick("Recently played history stays on this device. You can remove entries from Play queue > Recently played.", "最近播放记录只保存在本机。可在播放队列中移除最近播放记录。"));
    }

    private void ShowUpdateReminder(string message)
    {
        if (message.Length == 0)
        {
            if (_updateBar != null) _updateBar.IsOpen = false;
            return;
        }
        // Closing the bar dismisses only this presentation. A subsequent
        // check or launch can show it again without interrupting playback.
        if (_updateBar == null)
        {
            var bar = _updateBar = new InfoBar();
            bar.ActionButton = CommandButton(Pick("View updates", "查看更新"), () =>
            {
                if (_picking || _modal || _closing) return;
                bar.IsOpen = false;
                ShowAbout(updates: true);
                if (_updateReport?.Summary != bar.Message)
                    CheckUpdates(automatic: false, fromReminder: true);
            });
            // Collapse the margin too, so a closed notice reserves no video pixels.
            bar.Closed += (sender, _) => { if (!sender.IsOpen) sender.Visibility = Collapsed; };
        }
        _updateBar.Message = message;
        PlaceUpdateReminder();
        _updateBar.Visibility = Visibility.Visible;
        _updateBar.IsOpen = true;
        if (_playingView) RevealControls();
    }

    // Move one InfoBar between Home and the playback overlay. Its close
    // state survives navigation, playback changes and the live thumbnail.
    private void PlaceUpdateReminder()
    {
        if (_updateBar is not { } bar) return;
        var host = _playingView ? _notifications : _home;
        // Home can be detached from the visual tree while browsing a list.
        // Use the panel collections even when XAML reports no visual parent.
        if (host.Children.Contains(bar)) return;
        var previous = _playingView ? _home : _notifications;
        if (previous.Children.Contains(bar)) previous.Children.Remove(bar);
        bar.RequestedTheme = _playingView ? ElementTheme.Dark : ElementTheme.Default;
        bar.HorizontalAlignment = _playingView ? H.Center : H.Stretch;
        bar.Margin = _playingView ? new(12, 8, 12, 8) : new(0, 10, 0, 0);
        host.Place(bar, row: _playingView ? 0 : 2);
    }

    private async void CheckUpdates(bool automatic, bool fromReminder = false)
    {
        if (_checking || _confirmation != null || _launchingInstaller || _updateDownload != null || _closing || StartupLog.Diagnostic) return;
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
            if (_closing) return;
            // If the user just closed the startup reminder, don't open that
            // same bar again when the delayed startup request completes.
            if (!fromReminder && (!automatic || _updateBar?.Message != report.Reminder))
                ShowUpdateReminder(report.Reminder);
            if (report.Skipped) return;
            _updateReport = report;
            _updateStatus = "";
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

    // WinUI allows one ContentDialog per XamlRoot. Use the current dialog
    // for consent, then return to status or progress in the same window.
    private void ConfirmUpdate(UpdateReport report)
    {
        if (_aboutDialog is not { } dialog || _updateOptions is not { } body || _closing ||
            _checking || _launchingInstaller || _updateDownload != null || report != _updateReport) return;
        _confirmation = report;
        body.Children.Clear();
        body.Children.Add(WrappedText(report.Confirmation));
        dialog.Title = Pick("Install updates", "安装更新");
        dialog.PrimaryButtonText = report.ActionLabel;
        dialog.CloseButtonText = Pick("Cancel", "取消");
    }

    private void FinishConfirmation(ContentDialog dialog, bool accepted)
    {
        var report = _confirmation;
        _confirmation = null;
        dialog.Title = UpdatesTitle;
        dialog.PrimaryButtonText = "";
        dialog.CloseButtonText = Pick("Close", "关闭");
        if (accepted && report != null && report == _updateReport && !_closing) ApplyUpdates(report);
        else RefreshUpdates();
    }

    private async void ApplyUpdates(UpdateReport report)
    {
        if (_installing)
        {
            _updateStatus = Pick("The playback engine is being set up. Try again later.", "正在准备播放内核，请稍后重试。");
            RefreshUpdates();
            return;
        }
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
            if (!_closing && !_playingView && _updateOptions == null) Notify(_updateStatus);
        }
    }

    [DllImport("user32")]
    private static extern nint GetForegroundWindow();

    private bool CanLaunchAutomatically => _updateOptions is { IsLoaded: true } && !_playingView &&
        !_closing && !_loading && GetForegroundWindow() == _hwnd &&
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
