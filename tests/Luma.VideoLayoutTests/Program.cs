using LumaPlayer;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

// Physical pixels relative to the client origin in the 150% reference windows.
var home = TitleLayout.Measure(false, false, 1.5);
var maximized = TitleLayout.Measure(false, true, 1.5);
var video = TitleLayout.Measure(true, false, 1.5);
static double TitleCenter(TitleLayout row) => (row.Top + row.Height - row.Bottom) / 2;
Check(home.Back * .75 == 36 && (home.Back + home.Brand / 2) * 1.5 == 102 &&
    (home.Back + home.Brand) * 1.5 == 132 && Math.Round(TitleCenter(home) * 1.5) == 35,
    "restored home back button, logo and title at 150%");
Check(TitleCenter(maximized) * 1.5 == 27 && Math.Round((home.Height + 8) * 1.5) == 71 &&
    (maximized.Height + 8) * 1.5 == 63, "home search and title move together when maximized");
Check(video == TitleLayout.Measure(true, true, 1.5) && TitleCenter(video) * 1.5 == 24 &&
    video.Back * 1.5 == 72 && video.Height * 1.5 == 48 && video.Back + video.Brand == 88,
    "playback title centered in a 48 px row with a 72 px Back target at 150%");

foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5 })
{
    var caption = TitleLayout.Measure(true, false, scale);
    Check(caption.Height == 32 && caption.Back == 48 &&
        TitleCenter(caption) * scale == Math.Round(caption.Height * scale) / 2,
        $"Back, arrow and title share a whole-pixel center at {scale:P0}");
    WindowLayout? last = null;
    int navigationChanges = 0, transportChanges = 0;
    var widths = Enumerable.Range((int)(320 * scale), (int)(800 * scale));
    foreach (int px in widths.Concat(widths.Reverse()))
    {
        // Include the opposite one-pixel delta often reported after rounding.
        foreach (int position in new[] { px, px - 1, px + 1, px })
        {
            var width = position / scale;
            var next = WindowLayout.Measure(width, last);
            if (last is { } prior)
            {
                if (prior.Expanded != next.Expanded) navigationChanges++;
                if (prior.Transport != next.Transport) transportChanges++;
            }
            if (next.Transport > width + 8 || (width < 928 && next.Expanded) || (width >= 952 && !next.Expanded))
                throw new Exception($"Unexpected layout at {width} DIP: {next}");
            last = next;
        }
    }
    Check(navigationChanges == 2 && transportChanges == 16, $"no repeated reflow at {scale:P0} during drag");
}
var wide = WindowLayout.Measure(1140, null);
Check(WindowLayout.Measure(940, wide).Expanded && !WindowLayout.Measure(940, new(830, false)).Expanded,
    "navigation retains its previous state at the breakpoint");

var scrub = new SeekGesture();
scrub.Begin(0);
var previews = new List<double>();
for (int tick = 0; tick <= 1000; tick += 16)
{
    scrub.Move(tick * .001);
    if (tick % 80 == 0 && scrub.TakePreview(tick) is double preview) previews.Add(preview);
}
Check(previews.Count == 6 && previews[0] == .16 && previews[^1] == .96,
    "continuous input previews only the newest thumb position");
Check(scrub.PauseForPreview(false) && !scrub.PauseForPreview(false) && scrub.ResumeOnRelease,
    "only the first moving preview pauses playback");
Check(scrub.Finish() == (.992, false) && !scrub.Active && !scrub.ResumeOnRelease,
    "release commits the final value immediately");
Check(scrub.Finish() == (null, false) && scrub.TakePreview(1500) == null,
    "capture loss cannot replay the previous seek");
scrub.Begin(2000);
scrub.Move(3);
Check(!scrub.PauseForPreview(true) && !scrub.ResumeOnRelease, "a paused video stays paused after a drag");
Check(scrub.DeferEnd() && scrub.TakePreview(2500) == null && scrub.Finish() == (3, true),
    "EOF during a drag waits for the chosen target");
scrub.Begin(3000);
Check(scrub.DeferEnd() && scrub.Finish() == (null, true) && !scrub.DeferEnd(),
    "release without movement preserves normal queue advance");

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
            var notice = VideoLayout.Measure(.5, w, h, t, b, scale, level, notice: true);
            if (notice != frame with { Top = baseline.Top })
                throw new Exception($"Notice uncovered at {scale} {w}x{h} step {i}");
            if (Math.Abs(VideoLayout.Slide(t, scale, level) * scale - (baseline.Top - frame.Top)) > .0001 ||
                Math.Abs(VideoLayout.Slide(b, scale, level) * scale - (frame.Bottom - baseline.Bottom)) > .0001)
                throw new Exception($"XAML and video edges differ at {scale} {w}x{h} step {i}");
            if (frame != baseline with { Top = frame.Top, Bottom = frame.Bottom } ||
                frame.Top < 0 || frame.Bottom > frame.Height || frame.Top > frame.Bottom ||
                (i <= 100 ? frame.Top > prev.Top || frame.Bottom < prev.Bottom :
                    frame.Top < prev.Top || frame.Bottom > prev.Bottom))
                throw new Exception($"Frame jumped at {scale} {w}x{h} step {i}");
            prev = frame;
        }
        if (prev != baseline) throw new Exception("Reveal did not return to the same pixels");
    }
    Check(true, $"stable host, pixel-aligned slide and protected notice at {scale:P0}");
}

var motion = new ChromeMotion();
motion.Target(false, 0, true);
Check(motion.DurationMs == ChromeMotion.HideMs, "compositor and subtitle clocks share the full hide duration");
motion.Tick(ChromeMotion.HideMs / 2);
Check(motion.Running && motion.Level is > .85 and < .90, "visible intermediate frame");
motion.Target(true, 400, true);
var start = motion.Level;
Check(motion.DurationMs == ChromeMotion.ShowMs * (1 - start), "reveal duration scales with remaining distance");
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
Check(motion.Level == 1 && motion.CaptionLevel == 1 && !motion.Running, "system motion off");

motion.Target(false, 3000, false);
motion.Target(true, 3000, true);
double ahead = motion.CaptionLevel;
motion.Tick(3042);
Check(ahead > 0 && ahead == motion.Level && motion.CaptionLevel > motion.Level,
    "subtitles anticipate the rising controls by one 24 fps frame");
double rendered = motion.Level;
motion.Target(false, 3042, true);
Check(motion.DurationMs == ChromeMotion.HideMs * rendered, "interrupted reveal shortens the next hide");
Check(motion.Level == rendered && motion.CaptionLevel == rendered,
    "reversing the reveal cancels lookahead without moving the bar");
motion.Tick(3100);
Check(motion.Level < rendered && motion.CaptionLevel == motion.Level, "subtitles never drop ahead of the bar");
motion.Target(false, 3100, false);
Check(motion.Level == 0 && motion.CaptionLevel == 0 && !motion.Running,
    "turning off animations finishes a running hide including subtitle clearance");
