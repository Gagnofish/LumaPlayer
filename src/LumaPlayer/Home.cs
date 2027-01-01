using Microsoft.UI.Xaml.Media.Animation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private enum Location { Home, Music, Videos, Queue, Playlists, Settings, Results, Playlist, History }
    private readonly NavigationView _navigation = new()
    {
        IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed, IsSettingsVisible = false,
        IsPaneToggleButtonVisible = false, IsTitleBarAutoPaddingEnabled = false,
        IsPaneOpen = true, OpenPaneLength = 320, CompactPaneLength = 48,
        ExpandedModeThresholdWidth = 940, CompactModeThresholdWidth = 0,
        PaneDisplayMode = NavigationViewPaneDisplayMode.Auto, AlwaysShowHeader = false
    };
    private readonly Dictionary<Location, NavigationViewItem> _destinations = new();
    private readonly Stack<(Location Page, string? Detail)> _trail = new();
    private readonly AutoSuggestBox _search = new() { PlaceholderText = "搜索", QueryIcon = Icon("\uE721", 12) };
    private readonly Border _titleBody = new();
    private readonly Grid _body = new();
    private readonly Grid _home = new();
    private SplitButton _openFile = null!;
    private readonly Image _heroImage = new() { Width = 264, Height = 264, Stretch = Stretch.Uniform };
    private readonly ContentControl _content = new()
    {
        HorizontalContentAlignment = H.Stretch, VerticalContentAlignment = V.Stretch, IsTabStop = false
    };
    private Location _page;
    private string? _detail;

    private void SetupHome()
    {
        _navigation.Resources["NavigationViewSelectionIndicatorForeground"] = Accent;
        _navigation.Resources["NavigationViewContentGridBorderThickness"] = new Thickness(0);
        _navigation.Resources["NavigationViewContentGridCornerRadius"] = new CornerRadius(0);
        _navigation.Resources["NavigationViewContentBackground"] = Clear;
        _navigation.AutoSuggestBox = _search;
        _search.QuerySubmitted += (_, args) =>
        {
            var query = args.QueryText.Trim();
            if (query.Length > 0) Navigate(Location.Results, query);
        };
        _search.TextChanged += (_, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var q = _search.Text.Trim();
            _search.ItemsSource = q.Length == 0 ? Array.Empty<string>() :
                SearchFiles(q).Select(FileLabel).Distinct().Take(6).ToArray();
        };

        void Add(Location page, string name, string glyph, bool footer = false)
        {
            var item = new NavigationViewItem { Content = name, Icon = Icon(glyph) };
            _destinations[page] = item;
            if (footer) _navigation.FooterMenuItems.Add(item);
            else _navigation.MenuItems.Add(item);
        }
        Add(Location.Home, "主页", "\uE80F");
        Add(Location.Music, "音乐库", "\uE8D6");
        Add(Location.Videos, "视频库", "\uE8B2");
        _navigation.MenuItems.Add(new NavigationViewItemSeparator());
        Add(Location.Queue, "播放队列", "\uEA37");
        Add(Location.Playlists, "播放列表", "\uE93C");
        Add(Location.Settings, "设置", "\uE713", true);

        // Queue has a leading play mark and three baselines at a 16 DIP icon size.
        const string queue = "M0 1L5.4 4L0 7Z M6 3.5H16V4.5H6Z M0 8H16V9.2H0Z M0 12.6H16V13.8H0Z";
        try
        {
            if (Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), queue) is Geometry data)
                _destinations[Location.Queue].Icon = new PathIcon { Data = data };
        }
        catch (Exception) { /* The system list glyph remains available. */ }
        _body.Margin = new(1, 0, 0, 0);
        _navigation.Content = _body;
        _body.Place(_content);
        _navigation.DisplayModeChanged += (_, _) => UpdateLayout();
        _navigation.ItemInvoked += (_, args) =>
        {
            foreach (var pair in _destinations)
                if (pair.Value == args.InvokedItemContainer) { Navigate(pair.Key); break; }
        };
        _home.RowDefinitions.Add(new() { Height = new GridLength(70) });
        _home.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var pageTitle = _home.Place(Text("主页", 40));
        pageTitle.VerticalAlignment = V.Top;
        pageTitle.Margin = new(56, 1, 0, 0);
        _heroImage.Margin = new(0, 0, 0, 6);
        var welcome = new StackPanel { VerticalAlignment = V.Center, Spacing = 8 };
        welcome.Children.Add(Text("欢迎使用新媒体播放器", 28.5));
        welcome.Children.Add(Text("使用此应用播放音频和视频文件并浏览个人库。", 14, opacity: .65));
        var split = _openFile = new SplitButton
        {
            Content = Row(8, Icon("\uE838", 12), Text("打开文件")), HorizontalAlignment = H.Left,
            Background = Accent, Foreground = Ink, Width = 134, Height = 30, Padding = new(9, 3, 9, 4),
            Flyout = new MenuFlyout
            {
                Items =
                {
                    Menu("打开文件夹", () => PickFolder(play: true), "\uE8B7"),
                    Menu("打开 URL", OpenUrl, "\uE71B")
                }
            }
        };
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            split.Resources["SplitButtonForeground" + state] = Ink;
            split.Resources["SplitButtonBackground" + state] = state == "" ? Accent : AccentHover;
        }
        split.Resources["SplitButtonForegroundSecondary"] = Ink;
        split.Resources["SplitButtonForegroundSecondaryPressed"] = Ink;
        split.Click += (_, _) => Pick();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(split, "打开文件");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAcceleratorKey(split, "Ctrl+O");
        welcome.Children.Add(split);
        _home.Place(new Viewbox
        {
            Child = Row(32, _heroImage, welcome),
            Margin = new(21, 0, 12, 0), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly
        }, row: 1);
        Navigate(Location.Home);
    }

    private void Navigate(Location target, string? detail = null, bool remember = true)
    {
        if (target == Location.Playlist && (detail == null || !_library.Playlists.ContainsKey(detail)))
        {
            target = Location.Playlists;
            detail = null;
        }
        var changed = _page != target || _detail != detail;
        if (remember && changed) _trail.Push((_page, _detail));
        if (changed) { _pageStart = 0; _group = null; }
        _page = target;
        _detail = detail;
        if (target != Location.Results) _search.Text = "";
        if (_playingView) ShowVideo(false);
        else
        {
            OpenPanel(PanelKind.None);
            RenderPage(changed, back: !remember);
        }
    }

    private Storyboard? _pageMotion;

    private void RenderPage(bool animate, bool back = false)
    {
        _thumbnailGeneration++;
        var current = _page switch
        {
            Location.Playlist => Location.Playlists, Location.History => Location.Queue, _ => _page
        };
        _navigation.SelectedItem = _destinations.GetValueOrDefault(current);
        _back.IsEnabled = _trail.Count > 0 || _selected != PanelKind.None;
        _pageMotion?.Stop();
        _pageMotion = null;
        _content.IsHitTestVisible = true;
        var next = _page == Location.Home ? (FrameworkElement)_home : LibraryPage();
        if (!animate || !_accessibility.AnimationsEnabled || !_content.IsLoaded || ReferenceEquals(_content.Content, next))
        {
            _content.Content = next;
            return;
        }

        // Mirror WinUI's EntranceNavigationTransitionInfo for code-created page content.
        // The selection indicator and pane use NavigationView's own animation.
        _content.IsHitTestVisible = false;
        var leaving = _pageMotion = Motion(entering: false, back);
        leaving.Completed += (_, _) =>
        {
            if (_pageMotion != leaving || _closing) return;
            leaving.Stop();
            _content.IsHitTestVisible = true;
            _content.Content = next;
            _pageMotion = Motion(entering: true, back);
            BeginMotion(_pageMotion, next);
        };
        BeginMotion(leaving, next);
    }

    private void BeginMotion(Storyboard storyboard, FrameworkElement next)
    {
        try { storyboard.Begin(); }
        catch (Exception)
        {
            _pageMotion = null;
            _content.IsHitTestVisible = true;
            _content.RenderTransform = null;
            _content.Opacity = 1;
            _content.Content = next;
        }
    }

    private Storyboard Motion(bool entering, bool back)
    {
        var slide = entering != back;
        var translate = new TranslateTransform();
        _content.RenderTransform = translate;
        var timeline = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
        var end = new SplineDoubleKeyFrame
        {
            Value = slide ? (entering ? 0 : 140) : (entering ? 1 : 0),
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(slide ? 300 : 150)),
            KeySpline = slide
                ? new KeySpline { ControlPoint1 = new(.1, .9), ControlPoint2 = new(.2, 1) }
                : new KeySpline { ControlPoint1 = new(.7, 0), ControlPoint2 = new(1, .5) }
        };
        timeline.KeyFrames.Add(new DiscreteDoubleKeyFrame
        {
            Value = slide ? (entering ? 140 : 0) : (entering ? 0 : 1),
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero)
        });
        timeline.KeyFrames.Add(end);
        Storyboard.SetTarget(timeline, slide ? translate : _content);
        Storyboard.SetTargetProperty(timeline, slide ? "Y" : "Opacity");
        return new Storyboard { Children = { timeline } };
    }
}
