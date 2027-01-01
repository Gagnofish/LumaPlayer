namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private bool _checkingSubtitles;

    // Compare the same paused synthetic frame with and without captions.
    // The last contrasting row measures real ink, including the outline.
    private async Task CheckSubtitlesAsync()
    {
        if (CurrentFile != Path.Combine(AppContext.BaseDirectory, "Luma-test.mkv"))
            throw new InvalidOperationException("Bundled sample required");
        var p = _player!;
        var original = p.SubtitleTrackId;
        var embedded = p.Tracks.First(t => t.Type == "sub");
        void Controls(bool show)
        {
            _motion.Target(show, Environment.TickCount64, false);
            if (show) RevealControls();
            DrawChrome();
        }
        async Task<TestFrame> Read()
        {
            await Task.Delay(300);
            return await p.ReadTestFrameAsync();
        }
        async Task<int> Measure(string label, TestFrame background)
        {
            var image = await Read();
            var frame = _surface!.Frame!.Value;
            if (!p.Paused || image.Width != frame.Width || image.Height != frame.Height ||
                image.Width != background.Width || image.Height != background.Height)
                throw new InvalidOperationException($"Frame size {image.Width}x{image.Height} changed, expected {frame}");
            int last = LastInk(background, image);
            StartupLog.Mark($"{label} sub-pos {p.SubtitlePosition:0.0}, last ink {last}, bottom {frame.Bottom}/{frame.Height}");
            if (last < frame.Top || last >= frame.Bottom)
                throw new InvalidOperationException(label + " missing or under controls");
            return last;
        }
        _checkingSubtitles = true;
        try
        {
            p.Seek(1);
            p.SetSubtitleTrack(null);
            await Task.Delay(250);
            var plain = await Read();
            p.SetSubtitleTrack(embedded.Id);
            int raised = await Measure("SRT", plain);
            p.SetSubtitleLift(8);
            if (await Measure("SRT +8%", plain) >= raised) throw new InvalidOperationException("Manual lift");
            p.SetSubtitleLift(0);
            Controls(false);
            if (await Measure("SRT idle", plain) <= raised) throw new InvalidOperationException("Idle restore");
            Controls(true);
            string ass = Path.Combine(StartupLog.Folder, "Test.ass");
            File.WriteAllText(ass, """
                [Script Info]
                ScriptType: v4.00+
                PlayResX: 1280
                PlayResY: 720
                [V4+ Styles]
                Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
                Style: Default,Segoe UI,44,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,3,1,2,5,5,10,1
                [Events]
                Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
                Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,Luma Player\N字幕测试
                """);
            p.AddSubtitle(ass);
            await Task.Delay(300);
            var styled = p.Tracks.Single(t => t.External && t.Codec == "ass" && t.Id == p.SubtitleTrackId);
            await Measure("ASS fit", plain);
            p.SetSubtitleTrack(null);
            p.SetZoomToFill(true);
            var fill = await Read();
            p.SetSubtitleTrack(styled.Id);
            await Measure("ASS fill", fill);
            var sup = Path.Combine(StartupLog.Folder, "Test.sup");
            WriteTestBitmap(sup);
            p.AddSubtitle(sup);
            await Task.Delay(350);
            if (!p.Tracks.Any(t => t.External && t.Codec is "hdmv_pgs_subtitle" or "pgssub" && t.Id == p.SubtitleTrackId))
                throw new InvalidOperationException("No PGS track");
            await Measure("PGS fill", fill);
            Controls(false);
            await Measure("PGS idle", fill);
            Controls(true);
            p.SetZoomToFill(false);
            await Measure("PGS fit", plain);
            int? bitmap = p.SubtitleTrackId;
            p.ShowTestSubtitles(false);
            p.SetVideo(0, 2, 0, 0, 0);
            var zoom = await Read();
            p.ShowTestSubtitles(true);
            await Measure("PGS 2x", zoom);
            p.SetSubtitleLift(30);
            await Measure("PGS 2x +30%", zoom);
            p.SetSubtitleLift(0);
            p.SetSubtitleTrack(styled.Id);
            await Measure("ASS 2x", zoom);
            p.SetSubtitleTrack(embedded.Id);
            await Measure("SRT 2x", zoom);
            p.SetSubtitleTrack(bitmap);
            await Measure("PGS 2x reselect", zoom);
            p.Seek(1);
            await Measure("PGS 2x seek", zoom);
            StartupLog.Mark("PASS rendered subtitles");
        }
        finally
        {
            p.ShowTestSubtitles(true);
            p.SetSubtitleTrack(original);
            p.SetSubtitleLift(0);
            p.SetZoomToFill(false);
            p.SetVideo(0, 1, 0, 0, 0);
            Controls(true);
            _checkingSubtitles = false;
        }
    }

    // A synthetic 320 x 20 white PGS object at the very bottom of a 720p
    // frame. No author-provided bottom margin to conceal a positioning error.
    private static void WriteTestBitmap(string path)
    {
        using var stream = File.Create(path);
        void Packet(byte type, byte[] data, uint pts = 0)
        {
            stream.Write("PG"u8);
            Span<byte> header = stackalloc byte[11];
            header.Clear();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header, pts);
            header[8] = type;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(header[9..], (ushort)data.Length);
            stream.Write(header);
            stream.Write(data);
        }
        Packet(0x16, [5, 0, 2, 208, 32, 0, 0, 128, 0, 0, 1, 0, 0, 0, 0, 1, 224, 2, 188]);
        Packet(0x17, [1, 0, 1, 224, 2, 188, 1, 64, 0, 20]);
        Packet(0x14, [0, 0, 1, 235, 128, 128, 255]);
        var bitmap = new List<byte> { 0, 0, 0, 192, 0, 0, 124, 1, 64, 0, 20 };
        byte[] scanline = [0, 193, 64, 1, 0, 0];
        for (int y = 0; y < 20; y++) bitmap.AddRange(scanline);
        Packet(0x15, [.. bitmap]);
        Packet(0x80, []);
        Packet(0x16, [5, 0, 2, 208, 32, 0, 1, 0, 0, 0, 0], 450000);
        Packet(0x80, [], 450000);
    }

    private static int LastInk(TestFrame a, TestFrame b)
    {
        for (int y = a.Height - 1; y >= 0; y--)
        {
            int count = 0;
            for (int x = 0; x < a.Width; x++)
            {
                int i = y * a.Stride + 4 * x, j = y * b.Stride + 4 * x;
                if (Math.Abs(a.Pixels[i] - b.Pixels[j]) > 40 ||
                    Math.Abs(a.Pixels[i+1] - b.Pixels[j+1]) > 40 ||
                    Math.Abs(a.Pixels[i+2] - b.Pixels[j+2]) > 40)
                    if (++count >= 5) return y;
            }
        }
        return -1;
    }
}
