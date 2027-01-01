using Microsoft.UI.Xaml.Markup;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private FrameworkElement EmptyLibraryPage(string heading)
    {
        var page = new Grid();
        page.RowDefinitions.Add(new() { Height = new GridLength(70) });
        page.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var title = page.Place(Text(heading, 40));
        title.VerticalAlignment = V.Top;
        title.Margin = new(56, 0, 16, 0);

        bool playlist = _page == Location.Playlists;
        bool music = _page == Location.Music;
        var prompt = new StackPanel { VerticalAlignment = V.Center, Spacing = 8 };
        prompt.Children.Add(Text(playlist ? Pick("You don't have any playlists", "你没有任何播放列表") :
            Pick(music ? "No music found" : "No videos found", $"找不到任何{heading}"), 28.5));
        if (!playlist)
            prompt.Children.Add(Text(Pick(music ? "Your Music library is empty." : "Your Video library is empty.", $"你的{heading}库不包含任何{heading}内容。"), opacity: .65));

        var label = playlist ? Pick("Create a new playlist", "创建一个新的播放列表") : Pick("Add folder", "添加文件夹");
        var icon = playlist ? "\uE710" : "\uE8F4";
        var button = ActionButton(Row(8, Icon(icon, 12), Text(label)), label, () =>
        {
            if (playlist) NewPlaylist([]);
            else PickFolder(music: music);
        }, playlist ? 185 : 115, 32);
        button.HorizontalAlignment = H.Left;
        button.CornerRadius = new(4);
        prompt.Children.Add(button);

        page.Place(new Viewbox
        {
            Child = Row(32, EmptyLibraryArt(_page), prompt),
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Margin = new(16, 0, 16, 0)
        }, row: 1);
        return page;
    }

    private static Grid EmptyLibraryArt(Location page)
    {
        // Each silhouette uses a single brush across the whole icon, including
        // the detached center of the record and the filmstrip perforations.
        const string notes =
            "M37 107V35Q37 29 43 27L110 1Q120 -2 120 8V115" +
            "A23 23 0 1 1 111 97V43L46 68V125A23 23 0 1 1 37 107Z " +
            "M46 35L111 10V33L46 58Z " +
            "M37 125A14 14 0 1 1 9 125A14 14 0 1 1 37 125Z " +
            "M111 115A14 14 0 1 1 83 115A14 14 0 1 1 111 115Z";
        const string film =
            "M21 0H127A21 21 0 0 1 148 21V127A21 21 0 0 1 127 148H21" +
            "A21 21 0 0 1 0 127V21A21 21 0 0 1 21 0Z " +
            "M21 10H127A11 11 0 0 1 138 21V127A11 11 0 0 1 127 138H21" +
            "A11 11 0 0 1 10 127V21A11 11 0 0 1 21 10Z " +
            "M21 21H32V42H21Z M21 63H32V85H21Z M21 106H32V127H21Z " +
            "M116 21H127V42H116Z M116 63H127V85H116Z M116 106H127V127H116Z";
        const string record =
            "M23 0H107A4.5 4.5 0 0 1 107 9H23A4.5 4.5 0 0 1 23 0Z " +
            "M18 18H112A18 18 0 0 1 130 36V130A18 18 0 0 1 112 148H18" +
            "A18 18 0 0 1 0 130V36A18 18 0 0 1 18 18Z " +
            "M18 27H112A9 9 0 0 1 121 36V130A9 9 0 0 1 112 139H18" +
            "A9 9 0 0 1 9 130V36A9 9 0 0 1 18 27Z " +
            "M111 83A46 46 0 1 1 19 83A46 46 0 1 1 111 83Z " +
            "M102 83A37 37 0 1 1 28 83A37 37 0 1 1 102 83Z " +
            "M74 83A9 9 0 1 1 56 83A9 9 0 1 1 74 83Z";
        var (outline, width, fallback) = page switch
        {
            Location.Music => (notes, 120, "\uE8D6"),
            Location.Videos => (film, 148, "\uE8B2"),
            _ => (record, 130, "\uE93C")
        };
        var tile = new Grid { Width = 148, Height = 148, IsHitTestVisible = false };
        var fill = new LinearGradientBrush
        {
            StartPoint = new(.18, .18), EndPoint = new(1, 1),
            GradientStops =
            {
                new GradientStop { Offset = 0, Color = Brush(0xFFED7522).Color },
                new GradientStop { Offset = .34, Color = Brush(0xFFDC5369).Color },
                new GradientStop { Offset = .68, Color = Brush(0xFFB63086).Color },
                new GradientStop { Offset = 1, Color = Brush(0xFF592D76).Color }
            }
        };
        try
        {
            if (XamlBindingHelper.ConvertValue(typeof(Geometry), outline) is Geometry data)
            {
                tile.Place(new ShapePath
                {
                    Width = width, Height = 148, Data = data, Stretch = Stretch.Fill, Fill = fill,
                    HorizontalAlignment = H.Center, VerticalAlignment = V.Center
                });
                return tile;
            }
        }
        catch (Exception) { StartupLog.Mark("使用系统媒体库图标"); }
        tile.Place(Icon(fallback, 120)).Foreground = Accent;
        return tile;
    }
}
