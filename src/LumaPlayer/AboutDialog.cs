namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static string ShortcutsTitle => Pick("Keyboard shortcuts", "快捷键");
    private static string UpdatesTitle => Pick("Version and updates", "版本与更新");
    private ContentDialog? _aboutDialog;
    private StackPanel? _updateOptions;

    private async void ShowAbout(bool updates)
    {
        if (_picking || _modal || _playingView && !updates || _closing || _aboutDialog != null) return;
        if (_playingView)
        {
            if (_mini) MiniMode();
            EndViewSwitch();
            RevealControls();
            // The dialog needs the middle of the video overlay as well as
            // the control rows. Keep the same decoder and playback position.
            _surface?.ProjectPage(true);
        }
        _picking = _modal = true;
        var body = new StackPanel { Spacing = updates ? 8 : 2, Padding = new(0, 0, 14, 0) };
        var list = new ScrollViewer
        {
            Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = true
        };
        void Fit(object sender, SizeChangedEventArgs? args) =>
            list.MaxHeight = Math.Clamp(_root.ActualHeight - 218, 100, 510);
        try
        {
            // Keep the title and footer fixed, even when resizing the player.
            Fit(_root, null);
            _root.SizeChanged += Fit;
            var dialog = _aboutDialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot, RequestedTheme = _root.RequestedTheme, Language = UiText.LanguageTag,
                Title = updates ? UpdatesTitle : ShortcutsTitle, Content = list,
                CloseButtonText = Pick("Close", "关闭")
            };
            dialog.Resources["ContentDialogMinWidth"] = 440d;
            if (updates)
            {
                _updateOptions = body;
                dialog.PrimaryButtonClick += (_, args) =>
                {
                    args.Cancel = true;
                    FinishConfirmation(dialog, accepted: true);
                };
                dialog.CloseButtonClick += (_, args) =>
                {
                    if (_confirmation == null) return;
                    args.Cancel = true;
                    FinishConfirmation(dialog, accepted: false);
                };
                dialog.Closing += (_, _) => _updateOptions = null;
                RefreshUpdates();
            }
            else FillShortcuts(body);
            await ShowPageDialogAsync(dialog);
        }
        catch (Exception error)
        {
            StartupLog.Mark($"About dialog failed 0x{error.HResult:X8}");
            Notify(Pick("Couldn't open the dialog. Try again later.", "无法显示对话框，请稍后重试。"), true);
        }
        finally
        {
            _root.SizeChanged -= Fit;
            _aboutDialog = null;
            _updateOptions = null;
            _confirmation = null;
            _downloadText = null;
            _picking = _modal = false;
            if (_playingView)
            {
                _surface?.ProjectPage(false);
                RevealControls();
                MoveVideo();
            }
        }
    }

    private static void FillShortcuts(StackPanel body)
    {
        void Group(string name)
        {
            var heading = Text(name, 14, true);
            heading.Margin = new(0, 12, 0, 4);
            body.Children.Add(heading);
        }
        void Shortcut(string label, string keys)
        {
            var row = Columns(0, -1);
            row.Padding = new(0, 5, 4, 5);
            row.Place(WrappedText(label)).Margin = new(0, 0, 16, 0);
            row.Place(Text(keys, 13, true), 1);
            body.Children.Add(row);
        }

        Shortcut(Pick("Open file", "打开文件"), "Ctrl + O");
        Shortcut(Pick("Back", "返回"), "Alt + ←");
        Group(Pick("Playback", "播放"));
        Shortcut(Pick("Play or pause", "播放或暂停"), Pick("Space", "空格"));
        Shortcut(Pick("Skip back or forward 10 seconds", "后退或前进 10 秒"), "←  /  →");
        Shortcut(TimeTitle, "G");
        Shortcut(Pick("Previous or next frame", "上一帧或下一帧"), ",  /  .");
        Shortcut(Pick("Set A, set B, clear repeat", "设置起点、终点、取消循环"), "L");
        Shortcut(Pick("Adjust volume", "调节音量"), "↑  /  ↓");
        Shortcut(Pick("Mute", "静音"), "M");
        Group(Pick("Navigation", "导航"));
        Shortcut(NowPlayingTitle, "Ctrl + N");
        Shortcut(Pick("Home", "主页"), "Ctrl + Shift + F");
        Shortcut(Pick("Music library", "音乐库"), "Ctrl + R");
        Shortcut(Pick("Video library", "视频库"), "Ctrl + D");
        Shortcut(Pick("Play queue", "播放队列"), "Ctrl + Q");
        Shortcut(Pick("Playlists", "播放列表"), "Ctrl + Y");
        Shortcut(Pick("Settings", "设置"), "Ctrl + G");
        Group(Pick("Audio and video", "音频和视频"));
        Shortcut(Pick("Languages and captions", "语言和字幕"), "Ctrl + L  /  S  /  A");
        Shortcut(Pick("Equalizer", "均衡器"), "Ctrl + Shift + E");
        Shortcut(Pick("Video enhancements", "视频增强功能"), "Ctrl + Shift + V");
        Shortcut(Pick("Rotate video", "旋转视频"), "Ctrl + Shift + R");
        Shortcut(Pick("Zoom to fill", "缩放填充"), "Ctrl + Shift + Z");
        Shortcut(Pick("Mini player", "最小播放器"), "Ctrl + M");
        Shortcut(Pick("Show or hide subtitles", "显示或隐藏字幕"), "V");
        Shortcut(Pick("Toggle full screen", "切换全屏"), "F11 / F");
        Shortcut(Pick("Close dialog or exit full screen", "关闭对话框或退出全屏"), "Esc");
    }
}
