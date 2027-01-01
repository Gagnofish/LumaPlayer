namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private readonly Grid _home = new() { Padding = new(22, 4, 22, 22) };
    private readonly Grid _hero = new() { CornerRadius = new(14), Background = Brush(0xFF14142B) };
    private readonly Image _heroImage = new() { Stretch = Stretch.UniformToFill };
    private readonly Image _heroIcon = new() { Width = 50, Height = 50 };
    private readonly TextBlock _wordmark = Text("Luma", 44, true);
    private readonly StackPanel _intro = new() { Spacing = 10, VerticalAlignment = V.Center };
    private readonly Grid _recent = new() { Margin = new(0, 16, 0, 0) };
    private readonly StackPanel _historyRows = new() { Spacing = 5 };
    private readonly ScrollViewer _scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private void SetupHome()
    {
        _home.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _home.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _home.Place(_hero);
        _hero.Place(_heroImage);
        _hero.Place(_intro);
        _hero.RequestedTheme = ElementTheme.Dark;
        _wordmark.Foreground = White;
        _wordmark.CharacterSpacing = -35;
        _intro.Children.Add(Row(12, _heroIcon, _wordmark));
        var lead = Text("将视频或音乐拖到这里", 16, opacity: .85);
        lead.Margin = new(4, 0, 0, 12);
        _intro.Children.Add(lead);
        var open = ActionButton(Row(10, Icon("\uE8E5", 17), Text("打开文件", 15, true),
            Text("Ctrl + O", 12, opacity: .68)), "打开文件  Ctrl+O", () => Pick(), 190, 43);
        open.CornerRadius = new(8);
        open.Margin = new(4, 0, 0, 0);
        _intro.Children.Add(open);
        _home.Place(_recent, row: 1);
        _recent.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _recent.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var heading = _recent.Place(Columns(0, -1));
        heading.Margin = new(0, 0, 0, 9);
        heading.Place(Text("最近播放", 20, true));
        heading.Place(ButtonOf(Row(7, Icon("\uE74D", 14), Text("清空记录", 13)), "清空记录",
            ClearHistory, 100), 1);
        _scroller.Content = _historyRows;
        _recent.Place(_scroller, row: 1);
        _home.SizeChanged += (_, _) => AdjustHome();
        ShowHistory();
    }

    private void AdjustHome()
    {
        var small = _home.ActualWidth < 640;
        var recent = _history.Entries.Count > 0;
        _home.RowDefinitions[0].Height = recent
            ? new GridLength(Math.Clamp(_home.ActualHeight * .44, 186, 330))
            : new GridLength(1, GridUnitType.Star);
        _home.RowDefinitions[1].Height = recent ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        _intro.Margin = new(small ? 20 : Math.Clamp(_home.ActualWidth * .059, 34, 86), 0, 0, 0);
        _heroIcon.Width = _heroIcon.Height = small || recent ? 39 : 52;
        _wordmark.FontSize = small || recent ? 35 : 48;
        _heroImage.Opacity = small ? .55 : 1;
    }

    private void ShowHistory()
    {
        _historyRows.Children.Clear();
        _recent.Visibility = _history.Entries.Count == 0 ? Collapsed : Visibility.Visible;
        AdjustHome();
        foreach (var entry in _history.Entries)
        {
            var path = entry.Path;
            var row = Columns(0, 46);
            row.Background = Brush(0x0D888899);
            row.CornerRadius = new(8);
            var grid = Columns(52, 0, -1);
            var sign = Icon("\uE768", 17);
            sign.HorizontalAlignment = H.Center;
            grid.Place(sign);
            var tags = new StackPanel { Spacing = 3, VerticalAlignment = V.Center };
            tags.Children.Add(Text(FileLabel(path), 15, true));
            var ext = Extension(path);
            tags.Children.Add(Text((ext.Length > 0 ? ext + "   ·   " : "") +
                entry.LastPlayed.ToLocalTime().ToString("yyyy/MM/dd  HH:mm"), 12, opacity: .65));
            grid.Place(tags, 1);
            if (entry.Duration > 0)
            {
                var progress = new StackPanel { Spacing = 5, Margin = new(12, 0, 10, 0), VerticalAlignment = V.Center };
                progress.Children.Add(Text($"{Clock(entry.Position)}  /  {Clock(entry.Duration)}", 12, opacity: .8));
                progress.Children.Add(new ProgressBar { Value = entry.Position / entry.Duration * 100, Height = 4 });
                grid.Place(progress, 2);
            }
            var play = ButtonOf(grid, path, () => Accept([path]), double.NaN, 65);
            play.HorizontalAlignment = play.HorizontalContentAlignment = H.Stretch;
            row.Place(play);
            row.Place(Tool("\uE711", "移除这条记录", () =>
            {
                _history.Remove(path);
                ShowHistory();
            }), 1);
            _historyRows.Children.Add(row);
        }
        _scroller.ChangeView(null, 0, null);
    }

    private async void ClearHistory()
    {
        if (_picking) return;
        _picking = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "清空最近播放？", Content = "所有续播位置会一并清除。本地视频和音乐文件会保留。",
                PrimaryButtonText = "清空", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close,
                XamlRoot = _root.XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                _history.Clear();
                ShowHistory();
            }
        }
        finally { _picking = false; }
    }
}
