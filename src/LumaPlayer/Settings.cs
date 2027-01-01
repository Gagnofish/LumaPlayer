using Microsoft.UI.Xaml.Automation;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private void SettingsPage(StackPanel page)
    {
        var sections = new StackPanel { Spacing = 2, Margin = new(0, 20, 0, 0) };
        page.Children.Add(sections);

        void Section(string title)
        {
            var heading = Text(title, 14, true);
            heading.Margin = new(2, sections.Children.Count == 0 ? 0 : 28, 0, 2);
            sections.Children.Add(heading);
        }

        void Card(string title, string glyph, FrameworkElement action, UIElement body)
        {
            var row = Columns(24, 0, -1);
            row.Place(Icon(glyph, 20));
            row.Place(Text(title), 1).Margin = new(18, 0, 8, 0);
            row.Place(action, 2).VerticalAlignment = V.Center;
            var expander = new Expander
            {
                Header = row, Content = body, MinHeight = 70, MinWidth = 0,
                HorizontalAlignment = H.Stretch, HorizontalContentAlignment = H.Stretch,
                Padding = new(24, 12, 24, 12)
            };
            expander.Resources["ExpanderChevronMargin"] = new Thickness(4, 0, 8, 0);
            AutomationProperties.SetName(expander, title);
            sections.Children.Add(expander);
        }

        static TextBlock Description(string value)
        {
            var text = Text(value, opacity: .75);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            return text;
        }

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
                line.Place(Tool("\uE711", "移除文件夹", async () =>
                {
                    if (!await Confirm("从媒体库中移除文件夹？",
                        "此文件夹将从音乐库和视频库中移除。原始文件会保留。", "移除")) return;
                    _library.RemoveFolder(folder);
                    RenderPage(false);
                }), 1);
                body.Children.Add(line);
            }
            if (body.Children.Count == 0) body.Children.Add(Description("尚未添加文件夹。"));
            body.Children.Add(Description("添加文件夹后，音乐和视频会分别显示在相应的库中。"));
            Card(music ? "音乐库位置" : "视频库位置", "\uE8B7",
                CommandButton("添加文件夹", () => PickFolder(music: music), "\uE8F4"), body);
        }

        void ChoiceCard(string title, string glyph, string[] choices, int selected, Action<int> apply)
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
            Card(title, glyph, current, list);
        }

        Section("库");
        Locations(true);
        Locations(false);
        Card("刷新库", "\uE90F", CommandButton("刷新", () => RefreshLibrary()),
            Description("重新扫描已添加的文件夹，更新音乐库和视频库。"));

        Section("个性化");
        ChoiceCard("应用主题", "\uE771", ["浅色", "深色", "使用系统设置"],
            _library.Theme switch { "Light" => 0, "System" => 2, _ => 1 }, index =>
            {
                _library.Theme = index switch { 0 => "Light", 2 => "System", _ => "Dark" };
                ApplyTheme();
                TintChrome();
            });
        ChoiceCard("主题色", "\uE790", ["热情", "使用系统设置"], _library.UseSystemAccent ? 1 : 0, index =>
        {
            _library.UseSystemAccent = index == 1;
            ApplyAccent();
        });

        Section("隐私");
        Card("最近播放", "\uE81C", CommandButton("清空记录", ClearHistory),
            Description("播放记录和续播位置仅保存在本机。清空记录不会删除媒体文件。"));

        Section("关于");
        var about = Row(8, CommandButton("快捷键", () => Toggle(PanelKind.Keys)),
            CommandButton("版本与更新", () => Toggle(PanelKind.Info)));
        about.Margin = new(0, 4, 0, 0);
        sections.Children.Add(about);
    }
}
