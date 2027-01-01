using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Luma.Core;
using Microsoft.Win32;

namespace Luma.Compat;

public partial class PlayerShell
{
    private readonly int[] _gains = new int[MpvPlayer.EqualizerBands.Count];
    private int _rotation, _brightness, _contrast, _saturation, _hue;
    private bool _enhance;
    private double _zoom = 1;

    private Window Dialog(string title, out StackPanel panel)
    {
        panel = new StackPanel { Margin = new Thickness(24) };
        var window = new Window
        {
            Title = title, Owner = this, Width = Math.Min(460, ActualWidth),
            MaxHeight = SystemParameters.WorkArea.Height - 24,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = (System.Windows.Media.Brush)Resources["Rest"], Foreground = Foreground, FontFamily = FontFamily,
            FontSize = 14
        };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new(0,0,0,18) });
        return window;
    }

    private string? Prompt(string title, string hint, string confirm)
    {
        var dialog = Dialog(title, out var panel);
        panel.Children.Add(new TextBlock { Text = hint, Opacity = .72, Margin = new(0,0,0,6) });
        var input = new TextBox { MinHeight = 32, Padding = new(8,4,8,4) };
        panel.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0,18,0,0) };
        panel.Children.Add(actions);
        var ok = new Button { Content = confirm, IsDefault = true, MinWidth = 100, IsEnabled = false };
        input.TextChanged += (_, _) => ok.IsEnabled = input.Text.Trim().Length > 0;
        ok.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(ok);
        actions.Children.Add(new Button { Content = "取消", IsCancel = true, MinWidth = 100, Margin = new(8,0,0,0) });
        dialog.Loaded += (_, _) => input.Focus();
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void OpenChoices(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        Add(menu, "打开文件夹", OpenFolder);
        Add(menu, "打开 URL", OpenUrl);
        menu.PlacementTarget = OpenButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OpenUrl()
    {
        var value = Prompt("打开 URL", "输入音频或视频的 HTTP 或 HTTPS 地址", "打开");
        if (value == null) return;
        if (MpvPlayer.IsWebMedia(value)) Accept([value]);
        else ShowMessage("请输入有效的 http 或 https 媒体地址。");
    }

    private async void OpenFolder()
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var folder = picker.FolderName;
            var files = await Task.Run(() => Directory.EnumerateFiles(folder)
                .Where(MediaLibrary.IsMedia).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
            if (files.Length > 0) Accept(files);
            else ShowMessage("文件夹内没有可播放的文件。");
        }
        catch (Exception) { ShowMessage("无法打开文件夹。"); }
    }

    private static Slider Adjust(Panel parent, string label, double value, int min, int max, Action<int> changed)
    {
        var row = new DockPanel { Margin = new(0,3,0,3) };
        row.Children.Add(new TextBlock { Text = label, Width = 76, VerticalAlignment = VerticalAlignment.Center });
        var readout = new TextBlock { Text = value.ToString("0"), Width = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(readout, Dock.Right);
        row.Children.Add(readout);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1, IsMoveToPointEnabled = true };
        slider.ValueChanged += (_, e) => { readout.Text = e.NewValue.ToString("0"); changed((int)e.NewValue); };
        row.Children.Add(slider);
        parent.Children.Add(row);
        return slider;
    }

    private static void Footer(Window dialog, Panel panel, Action reset)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0,16,0,0) };
        panel.Children.Add(row);
        var resetButton = new Button { Content = "重置", MinWidth = 92, Margin = new(0,0,8,0) };
        resetButton.Click += (_, _) => reset();
        row.Children.Add(resetButton);
        var close = new Button { Content = "关闭", MinWidth = 92, IsCancel = true };
        row.Children.Add(close);
        dialog.ShowDialog();
    }

    private void Equalizer()
    {
        var dialog = Dialog("均衡器", out var panel);
        var bands = MpvPlayer.EqualizerBands.Select((frequency, i) => Adjust(panel, frequency + " Hz", _gains[i], -12, 12,
            gain => { _gains[i] = gain; _mpv?.SetEqualizer(_gains); })).ToArray();
        Footer(dialog, panel, () => { foreach (var slider in bands) slider.Value = 0; });
    }

    private void RotateVideo()
    {
        _rotation = (_rotation + 90) % 360;
        ApplyVideo();
    }

    private void ApplyVideo() => _mpv?.SetVideo(_rotation, _enhance ? _zoom : 1,
        _enhance ? _brightness : 0, _enhance ? _contrast : 0, _enhance ? _saturation : 0, _enhance ? _hue : 0);

    private void VideoSettings()
    {
        var dialog = Dialog("视频增强功能", out var panel);
        var enabled = new CheckBox { Content = "启用视频增强", IsChecked = _enhance };
        panel.Children.Add(enabled);
        var adjustments = new StackPanel { IsEnabled = _enhance, Margin = new(0, 8, 0, 0) };
        panel.Children.Add(adjustments);
        enabled.Click += (_, _) =>
        {
            adjustments.IsEnabled = _enhance = enabled.IsChecked == true;
            ApplyVideo();
        };
        var brightness = Adjust(adjustments, "亮度", _brightness, -100, 100, v => { _brightness = v; ApplyVideo(); });
        var contrast = Adjust(adjustments, "对比度", _contrast, -100, 100, v => { _contrast = v; ApplyVideo(); });
        var advanced = new StackPanel();
        adjustments.Children.Add(new Expander { Header = "高级", Content = advanced });
        var saturation = Adjust(advanced, "饱和度", _saturation, -100, 100, v => { _saturation = v; ApplyVideo(); });
        var hue = Adjust(advanced, "色调", _hue, -100, 100, v => { _hue = v; ApplyVideo(); });
        var zoom = Adjust(advanced, "缩放 (%)", _zoom * 100, 50, 200, v => { _zoom = v / 100d; ApplyVideo(); });
        Footer(dialog, panel, () =>
        {
            zoom.Value = 100;
            brightness.Value = contrast.Value = saturation.Value = hue.Value = 0;
            ApplyVideo();
        });
    }

    private static BitmapImage ReadImage(byte[] data, int width)
    {
        using var stream = new MemoryStream(data);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = stream;
        image.EndInit();
        return image;
    }

    private async void CoverFor(string path)
    {
        Cover.Source = null;
        if (!MediaLibrary.IsAudio(path) || MpvPlayer.IsWebMedia(path)) return;
        try
        {
            var data = await ShellMedia.ArtworkAsync(path);
            if (data == null || _index < 0 || _files[_index] != path) return;
            Cover.Source = ReadImage(data, 512);
        }
        catch (Exception) { /* Keep the default audio artwork. */ }
    }
}
