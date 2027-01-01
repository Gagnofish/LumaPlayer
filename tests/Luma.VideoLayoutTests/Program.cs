using LumaPlayer;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var original = VideoLayout.Measure(0, 1776, 1376, 44, 169, 1, 1);
Check(original == new VideoLayout(0, 1776, 1376, 44, 1207), "measured 150% reference frame");
var inset = original with { X = 44 };
Check(inset.Contains(44, 44) && inset.Contains(1819, 1206) && !inset.Contains(43, 44) &&
    !inset.Contains(1820, 44) && !inset.Contains(44, 43) && !inset.Contains(44, 1207),
    "pointer limited to the video between title bar, dock and playback controls");
Check(VideoLayout.Measure(0, 1776, 1376, 44, 169, 1, 0) == original with { Top = 0, Bottom = 1376 }, "unmasked window");
Check(VideoLayout.Measure(0, 540, 48, 30, 113, 1, 1).Bottom == 30, "minimum height during resize");
Check(VideoLayout.Measure(0, -1, 0, 0, 0, 1, 1).Width == 0, "transient empty layout");
foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5 })
{
    foreach (var (w, h, t, b) in new[]
    {
        (1920, 1080, 0, 113), (1201, 931, 30, 113), (540, 960, 30, 113),
        (400, 244, 30, 90), (960, 540, 80, 113), (1723, 608, 30, 113)
    })
    {
        var baseline = VideoLayout.Measure(.5, w, h, t, b, scale, 1);
        var prev = baseline;
        for (var i = 1; i <= 200; i++)
        {
            var level = Math.Abs(100 - i) / 100d;
            var frame = VideoLayout.Measure(.5, w, h, t, b, scale, level);
            if (frame != baseline with { Top = frame.Top, Bottom = frame.Bottom } ||
                frame.Top < 0 || frame.Bottom > frame.Height || frame.Top > frame.Bottom ||
                (i <= 100 ? frame.Top > prev.Top || frame.Bottom < prev.Bottom :
                    frame.Top < prev.Top || frame.Bottom > prev.Bottom))
                throw new Exception($"Frame jumped at {scale} {w}x{h} step {i}");
            prev = frame;
        }
        if (prev != baseline) throw new Exception("Reveal did not return to the same pixels");
    }
    Check(true, $"stable host, monotonic clip, full round trip at {scale:P0}");
}

var motion = new ChromeMotion();
motion.Target(false, 0, true);
motion.Tick(ChromeMotion.HideMs / 2);
Check(motion.Running && motion.Level is > .85 and < .90, "visible intermediate frame");
motion.Target(true, 400, true);
var start = motion.Level;
motion.Tick(401);
Check(motion.Level > start && motion.Level - start < .02, "interrupt without jumping");
for (int i = 402; i <= 400 + ChromeMotion.ShowMs; i++)
{
    motion.Target(true, i, true);
    motion.Tick(i);
}
Check(!motion.Running && motion.Level == 1, "continuous pointer activity does not restart reveal");
motion.Target(false, 1000, true);
motion.Tick(1000 + ChromeMotion.HideMs);
Check(!motion.Running && motion.Level == 0, "idle hides completely");
motion.Target(true, 2000, false);
Check(motion.Level == 1 && !motion.Running, "system motion off");
