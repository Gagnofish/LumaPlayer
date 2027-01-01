using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static System.Windows.Visibility;

namespace Luma.Compat;

public partial class PlayerShell
{
    private bool _systemLight, _hidden;
    private long _themeAt;
    private int _transition;
    private bool? _lastLight;
    private static bool SystemLight()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 1;
        }
        catch (Exception) { return false; }
    }

    private static SolidColorBrush Solid(string value) =>
        new((Color)ColorConverter.ConvertFromString(value));

    private void ApplyTheme()
    {
        _systemLight = SystemLight();
        bool light = !_playing && (_library.Theme == "Light" || _library.Theme == "System" && _systemLight);
        if (new WindowInteropHelper(this).Handle is var handle && handle != 0)
        {
            int darkMode = light ? 0 : 1;
            DwmSetWindowAttribute(handle, 20, ref darkMode, sizeof(int));
        }
        Resources["Accent"] = _library.UseSystemAccent ? SystemColors.AccentColorLight2Brush : Solid("#FF8533");
        if (light == _lastLight) return;
        _lastLight = light;
        Resources["Ink"] = light ? Solid("#191919") : Brushes.White;
        Resources["Hover"] = Solid(light ? "#0D000000" : "#10FFFFFF");
        Resources["Knob"] = Solid(light ? "#FAFAFA" : "#414141");
        Resources["Rest"] = Solid(light ? "#F8F7F6" : "#2C2521");
        Resources["Body"] = light ? new LinearGradientBrush(Color.FromRgb(252,253,253), Color.FromRgb(250,248,246), 86)
            : new LinearGradientBrush(Solid("#222927").Color, Solid("#2C2521").Color, 84) { StartPoint = new(.5, .2), EndPoint = new(.36, .84) };
        Resources["Rail"] = light ? new LinearGradientBrush(Solid("#F2F6F4").Color, Solid("#F4EFED").Color, 83) :
            new LinearGradientBrush(new GradientStopCollection {
                new(Solid("#1A2320").Color, .15), new(Solid("#1E211B").Color, .33), new(Solid("#281E19").Color, .75)
            }, 83);
        // Static controls in the shell use our compact metrics. Dialogs and menus
        // use the Fluent dictionaries shipped with the Windows desktop runtime.
        try
        {
            var theme = light ? "Light" : "Dark";
            var dictionary = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml")
            };
            var list = Application.Current.Resources.MergedDictionaries;
            list.Clear();
            list.Add(dictionary);
        }
        catch (Exception) { Luma.Core.StartupLog.Mark("使用系统菜单样式"); }
    }

    private void Adapt()
    {
        double w = FrameRoot.ActualWidth > 0 ? FrameRoot.ActualWidth : Width;
        bool narrow = w < 820;
        RailWidth.Width = new GridLength(narrow ? 48 : w < 1030 ? 242 : 320);
        foreach (var label in _navLabels) label.Visibility = narrow ? Collapsed : Visible;
        SearchFrame.Margin = new Thickness(narrow ? 6 : 16, 0, narrow ? 6 : 16, 12);
        Hint.Visibility = !narrow && Find.Text.Length == 0 ? Visible : Collapsed;
        Find.Visibility = narrow ? Collapsed : Visible;
        Page.Margin = narrow ? new Thickness(22, 32, 14, 0) : new Thickness(56, 30, 32, 0);
        Heading.FontSize = narrow ? 30 : 40;
        Now.MaxWidth = Math.Max(0, w / 2 - 172);
        Now.Visibility = _index >= 0 && w >= 800 ? Visible : Collapsed;
        bool compact = _mini || w < 676;
        var inset = _playing && w < 1000 ? -4 : 0;
        SkipBack.Margin = SkipForward.Margin = new Thickness(inset, 0, inset, 0);
        Play.Margin = new Thickness(inset, 0, inset, 0);
        SkipBack.Visibility = SkipForward.Visibility = _index >= 0 && !compact ? Visible : Collapsed;
        Sub.Visibility = _index >= 0 && w >= 800 && !_mini ? Visible : Collapsed;
        Prev.Visibility = Next.Visibility = _mini && w < 414 ? Collapsed : Visible;
        Shuffle.Visibility = Repeat.Visibility = compact ? Collapsed : Visible;
        Mute.Visibility = _mini && w < 414 ? Collapsed : Visible;
        Full.Visibility = _mini || w < 540 ? Collapsed : Visible;
        Mini.Visibility = !_mini && w < 540 ? Collapsed : Visible;
        ((Grid)Lower.Parent).RowDefinitions[1].Height = new GridLength(_mini ? 56 : _playing ? 82 : 85);
    }

    private void Minimize(object s, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Exit(object s, RoutedEventArgs e) => Close();
    private void Maximize(object s, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    // Use the WinUI duration tokens and cubic splines, respecting the OS effects switch.
    private static void Motion(Animatable target, DependencyProperty property, double from, double to, int ms)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(from, TimeSpan.Zero));
        frames.KeyFrames.Add(new SplineDoubleKeyFrame(to, TimeSpan.FromMilliseconds(ms), new KeySpline(.1,.9,.2,1)));
        target.BeginAnimation(property, frames);
    }

    private static void Enter(UIElement page)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        page.RenderTransform = shift;
        Motion(shift, TranslateTransform.YProperty, 140, 0, 300);
        Fade(page, 0, 1, 167);
    }

    private static void Fade(UIElement target, double from, double to, int ms)
    {
        target.BeginAnimation(OpacityProperty, null);
        target.Opacity = to;
        if (!SystemParameters.ClientAreaAnimation) return;
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new LinearDoubleKeyFrame(from, TimeSpan.Zero));
        frames.KeyFrames.Add(new SplineDoubleKeyFrame(to, TimeSpan.FromMilliseconds(ms),
            to > from ? new KeySpline(0,0,0,1) : new KeySpline(1,0,1,1)));
        target.BeginAnimation(OpacityProperty, frames);
    }

    private void Reveal()
    {
        _hideAt = Environment.TickCount64 + 2700;
        if (!_hidden && HeaderPanel.Visibility == (_full ? Collapsed : Visible)) return;
        _hidden = false;
        ++_transition;
        HeaderPanel.Visibility = _full ? Collapsed : Visible;
        Controls.Visibility = Visible;
        Fade(Controls, 0, 1, 167);
        Fade(HeaderPanel, 0, 1, 167);
    }

    private static bool IsKeyboardFocusWithinMenu() => Keyboard.FocusedElement is MenuItem or System.Windows.Controls.ContextMenu;

    private System.Drawing.Point _hidePoint;
    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);

    private async void HideChrome()
    {
        if (_hidden || !IsActive) return;
        _hidden = true;
        GetCursorPos(out _hidePoint);
        var id = ++_transition;
        Fade(Controls, 1, 0, 167);
        Fade(HeaderPanel, 1, 0, 167);
        if (SystemParameters.ClientAreaAnimation) await Task.Delay(167);
        if (_transition == id && _hidden) HeaderPanel.Visibility = Controls.Visibility = Collapsed;
    }
}
