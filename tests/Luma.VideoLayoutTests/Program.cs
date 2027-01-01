using static LumaPlayer.VideoLayout;

static void Check(string name, (int Top, int Height) actual, (int Top, int Height) expected)
{
    if (actual != expected) throw new Exception($"{name}: {actual}, expected {expected}");
    Console.WriteLine($"PASS {name}");
}

// At 150% DPI the visible rows consume 44 and 169 pixels. Both layouts
// place the center of a 1776 x 744 movie at the same y coordinate (688).
Check("visible controls", CenterWideFrame(1376, 44, 1776, 1163, 1776, 744), (169, 1038));
Check("hidden controls", CenterWideFrame(1376, 0, 1776, 1376, 1776, 744), (0, 1376));
Check("odd heights preserve the half-pixel center", CenterWideFrame(1377, 45, 1776, 1161, 1920, 800), (171, 1035));
Check("exact 16:9 fit", CenterWideFrame(1100, 30, 1600, 970, 1920, 1080), (100, 900));
Check("one pixel too short", CenterWideFrame(1099, 30, 1600, 969, 1920, 1080), (30, 969));
Check("full-screen controls visible", CenterWideFrame(1080, 0, 1920, 909, 1920, 1080), (0, 909));
Check("portrait video", CenterWideFrame(1200, 30, 560, 1040, 1080, 1920), (30, 1040));
Check("unknown video dimensions", CenterWideFrame(1200, 30, 560, 1040, 0, 0), (30, 1040));
Check("stage during resize", CenterWideFrame(720, 50, 1400, 680, 1920, 800), (50, 680));
Check("top obstruction larger than bottom", CenterWideFrame(1100, 100, 1600, 960, 1920, 800), (100, 900));
