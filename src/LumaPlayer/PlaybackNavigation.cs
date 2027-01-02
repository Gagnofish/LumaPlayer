using Microsoft.UI.Xaml.Automation;
using Windows.System;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static string SeekMenuTitle => Pick("Seek and repeat", "定位与循环");
    private static string TimeTitle => Pick("Go to time", "跳转到时间");
    private static string ClearSegmentTitle => Pick("Clear A–B repeat", "取消片段循环");
    private static string ClearStartTitle => Pick("Clear start point", "清除起点");
    private static string EndSegmentTitle => Pick("Set end point (B)", "设置终点 B");
    private static string StartSegmentTitle => Pick("Set start point (A)", "设置起点 A");
    private Flyout? _timeEntry;

    private MenuFlyoutSubItem SeekMenu(MpvPlayer player)
    {
        var menu = Submenu(SeekMenuTitle, "\uE916");
        void Add(string title, Action action, string shortcut, bool enabled = true)
        {
            var item = Menu(title, player.ForCurrentFile(action));
            item.KeyboardAcceleratorTextOverride = shortcut;
            item.IsEnabled = enabled;
            menu.Items.Add(item);
        }

        Add(TimeTitle, ShowTimeEntry, "G");
        if (player.CanStepFrame)
        {
            Add(Pick("Previous frame", "上一帧"), () => StepVideo(true), ",");
            Add(Pick("Next frame", "下一帧"), () => StepVideo(false), ".", !player.Ended);
        }
        var segment = player.Segment;
        if (segment.Available)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            if (!segment.Active)
                Add(segment.A.HasValue ? EndSegmentTitle : StartSegmentTitle, CycleSegment, "L");
            if (segment.A.HasValue)
                Add(segment.Active ? ClearSegmentTitle : ClearStartTitle, ClearSegment, segment.Active ? "L" : "");
        }
        return menu;
    }

    private void ShowTimeEntry()
    {
        if (_player is not { CanSeek: true } p || _closing || _scrub.Active || _timeEntry != null) return;
        var body = AdjustmentBody();
        body.Spacing = 8;
        body.Children.Add(Text(TimeTitle, 14, true));
        var row = Columns(0, -1);
        row.ColumnSpacing = 8;
        var input = row.Place(new TextBox
        {
            Text = PlaybackTime.Format(p.Position), MaxLength = 32,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false
        });
        AutomationProperties.SetName(input, TimeTitle);
        var go = row.Place(CommandButton(Pick("Go", "跳转"), null), 1);
        body.Children.Add(row);
        var hint = WrappedText("", 12, opacity: .8);
        body.Children.Add(hint);
        void Validate()
        {
            go.IsEnabled = PlaybackTime.TryParse(input.Text, p.Duration, out _);
            var limit = PlaybackTime.Format(p.Duration);
            hint.Text = go.IsEnabled || string.IsNullOrWhiteSpace(input.Text)
                ? Pick($"Seconds or h:mm:ss  ·  Duration {limit}", $"可输入秒数或时分秒，总时长 {limit}")
                : Pick($"Enter a valid time before {limit}.", $"请输入早于 {limit} 的有效时间。");
            AutomationProperties.SetHelpText(input, hint.Text);
        }
        input.TextChanged += (_, _) => Validate();
        Validate();
        input.Loaded += (_, _) =>
        {
            input.Focus(FocusState.Keyboard);
            input.SelectAll();
        };
        var popup = _timeEntry = ShowAdjustment(body);
        popup.Closed += (_, _) => _timeEntry = null;
        var jump = p.ForCurrentFile(() =>
        {
            if (_closing || !p.CanSeek || !PlaybackTime.TryParse(input.Text, p.Duration, out double time)) return;
            ResetSeek();
            CommitSeek(p, time);
            ShowSeekTarget(p, time);
            popup.Hide();
        });
        go.Click += (_, _) => jump();
        input.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            jump();
        };
    }

    private DispatcherTimer? _frameTimer;

    private void StepVideo(bool backward)
    {
        if (_scrub.Active || _stillImage || _player?.StepFrame(backward) != true) return;
        // Only pump the decoder faster while a step is waiting. The normal
        // UI, history and system media controls keep their lower refresh rate.
        if (_player.FrameStepsPending)
        {
            if (_frameTimer == null)
            {
                _frameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                _frameTimer.Tick += (_, _) =>
                {
                    if (!_closing && _player is { FrameStepsPending: true } player) player.Poll();
                    if (_closing || _player?.FrameStepsPending != true) _frameTimer.Stop();
                };
            }
            if (!_frameTimer.IsEnabled) _frameTimer.Start();
        }
        _holdSeekUntil = 0;
        RevealControls();
    }

    private void CycleSegment()
    {
        if (_scrub.Active || _player?.Segment is not { Available: true } segment) return;
        if (segment.Active) { ClearSegment(); return; }
        if (!segment.A.HasValue)
        {
            if (segment.MarkStart())
                Notify(Pick($"Start set at {PlaybackTime.Format(segment.A!.Value)}. Select “{EndSegmentTitle}” where the loop should end.",
                    $"起点 A 已设为 {PlaybackTime.Format(segment.A!.Value)}，播放到想循环的片段末尾时选择“{EndSegmentTitle}”。"));
            else Notify(Pick("Choose a start at least half a second before the end.", "起点距结尾至少需要 0.5 秒。"));
        }
        else if (!segment.CanMarkEnd)
            Notify(Pick("Choose an end at least half a second after A.", "终点 B 应比起点 A 至少晚 0.5 秒。"));
        else if (segment.MarkEnd())
        {
            ResetSeek();
            Notify(Pick("Repeating A–B. Select A–B to stop repeating.", "正在循环播放，点击 A–B 取消。"));
        }
        RevealControls();
    }

    private void ClearSegment()
    {
        if (_player?.Segment.Clear() != true) return;
        Notify(Pick("A–B repeat cleared.", "已清除片段标记。"));
        RevealControls();
    }

    // Reuse the repeat button while a section is marked. Restore the existing
    // queue repeat mode on clear, a seek outside the range, or a new file.
    private (double? A, double? B) _shownSegment;
    private void UpdateSegmentButton(MpvPlayer.SegmentRepeat? segment)
    {
        var marks = (segment?.A, segment?.B);
        if (_shownSegment == marks) return;
        _shownSegment = marks;
        if (marks.A is not double a)
        {
            _repeat.Content = _repeatIcon;
            UpdateRepeatButton();
            return;
        }
        var badge = Text(marks.B.HasValue ? "A–B" : "A", 13, true);
        // This mark occupies the same fixed-size cell as the repeat glyph.
        // The full label and timestamps remain available to assistive tools.
        badge.IsTextScaleFactorEnabled = false;
        badge.Foreground = Accent;
        _repeat.Content = badge;
        var range = PlaybackTime.Format(a);
        if (marks.B is double b) range += " – " + PlaybackTime.Format(b);
        Label(_repeat, (marks.B.HasValue ? ClearSegmentTitle : ClearStartTitle) + "   " + range);
    }
}
