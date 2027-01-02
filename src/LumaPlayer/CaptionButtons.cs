using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Graphics;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Grid _captions = Columns(46, 46, 46);
    private readonly Border[] _captionFaces = [new(), new(), new()];
    private readonly Windows.UI.ViewManagement.AccessibilitySettings _captionAccessibility = new();
    private readonly FontIcon _maximizeGlyph = Icon("\uE922", 10);
    private Button _minimize = null!, _maximize = null!, _close = null!;
    private bool _windowActive = true, _customCaptions, _overCaption, _maxHot, _maxDown;
    private InputNonClientPointerSource? _nonClient;
    private RectInt32? _snapRect;
    private bool IsMaximized => AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    private void SetupCaptionButtons()
    {
        _captions.VerticalAlignment = V.Top;
        _titleBar.Place(_captions, 1);
        Button Add(int column, FontIcon icon, string id, string name, Action action)
        {
            var button = ButtonOf(icon, name, action, 46, double.NaN);
            _captions.Place(_captionFaces[column], column).Child = button;
            button.VerticalAlignment = V.Stretch;
            button.VerticalContentAlignment = V.Center;
            button.HorizontalContentAlignment = H.Center;
            button.MinWidth = button.MinHeight = 0;
            button.CornerRadius = new(0);
            button.IsTabStop = false;
            button.Resources["ButtonBackgroundPointerOver"] = Clear;
            button.Resources["ButtonBackgroundPressed"] = Clear;
            AutomationProperties.SetAutomationId(button, id);
            button.RegisterPropertyChangedCallback(ButtonBase.IsPointerOverProperty, (_, _) => UpdateCaptionInk());
            button.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (_, _) => UpdateCaptionInk());
            return button;
        }
        _minimize = Add(0, Icon("\uE921", 10), "WindowMinimize", Pick("Minimize", "最小化"),
            () => (AppWindow.Presenter as OverlappedPresenter)?.Minimize());
        _maximize = Add(1, _maximizeGlyph, "WindowMaximize", Pick("Maximize", "最大化"), () =>
        {
            if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
            if (IsMaximized) presenter.Restore();
            else presenter.Maximize();
        });
        _close = Add(2, Icon("\uE8BB", 10), "WindowClose", Pick("Close", "关闭"), async () => await ShutDownAsync());

        // Keep the native maximize hit target for the Windows 11 snap menu.
        // Non-client events paint the hover state only. Windows owns the click.
        try
        {
            _nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            _nonClient.PointerEntered += (_, e) =>
            {
                // Windows consumes pointer messages over drag and snap areas.
                // Keep the controls visible while the user is choosing a layout.
                _overCaption = e.RegionKind is NonClientRegionKind.Caption or NonClientRegionKind.Maximize;
                SetMaxState(e.RegionKind == NonClientRegionKind.Maximize, false);
            };
            _nonClient.PointerExited += (_, _) =>
            {
                _overCaption = false;
                SetMaxState(false, false);
            };
            _nonClient.PointerPressed += (_, e) => SetMaxState(e.RegionKind == NonClientRegionKind.Maximize, true);
            _nonClient.PointerReleased += (_, e) => SetMaxState(e.RegionKind == NonClientRegionKind.Maximize && e.IsPointInRegion, false);
        }
        catch (Exception) { _nonClient = null; }
        _captions.SizeChanged += (_, _) => UpdateSnapRegion();
    }

    private void SetMaxState(bool hover, bool down)
    {
        if (_closing || !_customCaptions || (_maxHot == hover && _maxDown == (hover && down))) return;
        _maxHot = hover;
        _maxDown = hover && down;
        UpdateCaptionInk();
    }

    private void ArrangeCaptionButtons()
    {
        // Windows ignores ButtonHoverBackgroundColor for Close. Use the same
        // WinUI controls as the rest of the player when a custom row is available.
        bool useCustom = _nonClient != null && AppWindow.Presenter is OverlappedPresenter &&
            !_captionAccessibility.HighContrast;
        var bar = AppWindow.TitleBar;
        if (useCustom != _customCaptions || useCustom && bar.PreferredHeightOption != TitleBarHeightOption.Collapsed)
        {
            try
            {
                bar.PreferredHeightOption = useCustom ? TitleBarHeightOption.Collapsed : TitleBarHeightOption.Standard;
                useCustom &= bar.PreferredHeightOption == TitleBarHeightOption.Collapsed;
            }
            catch (Exception) { useCustom = false; }
        }
        _customCaptions = useCustom;
        _captions.Visibility = useCustom ? Visibility.Visible : Collapsed;
        _captions.Height = TitleLayout.CaptionHeight;
        var glyph = IsMaximized ? "\uE923" : "\uE922";
        if (_maximizeGlyph.Glyph != glyph)
        {
            _maximizeGlyph.Glyph = glyph;
            Label(_maximize, IsMaximized ? Pick("Restore", "还原") : Pick("Maximize", "最大化"));
        }
        UpdateSnapRegion();
    }

    private void UpdateSnapRegion()
    {
        if (_nonClient == null || _closing) return;
        try
        {
            if (!_customCaptions || _full || !_motion.Visible || _motion.Running || !_captions.IsLoaded)
            {
                if (_snapRect != null) _nonClient.ClearRegionRects(NonClientRegionKind.Maximize);
                _snapRect = null;
                _overCaption = false;
                SetMaxState(false, false);
                return;
            }
            var scale = _root.XamlRoot.RasterizationScale;
            int Pixels(double width) => (int)Math.Round(width * scale);
            var rect = new RectInt32(AppWindow.ClientSize.Width - Pixels(92), 0,
                Pixels(92) - Pixels(46), Pixels(_captions.Height));
            if (rect.X < 0 || rect.Equals(_snapRect)) return;
            _nonClient.SetRegionRects(NonClientRegionKind.Maximize, [rect]);
            _snapRect = rect;
        }
        catch (Exception)
        {
            // Restore system buttons if Windows cannot offer snap here.
            StartupLog.Mark("Native snap region unavailable");
            _nonClient = null;
            ArrangeCaptionButtons();
        }
    }

    private void UpdateCaptionInk()
    {
        if (_close == null || _closing) return;
        bool dark = _playingView || _root.ActualTheme == ElementTheme.Dark;
        void Paint(int index, Button button, bool hot, bool down)
        {
            bool close = button == _close && (hot || down);
            var icon = (FontIcon)button.Content;
            icon.Foreground = close || dark ? White : Ink;
            icon.Opacity = !_windowActive && !hot ? .36 : down && !close ? .7 : 1;
            _captionFaces[index].Background = close ? Brush(down ? 0xFFAB251Au : 0xFFC42B1Cu) :
                down ? Brush(dark ? 0x17FFFFFFu : 0x0A000000u) :
                hot ? Brush(dark ? 0x0FFFFFFFu : 0x0F000000u) : Clear;
        }
        Paint(0, _minimize, _minimize.IsPointerOver, _minimize.IsPressed);
        Paint(1, _maximize, _maximize.IsPointerOver || _maxHot, _maximize.IsPressed || _maxDown);
        Paint(2, _close, _close.IsPointerOver, _close.IsPressed);
    }
}
