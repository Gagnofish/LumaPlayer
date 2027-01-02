using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private enum Location { Home, Music, Videos, Queue, Playlists, Settings, Results, Playlist, History }
    private readonly NavigationView _navigation = new()
    {
        IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed, IsSettingsVisible = false,
        IsPaneToggleButtonVisible = false, IsTitleBarAutoPaddingEnabled = false,
        IsPaneOpen = true, OpenPaneLength = 320, CompactPaneLength = 48,
        PaneDisplayMode = NavigationViewPaneDisplayMode.Left, AlwaysShowHeader = false
    };
    private readonly Dictionary<Location, NavigationViewItem> _destinations = new();
    private readonly Stack<(Location Page, string? Detail)> _trail = new();
    private readonly AutoSuggestBox _search = new() { PlaceholderText = Pick("Search", "搜索"), QueryIcon = Icon("\uE721", 12) };
    private readonly Border _pageBackground = new() { IsHitTestVisible = false };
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
        // Avoid rounding a 1 DIP pane border and a compensating negative
        // margin separately. The item inset is the only horizontal offset.
        _navigation.Resources["NavigationViewBorderThickness"] = new Thickness(0);
        _navigation.Resources["NavigationViewPaneContentGridMargin"] = new Thickness(0, 3, 0, 3);
        _navigation.Resources["NavigationViewItemButtonMargin"] = new Thickness(4, 2, 4, 2);
        _navigation.AutoSuggestBox = _search;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_search, _search.PlaceholderText);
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
        Add(Location.Home, Pick("Home", "主页"), "\uE80F");
        Add(Location.Music, Pick("Music library", "音乐库"), "\uE8D6");
        Add(Location.Videos, Pick("Video library", "视频库"), "\uE8B2");
        _navigation.MenuItems.Add(new NavigationViewItemSeparator());
        Add(Location.Queue, Pick("Play queue", "播放队列"), "\uEA37");
        Add(Location.Playlists, Pick("Playlists", "播放列表"), "\uE93C");
        Add(Location.Settings, Pick("Settings", "设置"), "\uE713", true);

        _destinations[Location.Queue].Icon = QueueIcon();
        _navigation.Content = _body;
        _body.Place(_content);
        // Reuse the page clip during a live resize.
        var clip = new RectangleGeometry();
        _body.Clip = clip;
        _body.SizeChanged += (_, e) => clip.Rect = new(new(), e.NewSize);
        _navigation.ItemInvoked += (_, args) =>
        {
            if (args.InvokedItemContainer is NavigationViewItem { Tag: string playlist })
            {
                Navigate(Location.Playlist, playlist);
                return;
            }
            foreach (var pair in _destinations)
                if (pair.Value == args.InvokedItemContainer) { Navigate(pair.Key); break; }
        };
        _home.RowDefinitions.Add(new() { Height = new GridLength(70) });
        _home.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        // A file launch can discover an update before Home is first built.
        // Reserve the last row here so the notice can never become the title row.
        _home.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var pageTitle = _home.Place(Text(Pick("Home", "主页"), 40));
        pageTitle.VerticalAlignment = V.Top;
        pageTitle.Margin = new(56, 0, 0, 0);
        _heroImage.Margin = new(0, 0, 0, 6);
        var welcome = new StackPanel { VerticalAlignment = V.Center, Spacing = 8 };
        welcome.Children.Add(WrappedText(Pick("Welcome to Media Player", "欢迎使用新媒体播放器"), 28.5));
        var description = WrappedText(Pick("Play audio and video files and browse your personal library with this app.",
            "使用此应用播放音频和视频文件并浏览个人库。"), opacity: .65);
        description.MaxWidth = 364;
        welcome.Children.Add(description);
        var split = _openFile = new SplitButton
        {
            Content = Row(8, Icon("\uE838", 12), Text(Pick("Open file", "打开文件"))), HorizontalAlignment = H.Left,
            Background = Accent, Foreground = Ink, MinWidth = 134, MinHeight = 30, Padding = new(9, 3, 9, 4),
            Flyout = OpenCommands()
        };
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            split.Resources["SplitButtonForeground" + state] = Ink;
            split.Resources["SplitButtonBackground" + state] = state == "" ? Accent : AccentHover;
        }
        split.Resources["SplitButtonForegroundSecondary"] = Ink;
        split.Resources["SplitButtonForegroundSecondaryPressed"] = Ink;
        split.Click += (_, _) => PickFiles();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(split, Pick("Open file", "打开文件"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAcceleratorKey(split, "Ctrl+O");
        welcome.Children.Add(split);
        _home.Place(WelcomeRow(_heroImage, welcome, new(21, 0, 12, 0)), row: 1);
    }

    // Give text and the action their native size. Only the illustration uses
    // the remaining space, so a resize never transforms text or hit targets.
    private static FrameworkElement WelcomeRow(FrameworkElement art, StackPanel prompt, Thickness margin)
    {
        var row = new WelcomePanel { Margin = margin };
        row.Children.Add(new Viewbox
        {
            Child = art, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly
        });
        row.Children.Add(new ScrollViewer
        {
            Content = prompt, IsTabStop = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new(3)
        });
        return row;
    }

    private sealed partial class WelcomePanel : Panel
    {
        private double _gap;

        protected override Size MeasureOverride(Size available)
        {
            // Constrain the prompt first, then take only spare width.
            var art = Children[0];
            var prompt = Children[1];
            prompt.Measure(new(Math.Min(386, available.Width), available.Height));
            double spare = Math.Max(0, available.Width - prompt.DesiredSize.Width);
            _gap = Math.Min(29, spare / 3);
            art.Measure(new(spare - _gap, available.Height));
            return new(art.DesiredSize.Width + _gap + prompt.DesiredSize.Width,
                Math.Max(art.DesiredSize.Height, prompt.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size size)
        {
            var art = Children[0].DesiredSize;
            var prompt = Children[1].DesiredSize;
            double x = Math.Max(0, (size.Width - art.Width - _gap - prompt.Width) / 2);
            Children[0].Arrange(new(x, (size.Height - art.Height) / 2, art.Width, art.Height));
            Children[1].Arrange(new(x + art.Width + _gap, (size.Height - prompt.Height) / 2, prompt.Width, prompt.Height));
            return size;
        }
    }

    private void Navigate(Location target, string? detail = null, bool remember = true, string? group = null)
    {
        if (target == Location.Playlist && (detail == null || !_library.Playlists.ContainsKey(detail)))
        {
            target = Location.Playlists;
            detail = null;
        }
        var changed = _page != target || _detail != detail;
        if (remember && changed) _trail.Push((_page, _detail));
        if (changed || group != null)
        {
            _pageStart = 0;
            _group = group;
            _librarySelection.Clear();
        }
        _page = target;
        _detail = detail;
        if (target != Location.Results) _search.Text = "";
        if (_playingView) ShowVideo(false);
        else RenderPage(changed, back: !remember);
    }

    private Storyboard? _pageMotion;

    private void RenderPage(bool animate, bool back = false)
    {
        // A shell launch can play a whole video without ever visiting Home.
        if (_navigation.Content == null) SetupHome();
        _thumbnailGeneration++;
        var current = _page switch
        {
            Location.Playlist => Location.Playlists, Location.History => Location.Queue, _ => _page
        };
        _navigation.SelectedItem = PlaylistNavigation() ?? _destinations.GetValueOrDefault(current);
        _back.IsEnabled = _trail.Count > 0;
        bool interrupted = _pageMotion != null;
        if (interrupted) ResetPageMotion();
        var next = _page == Location.Home ? (FrameworkElement)_home : LibraryPage();
        // A second navigation supersedes the in-flight transition. Don't
        // snap the previous content back and start another full slide.
        if (interrupted || !animate || !_accessibility.AnimationsEnabled || !_content.IsLoaded || ReferenceEquals(_content.Content, next))
        {
            _content.Content = next;
            return;
        }

        _content.IsHitTestVisible = false;
        var leaving = _pageMotion = Motion(entering: false, back);
        leaving.Completed += (_, _) =>
        {
            if (_pageMotion != leaving || _closing) return;
            ResetPageMotion();
            _content.Content = next;
            if (!_accessibility.AnimationsEnabled) return;
            _pageMotion = Motion(entering: true, back);
            BeginMotion(_pageMotion, next);
        };
        BeginMotion(leaving, next);
    }

    private void ResetPageMotion()
    {
        var previous = _pageMotion;
        _pageMotion = null;
        previous?.Stop();
        _content.IsHitTestVisible = true;
        _content.ClearValue(UIElement.RenderTransformProperty);
        _content.Opacity = 1;
    }

    private void BeginMotion(Storyboard storyboard, FrameworkElement next)
    {
        try { storyboard.Begin(); }
        catch (Exception)
        {
            _pageMotion = null;
            ResetPageMotion();
            _content.Content = next;
        }
    }

    private Storyboard Motion(bool entering, bool back)
    {
        // Microsoft Learn, "Motion in practice": exit in 150 ms, enter in
        // 300 ms in either direction. Back reverses the slide, not the clock.
        var motion = new Storyboard();
        void Animate(DependencyObject target, string property, double from, double to)
        {
            var timeline = new DoubleAnimationUsingKeyFrames();
            timeline.KeyFrames.Add(new DiscreteDoubleKeyFrame
            {
                Value = from, KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero)
            });
            timeline.KeyFrames.Add(new SplineDoubleKeyFrame
            {
                Value = to,
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(entering ? 300 : 150)),
                KeySpline = entering
                    ? new KeySpline { ControlPoint1 = new(0, 0), ControlPoint2 = new(0, 1) }
                    : new KeySpline { ControlPoint1 = new(1, 0), ControlPoint2 = new(1, 1) }
            });
            Storyboard.SetTarget(timeline, target);
            Storyboard.SetTargetProperty(timeline, property);
            motion.Children.Add(timeline);
        }
        if (entering != back)
        {
            var translate = new TranslateTransform();
            _content.RenderTransform = translate;
            Animate(translate, "Y", entering ? 150 : 0, entering ? 0 : 150);
        }
        if (entering || !back) Animate(_content, "Opacity", entering ? 0 : 1, entering ? 1 : 0);
        if (entering) motion.Completed += (_, _) =>
        {
            if (_pageMotion == motion && !_closing) ResetPageMotion();
        };
        return motion;
    }
}
