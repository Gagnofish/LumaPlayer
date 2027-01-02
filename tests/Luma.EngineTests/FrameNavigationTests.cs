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
