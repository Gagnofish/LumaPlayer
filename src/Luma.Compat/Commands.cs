using Luma.Core;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell
{
    private void Previous(object s, RoutedEventArgs e) => Start(_index - 1);
    private void Following(object s, RoutedEventArgs e) => Start(_index + 1);
    private void Backward(object s, RoutedEventArgs e) => Seek.Value -= 10;
    private void Forward(object s, RoutedEventArgs e) => Seek.Value += 10;
    private void PlayClick(object s, RoutedEventArgs e) { _mpv?.TogglePause(); Reveal(); }
    private void MuteClick(object s, RoutedEventArgs e) { if (_mpv != null) _mpv.SetMuted(!_mpv.Muted); }
    private void FullClick(object s, RoutedEventArgs e) => ToggleFull();

    private void ToggleFull()
    {
        if (_index < 0) return;
        if (!_full) _state = WindowState;
        _full = !_full;
        WindowState = WindowState.Normal;
        WindowStyle = _full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = _full ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = _full ? WindowState.Maximized : _state;
        Full.Content = _full ? "\uE73F" : "\uE740";
        Reveal();
    }

    private void Reveal()
    {
        HeaderPanel.Visibility = Visible;
        Controls.Visibility = _index >= 0 ? Visible : Collapsed;
        _hideAt = Environment.TickCount64 + 2700;
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Pick(false);
            return;
        }
        if (_index < 0) return;
        Reveal();
        switch (e.Key)
        {
            case Key.Space: _mpv?.TogglePause(); break;
            case Key.Left: Seek.Value -= 10; break;
            case Key.Right: Seek.Value += 10; break;
            case Key.Up: Volume.Value += 5; break;
            case Key.Down: Volume.Value -= 5; break;
            case Key.F11 or Key.F: ToggleFull(); break;
            case Key.Escape when _full: ToggleFull(); break;
            case Key.M: MuteClick(this, e); break;
            case Key.S: Captions(Controls, e); break;
            case Key.A: Audio(Controls, e); break;
            case Key.L when Keyboard.Modifiers == ModifierKeys.Control: Queue(Controls, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private static void Add(ContextMenu menu, string label, Action click, bool selected = false)
    {
        var entry = new MenuItem { Header = label.Replace("_", "__"), IsChecked = selected };
        entry.Click += (_, _) => click();
        menu.Items.Add(entry);
    }

    private static void Popup(object sender, ContextMenu menu)
    {
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void Queue(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        for (int i = 0; i < _files.Length; i++)
        {
            int index = i;
            Add(menu, Path.GetFileName(_files[index]), () => Start(index), i == _index);
        }
        Popup(sender, menu);
    }

    private static string TrackName(MediaTrack t) => string.Join("  ·  ",
        new[] { t.Title.Length == 0 ? $"轨道 {t.Id}" : t.Title, t.Language, t.Codec.ToUpperInvariant(), t.External ? "外挂" : "" }
            .Where(s => s.Length > 0));

    private void Audio(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        var menu = new ContextMenu();
        foreach (var t in p.Tracks.Where(t => t.Type == "audio"))
            Add(menu, TrackName(t), () => p.SetAudioTrack(t.Id), t.Id == p.AudioTrackId);
        menu.Items.Add(new Separator());
        Add(menu, "系统默认设备", () => p.SetAudioDevice("auto"), p.AudioDevice == "auto");
        foreach (var device in p.AudioDevices.Where(d => d.Name != "auto"))
            Add(menu, device.Description, () => p.SetAudioDevice(device.Name), device.Name == p.AudioDevice);
        Popup(sender, menu);
    }

    private void Captions(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        var menu = new ContextMenu();
        Add(menu, "添加字幕文件…", () => Pick(true));
        Add(menu, "关闭字幕", () => p.SetSubtitleTrack(null), p.SubtitleTrackId == null);
        foreach (var t in p.Tracks.Where(t => t.Type == "sub"))
            Add(menu, TrackName(t), () => p.SetSubtitleTrack(t.Id), p.SubtitleTrackId == t.Id);
        menu.Items.Add(new Separator());
        Add(menu, "提前 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay - .1));
        Add(menu, "延后 0.1 秒", () => p.SetSubtitleDelay(p.SubtitleDelay + .1));
        Add(menu, $"重置延迟  ({p.SubtitleDelay:0.0} 秒)", () => p.SetSubtitleDelay(0));
        Popup(sender, menu);
    }

    private void ChooseSpeed(object sender, RoutedEventArgs e)
    {
        if (_mpv is not { Loaded: true } p) return;
        var menu = new ContextMenu();
        foreach (double v in new[]{ .5, .75, 1, 1.25, 1.5, 1.75, 2, 3 })
            Add(menu, $"{v:0.##}×", () => p.SetSpeed(v), v == p.Speed);
        Popup(sender, menu);
    }

    private static string AudioInfo(MpvPlayer p) =>
        $"{p.AudioCodec.ToUpperInvariant()}   {p.AudioChannels}   {p.SampleRate / 1000d:0.##} kHz";

    private void More(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        if (_mpv is { Loaded: true } p)
        {
            Add(menu, "媒体信息", () => MessageBox.Show(this,
                (p.Width == 0 ? "" : $"{p.Width} × {p.Height}   {p.VideoCodec}   {p.VideoTransfer}   硬解 {p.HardwareDecoder}\n")
                + AudioInfo(p), "媒体信息"));
            menu.Items.Add(new Separator());
        }
        Add(menu, "检查更新", () => CheckUpdates(false));
        Add(menu, "每天自动检查更新", () =>
        {
            if (!_updates.SetAutomatic(!_updates.Automatic)) ShowMessage("无法保存设置。");
        }, _updates.Automatic);
        Add(menu, "第三方许可", ShowLicenses);
        Add(menu, "关于 Luma 播放器", () => MessageBox.Show(this,
            $"兼容版 {_updates.Installed}  ·  WPF  ·  Windows x64\n推荐使用 libmpv 0.42.0（LGPLv3）和 FFmpeg。\n\n" +
            "Ctrl + O  打开文件      空格  播放或暂停\n← →  跳转 10 秒      ↑ ↓  音量      M  静音\nA  音轨     S  字幕     Ctrl + L  播放队列\nF11  全屏     Esc  退出全屏\n\n通过 GitHub 获取版本信息，更新由你决定是否安装。", "Luma 播放器"));
        Popup(sender, menu);
    }

    private void ShowLicenses()
    {
        var assembly = typeof(PlayerShell).Assembly;
        var text = new System.Text.StringBuilder();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Notices.")).Order())
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            text.AppendLine(name[8..]).AppendLine().AppendLine(reader.ReadToEnd()).AppendLine();
        }
        new Window
        {
            Title = "第三方许可", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 680, Height = 420, Content = new TextBox
            {
                IsReadOnly = true, Text = text.ToString(), Padding = new Thickness(18),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap
            }
        }.ShowDialog();
    }

    private bool _checking;
    private async void CheckUpdates(bool automatic)
    {
        if (_checking || StartupLog.Diagnostic) return;
        _checking = true;
        if (!automatic) ShowMessage("正在检查更新…");
        var result = await _updates.CheckAsync(automatic, _close.Token);
        _checking = false;
        if (_close.IsCancellationRequested) return;
        if (result.Status == ReleaseStatus.Available && (!automatic || _updates.Automatic))
        {
            NewVersion.Content = $"查看新版 {result.Version}";
            NewVersion.Visibility = Visible;
            if (!automatic) ShowMessage("有新版本可用。");
        }
        else if (!automatic)
            ShowMessage(result.Status switch
            {
                ReleaseStatus.Current => "已是最新版本。",
                ReleaseStatus.Unpublished => "目前还没有公开的正式版。",
                _ => "暂时无法检查更新。"
            });
    }

    private void ViewRelease(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(ReleaseCheck.ReleasePage.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { ShowMessage($"请打开 {ReleaseCheck.ReleasePage}"); }
    }
}
