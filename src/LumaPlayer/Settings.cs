using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private void StyleSettingsCard(Expander card, Grid row)
    {
        if (_captionAccessibility.HighContrast) return;

        // Keep WinUI's accessible toggle, animated chevron and expanding body.
        // Only the header should react to the pointer, including the whitespace
        // around the action. Leave the nested button's click handling intact.
        card.Resources["ExpanderChevronPointerOverBackground"] = Clear;
        card.Resources["ExpanderChevronPressedBackground"] = Clear;

        // Use the final dark tones directly. This keeps translucent white out
        // of the antialiased corners, including the first frame and the seam
        // with the expanded body. Leave light and contrast resources to WinUI.
        var face = Brush(0xFF313131);
        var inset = Brush(0xFF2D2D2D);
        var stroke = Brush(0xFF222222);
        card.Resources.ThemeDictionaries["Dark"] = new ResourceDictionary
        {
            ["ExpanderHeaderBackground"] = face,
            ["ExpanderContentBackground"] = inset,
            ["ExpanderHeaderBorderBrush"] = stroke,
            ["ExpanderHeaderBorderPointerOverBrush"] = stroke,
            ["ExpanderHeaderBorderPressedBrush"] = stroke,
            ["ExpanderContentBorderBrush"] = stroke
        };
        card.BackgroundSizing = BackgroundSizing.InnerBorderEdge;

        ToggleButton? attached = null;
        row.Loaded += (_, _) =>
        {
            DependencyObject? parent = row;
            while (parent != null && parent != card && parent is not ToggleButton)
                parent = VisualTreeHelper.GetParent(parent);
            if (parent is not ToggleButton header || header == attached) return;
            attached = header;

            SolidColorBrush normal = null!, hover = null!, pressed = null!;
            void Paint() => header.Background = header.IsPressed ? pressed : header.IsPointerOver ? hover : normal;
            void SetColors()
            {
                bool dark = header.ActualTheme == ElementTheme.Dark;
                normal = dark ? face : Brush(0xB3FFFFFF);
                hover = Brush(dark ? 0xFF383838u : 0x80F9F9F9u);
                pressed = dark ? inset : Brush(0x4DF9F9F9);
                Paint();
            }
            SetColors();
            if (_accessibility.AnimationsEnabled && VisualTreeHelper.GetChildrenCount(header) > 0 &&
                VisualTreeHelper.GetChild(header, 0) is Grid surface)
                surface.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(83) };
            header.ActualThemeChanged += (_, _) => SetColors();
            header.RegisterPropertyChangedCallback(ButtonBase.IsPointerOverProperty, (_, _) => Paint());
            header.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (_, _) => Paint());
        };
    }

    private void SettingsPage(StackPanel page)
    {
        var sections = new StackPanel { Spacing = 3, Margin = new(0, 20, 0, 0) };
        page.Children.Add(sections);

        void Section(string title)
        {
            var heading = Text(title, 14, true);
            heading.Margin = new(2, sections.Children.Count == 0 ? 0 : 28, 0, 2);
            sections.Children.Add(heading);
        }

        void Card(string id, string title, string glyph, FrameworkElement action, UIElement body)
        {
            var row = Columns(24, 0, -1);
            row.Place(Icon(glyph, 20));
            var caption = row.Place(WrappedText(title), 1);
            caption.Margin = new(18, 0, 8, 0);
            row.Place(action, 2).VerticalAlignment = V.Center;
            var expander = new Expander
            {
                Header = row, Content = body, MinHeight = 70, MinWidth = 0,
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                Padding = new(24, 12, 24, 12), CornerRadius = new(5)
            };
            expander.Resources["ExpanderChevronMargin"] = new Thickness(4, 0, 8, 0);
            StyleSettingsCard(expander, row);
            AutomationProperties.SetAutomationId(expander, "Settings" + id);
            if (action is Button) AutomationProperties.SetAutomationId(action, "Settings" + id + "Action");
            AutomationProperties.SetName(expander, title);
            sections.Children.Add(expander);
        }

        static TextBlock Description(string value) => WrappedText(value, opacity: .75);

        void Locations(bool music)
        {
            var body = new StackPanel { Spacing = 4 };
            var entries = music ? _library.Music : _library.Videos;
            var other = music ? _library.Videos : _library.Music;
            var opposite = Environment.GetFolderPath(music
                ? Environment.SpecialFolder.MyVideos : Environment.SpecialFolder.MyMusic);
            // The index stores shared sources. Show mixed folders in both libraries,
            // and keep empty custom folders reachable until their first scan.
            foreach (var folder in _library.Folders)
            {
                string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
                bool UnderFolder(string file) => file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                if (!entries.Any(UnderFolder) &&
                    (other.Any(UnderFolder) || string.Equals(folder, opposite, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var line = Columns(0, -1);
                var path = line.Place(Text(folder));
                ToolTipService.SetToolTip(path, folder);
                line.Place(Tool("\uE711", Pick("Remove folder", "移除文件夹"), async () =>
                {
                    if (!await Confirm(Pick("Remove folder from library?", "从媒体库中移除文件夹？"),
                        Pick("This folder will be removed from both the Music and Video libraries. Your files will stay on this device.", "此文件夹将从音乐库和视频库中移除。原始文件会保留。"), Pick("Remove", "移除"))) return;
                    _library.RemoveFolder(folder);
                    RenderPage(false);
                }), 1);
                body.Children.Add(line);
            }
            if (body.Children.Count == 0) body.Children.Add(Description(Pick("No folders added yet.", "尚未添加文件夹。")));
            body.Children.Add(Description(Pick("When you add a folder, music and videos appear in their respective libraries.", "添加文件夹后，音乐和视频会分别显示在相应的库中。")));
            Card(music ? "MusicFolders" : "VideoFolders",
                music ? Pick("Music library locations", "音乐库位置") : Pick("Video library locations", "视频库位置"), "\uE8B7",
                CommandButton(Pick("Add folder", "添加文件夹"), () => PickFolder(music: music), "\uE8F4"), body);
        }

        void ChoiceCard(string id, string title, string glyph, string[] choices, int selected, Action<int> apply)
        {
            var current = Text(choices[selected]);
            var list = new RadioButtons { MaxColumns = 1 };
            foreach (string label in choices) list.Items.Add(label);
            list.SelectedIndex = selected;
            list.SelectionChanged += (_, _) =>
            {
                int index = list.SelectedIndex;
                if (index < 0 || index == selected) return;
                selected = index;
                current.Text = choices[index];
                apply(index);
            };
            Card(id, title, glyph, current, list);
        }

        Section(Pick("Library", "库"));
        Locations(true);
        Locations(false);
        Card("Refresh", Pick("Refresh library", "刷新库"), "\uE90F", CommandButton(Pick("Refresh", "刷新"), () => RefreshLibrary()),
            Description(Pick("Scan your folders again to update the Music and Video libraries.", "重新扫描已添加的文件夹，更新音乐库和视频库。")));

        Section(Pick("Default apps", "默认应用"));
        var defaultsResult = new InfoBar();
        AutomationProperties.SetAutomationId(defaultsResult, "DefaultAppsResult");
        sections.Children.Add(DefaultAppSettings(defaultsResult));
        sections.Children.Add(defaultsResult);

        Section(Pick("Personalization", "个性化"));
        ChoiceCard("Theme", Pick("App theme", "应用主题"), "\uE771", [Pick("Light", "浅色"), Pick("Dark", "深色"), Pick("Use system setting", "使用系统设置")],
            _library.Theme switch { "Light" => 0, "System" => 2, _ => 1 }, index =>
            {
                _library.Theme = index switch { 0 => "Light", 2 => "System", _ => "Dark" };
                ApplyTheme();
                TintChrome();
            });
        ChoiceCard("Accent", Pick("Accent color", "主题色"), "\uE790", [Pick("Zest", "热情"), Pick("Use system setting", "使用系统设置")], _library.UseSystemAccent ? 1 : 0, index =>
        {
            _library.UseSystemAccent = index == 1;
            ApplyAccent();
        });

        Section(Pick("Privacy", "隐私"));
        Card("Recent", Pick("Recently played", "最近播放"), "\uE81C", CommandButton(Pick("Clear history", "清空记录"), ClearHistory),
            Description(Pick("Playback history and saved positions stay on this device. Clearing history won't delete your files.", "播放记录和续播位置仅保存在本机。清空记录不会删除媒体文件。")));

        Section(Pick("About", "关于"));
        var shortcuts = CommandButton(ShortcutsTitle, () => ShowAbout(updates: false));
        var updates = CommandButton(UpdatesTitle, () => ShowAbout(updates: true));
        AutomationProperties.SetAutomationId(shortcuts, "AboutShortcuts");
        AutomationProperties.SetAutomationId(updates, "AboutUpdates");
        var about = ButtonRow(IsChinese ? 188 : 330, shortcuts, updates);
        about.Margin = new(0, 4, 0, 0);
        sections.Children.Add(about);
    }
}
