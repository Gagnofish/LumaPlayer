using System.Globalization;
using Luma.Core;

internal static class FrameNavigationTests
{
    internal static void Run(MpvPlayer player, string video, string audio, string picture,
        Action<string, Func<bool>> expect)
    {
        TestTimestamps();
        player.SetSpeed(1);
        player.Load(video);
        Check(!player.StepFrame(false), "ignore commands during replacement");
        expect("frame navigation available on seekable video", () =>
            player.CanStepFrame && !player.Paused && player.Position > .1);
        Check(player.StepFrame(false), "step from play");
        expect("mpv pauses after stepping from playback", () => player.Paused && !player.Ended);

        // The generated FFV1 file has exactly ten frames per second.
        double start = player.Position;
        Check(player.Segment.MarkStart() && player.StepFrame(false), "step with only A set");
        expect("advance one decoded frame and remain paused", () =>
            player.Paused && Math.Abs(player.Position - start - .1) < .01);
        Check(player.StepFrame(true), "step back");
        expect("return to the previous frame and remain paused", () =>
            player.Paused && Math.Abs(player.Position - start) < .01);
        player.Seek(start + 1);
        Check(player.StepFrame(false), "step requested before seek finishes");
        expect("step after an exact seek waits for the decoder", () =>
            player.Paused && Math.Abs(player.Position - start - 1.1) < .01);
        Check(player.Segment.MarkEnd() && !player.CanStepFrame && !player.StepFrame(true), "active A-B guard");
        player.Segment.Clear();
        player.Seek(3);
        for (int i = 0; i < 5; i++) Check(player.StepFrame(true), "queue backward");
        expect("five rapid backsteps after seeking are preserved", () =>
            player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - 2.5) < .01);
        player.Seek(2);
        for (int i = 0; i < 5; i++) Check(player.StepFrame(false), "queue forward");
        player.StepFrame(true);
        player.StepFrame(true);
        expect("reverse pending steps without losing the remaining frames", () =>
            player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - 2.3) < .01);
        player.StepFrame(false);
        player.StepFrame(true);
        Check(player.DisplayPaused, "no play icon flicker during frame inspection");
        var settled = System.Diagnostics.Stopwatch.StartNew();
        expect("immediate forward and back returns to the same frame", () =>
            settled.ElapsedMilliseconds > 300 && player.Paused && !player.FrameStepsPending &&
            Math.Abs(player.Position - 2.3) < .01);
        player.StepFrame(false);
        player.StepFrame(true);
        player.Seek(3.5);
        expect("a new seek cancels pending steps and stays paused", () =>
            player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - 3.5) < .01);
        player.StepFrame(false);
        player.StepFrame(true);
        player.TogglePause();
        expect("Play interrupts frame inspection and continues playing", () =>
            !player.Paused && !player.FrameStepsPending && player.Position > 3.85);
        player.Seek(2);
        player.StepFrame(false);
        player.StepFrame(true);
        var afterSeek = System.Diagnostics.Stopwatch.StartNew();
        expect("opposing steps during a playing seek freeze its target", () =>
            afterSeek.ElapsedMilliseconds > 300 && player.Paused &&
            !player.FrameStepsPending && Math.Abs(player.Position - 2) < .01);
        player.Seek(0);
        player.StepFrame(true);
        expect("a backstep at the start stays on the first frame", () =>
            player.Paused && !player.FrameStepsPending && Math.Abs(player.Position) < .01);
        player.StepFrame(false);
        expect("stepping forward works after reaching the start", () =>
            player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - .1) < .01);
        player.SetPaused(true);
        player.Seek(2);
        Check(player.StepFrame(true), "deferred step before switching media");
        player.Load(audio);
        expect("audio plays normally after frame inspection", () => player.CanSeek && !player.Paused && player.Position > 0);
        Check(!player.CanStepFrame && !player.StepFrame(false), "no frame step on music");
        player.Load(picture);
        expect("load still after frame inspection", () => player.IsStillImage);
        Check(!player.CanStepFrame && !player.StepFrame(true), "no frame step on still images");
        player.Stop();
        Check(!player.StepFrame(false), "no frame step after stop");
        Console.WriteLine("PASS frame stepping disabled during active repeat, on music, pictures and after stop");
    }

    internal static void VariableRate(MpvPlayer player, string video, Action<string, Func<bool>> expect)
    {
        player.Load(video);
        expect("variable frame rate video", () => player.CanStepFrame && player.Position > .1);
        player.SetPaused(true);
        // Every 240 ms the fixture has frames at 0, 40 and 120 ms. Starting
        // at 4.120 s, the next five are 4.200, 4.320, 4.360, 4.440 and 4.560.
        player.Seek(4.12);
        for (int i = 0; i < 5; i++) Check(player.StepFrame(false), "queued VFR forward step");
        bool At(double time) => player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - time) < .01;
        expect("five next-frame requests count decoded frames on VFR", () => At(4.56));
        for (int i = 0; i < 5; i++) Check(player.StepFrame(true), "queued VFR backward step");
        expect("five VFR backsteps restore the exact starting frame", () => At(4.12));
        player.Seek(3.96);
        foreach (char step in "+++-") Check(player.StepFrame(step == '-'), "reversed VFR step");
        expect("a reversal during a seek respects uneven frame intervals", () => At(4.12));
        player.Stop();
    }

    private static void TestTimestamps()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "zh-CN", "en-US", "de-DE" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (var (text, expected) in new[] { ("0", 0d), (" 90 ", 90), ("1:23", 83),
                    ("75:30", 4530), ("1:02:03.5", 3723.5), ("０：０１。２５", 1.25), ("25:00:00.005", 90000.005) })
                {
                    Check(PlaybackTime.TryParse(text, 100000, out var value) && value == expected, text);
                    var formatted = PlaybackTime.Format(value);
                    Check(PlaybackTime.TryParse(formatted, 100000, out var roundTrip) && roundTrip == value, formatted);
                }
                string separator = culture == "de-DE" ? "," : ".";
                Check(PlaybackTime.Format(59.9999) == $"0:01:00{separator}000", "millisecond carry");
                Check(PlaybackTime.Format(90000.005) == $"25:00:00{separator}005", "no day wrap");
            }
            foreach (var invalid in new[] { null, "", "-1", "+1", "1e2", "NaN", "1:60", "1:60:00", ":", "0::0",
                "1:2:3:4", "0.", "0,0001", "1,2.3", "1.2:3", "1:003", "9999999999999999999999", "1; stop" })
                Check(!PlaybackTime.TryParse(invalid, 100000, out _), $"invalid time '{invalid}'");
            Check(!PlaybackTime.TryParse("0:02.6", 2.6, out _) && !PlaybackTime.TryParse("3", 2.6, out _),
                "reject the end of the media and later times");
            Check(!PlaybackTime.TryParse("1", double.NaN, out _) && !PlaybackTime.TryParse("1", 0, out _)
                && !PlaybackTime.TryParse("1", double.PositiveInfinity, out _), "invalid duration");
            Console.WriteLine("PASS absolute timestamps, locale decimal separators, precision and media bounds");
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static void Check(bool result, string detail)
    {
        if (!result) throw new InvalidOperationException($"Frame navigation: {detail}");
    }
}
