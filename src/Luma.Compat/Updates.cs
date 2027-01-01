using Luma.Core;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell
{
    private bool _checking, _showUpdateNotice;
    private UpdateReport? _updateReport;
    private string _updateStatus = "";
    private CancellationTokenSource? _updateDownload;
    private TextBlock? _downloadText;
    private UpdateOutcome? _pendingInstaller;
    private bool _launchingInstaller;

    private void UpdateSection()
    {
        TextBlock Line(string value)
        {
            var line = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Opacity = .84, Margin = new(0,0,0,4) };
            Rows.Children.Add(line);
            return line;
        }

        Line(_updateReport?.PlayerText ?? $"Luma Player   {_updates.Installed}   ·   兼容版");
        Line(_updateReport?.EngineText ?? MpvDistribution.CurrentDescription);
        _downloadText = null;
        if (_launchingInstaller)
        {
            Line("正在验证安装程序…");
        }
        else if (_updateDownload != null)
        {
            _downloadText = Line(_updateStatus);
            ActionButton(Bar(), "取消下载", () => _updateDownload?.Cancel());
        }
        else
        {
            if (_updateStatus.Length > 0) Line(_updateStatus);
            var commands = Bar();
            if (!_checking && _pendingInstaller != null)
                ActionButton(commands, "启动安装程序", LaunchPending, true);
            else if (!_checking && _updateReport is { HasUpdate: true } report)
                ActionButton(commands, report.ActionLabel, ApplyUpdates, true);
            ActionButton(commands, _checking ? "正在检查…" : "检查更新", () => CheckUpdates(false)).IsEnabled = !_checking;
        }
        var settings = Bar();
        ActionButton(settings, _updates.Automatic ? "每天自动检查更新  ·  开" : "每天自动检查更新  ·  关", () =>
        {
            if (!_updates.SetAutomatic(!_updates.Automatic)) ShowMessage("无法保存设置。");
            if (!_updates.Automatic) _showUpdateNotice = false;
            RenderPage();
        });
        ActionButton(settings, "第三方许可", ShowLicenses);
        Line("同时检查 Luma Player 和 mpv 官方 GitHub 的正式版。确认后才会下载更新。");
    }

    private void RefreshUpdateNotice()
    {
        // Keep the notification within Home, never over a movie or music artwork.
        NewVersion.Visibility = _page == "主页" && _showUpdateNotice && _updateReport is { HasUpdate: true }
            ? Visible : Collapsed;
    }

    private void ViewUpdates(object sender, RoutedEventArgs e)
    {
        _showUpdateNotice = false;
        Navigate("设置");
        Listing.ScrollToEnd();
    }

    private void RefreshUpdates()
    {
        if (_close.IsCancellationRequested) return;
        if (!_playing && _page == "设置") RenderPage();
        else RefreshUpdateNotice();
    }

    private async void CheckUpdates(bool automatic)
    {
        if (_checking || _launchingInstaller || _updateDownload != null || StartupLog.Diagnostic || _close.IsCancellationRequested) return;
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
            var report = await Task.Run(() => _updates.CheckAllAsync(automatic, _close.Token));
            if (_close.IsCancellationRequested || report.Skipped || (automatic && !_updates.Automatic)) return;
            _updateReport = report;
            _updateStatus = "";
            _showUpdateNotice = automatic && report.HasUpdate;
            if (_showUpdateNotice)
                NewVersion.Content = new TextBlock { Text = report.Summary + "    查看更新", TextWrapping = TextWrapping.Wrap };
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested) { }
        catch (Exception)
        {
            _updateReport = null;
            _updateStatus = "暂时无法检查更新，请稍后重试。";
        }
        finally
        {
            _checking = false;
            RefreshUpdates();
        }
    }

    private async void ApplyUpdates()
    {
        if (_close.IsCancellationRequested || _checking || _launchingInstaller || _updateDownload != null ||
            _updateReport is not { HasUpdate: true } report) return;
        if (_busy) { ShowMessage("正在准备播放内核，请稍后重试。"); return; }
        if (MessageBox.Show(this, report.Confirmation, "安装更新", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes || _close.IsCancellationRequested) return;

        _showUpdateNotice = false;
        using var download = CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
        _updateDownload = download;
        _updateStatus = "正在准备更新…";
        RefreshUpdates();
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (_close.IsCancellationRequested || _updateDownload != download) return;
                _updateStatus = message;
                if (_downloadText != null) _downloadText.Text = message;
            });
            var outcome = await Task.Run(() => _updates.ApplyAsync(report, progress, download.Token));
            if (_close.IsCancellationRequested) return;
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
            _updateStatus = "下载已取消。可重新检查更新。";
        }
        catch (Exception) { _updateStatus = "更新未完成，请重新检查更新。"; }
        finally
        {
            _updateDownload = null;
            _downloadText = null;
            _updateReport = null;
            RefreshUpdates();
            if (!_close.IsCancellationRequested && !_playing && _page != "设置") ShowMessage(_updateStatus);
        }
    }

    private bool CanLaunchAutomatically => _page == "设置" && !_playing && !_busy && IsActive &&
        WindowState != WindowState.Minimized && _mpv is not { Loaded: true, Paused: false, Ended: false };

    private async void LaunchPending()
    {
        if (_pendingInstaller is { } outcome)
            await LaunchInstallerAsync(outcome, automatic: false);
    }

    private async Task LaunchInstallerAsync(UpdateOutcome outcome, bool automatic)
    {
        if (_close.IsCancellationRequested || _launchingInstaller || _checking || _updateDownload != null) return;
        _launchingInstaller = true;
        RefreshUpdates();
        using var launch = CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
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
            _updateStatus += "\n无法验证或启动安装程序，请重新检查更新。";
        }
        finally
        {
            guard.Stop();
            _launchingInstaller = false;
            RefreshUpdates();
        }
    }
}
