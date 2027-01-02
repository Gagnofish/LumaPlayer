using System.Diagnostics;
using System.Globalization;
using Luma.Core;

// Requires FFmpeg with libx264 and libx265, and libmpv.so.2 (Linux) or libmpv-2.dll beside the executable
// (Windows). No network, graphics adapter, audio output or sample files needed.
var sample = FindSample();
if (args is ["--soak-minutes", var length] && int.TryParse(length, out var minutes) && minutes > 0)
{
    await PlaybackSoak.Run(sample, TimeSpan.FromMinutes(minutes));
    return;
}
if (args.Contains("--require-sample") && !File.Exists(sample))
    throw new FileNotFoundException("Generate the sample with python tools/make-sample.py before testing.", sample);
if (OperatingSystem.IsWindows() && !File.Exists(Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll")))
    throw new FileNotFoundException("Run tools/Get-Mpv.ps1 and rebuild the tests to stage libmpv-2.dll.");

var directory = Directory.CreateTempSubdirectory("Luma-tests-");
try
{
    var video = Path.Combine(directory.FullName, "测试 视频 #1 [HD].mkv");
    var metadata = Path.Combine(directory.FullName, "chapters.ffmeta");
    File.WriteAllText(metadata, """
        ;FFMETADATA1
        [CHAPTER]
        TIMEBASE=1/1000
        START=0
        END=3000
        title=第一段
        [CHAPTER]
        TIMEBASE=1/1000
        START=3000
        END=6000
        title=Second
        """);
    var subtitle = Path.Combine(directory.FullName, "外挂 字幕.srt");
    var styledSubtitle = Path.Combine(directory.FullName, "样式 字幕.ass");
    var audio = Path.Combine(directory.FullName, "纯音频.flac");
    var hdr = Path.Combine(directory.FullName, "PQ.mkv");
    var missing = Path.Combine(directory.FullName, "不存在.mkv");
    File.WriteAllText(subtitle, "1\n00:00:00,000 --> 00:00:05,000\nLuma 字幕测试\n");
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=6",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=6", "-i", subtitle,
        "-f", "ffmetadata", "-i", metadata, "-map_chapters", "3", "-map", "0:v", "-map", "1:a", "-map", "1:a", "-map", "2:s",
        "-c:v", "ffv1", "-c:a:0", "flac", "-c:a:1", "aac", "-c:s", "srt",
        "-disposition:a:0", "default", "-disposition:a:1", "0", "-disposition:s:0", "default+forced",
        "-metadata:s:a:0", "language=zho", "-metadata:s:a:1", "title=原声", video);
    RunFfmpeg("-i", video, "-map", "0:a:0", "-c", "copy", audio);
    RunFfmpeg("-i", subtitle, "-c:s", "ass", styledSubtitle);
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=2,format=yuv420p10le",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=5.1:d=2", "-c:v", "libx265", "-preset", "ultrafast",
        "-x265-params", "log-level=error:pools=none:frame-threads=1:wpp=0:transfer=smpte2084:colorprim=bt2020:colormatrix=bt2020nc",
        "-c:a", "eac3", "-b:a", "384k", hdr);

    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
    await using var player = new MpvPlayer(0, headless: true);
    int loaded = 0, ended = 0;
    string? error = null;
    player.Error += message => error = message;
    player.FileLoaded += () => loaded++;
    player.PlaybackEnded += () => ended++;

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS {description}");
    }

    void Expect(string description, Func<bool> condition, bool expectError = false)
    {
        var elapsed = Stopwatch.StartNew();
        do
        {
            player.Poll();
            if (!expectError && error is not null)
                throw new InvalidOperationException($"{description}: {error}");
            if (condition())
            {
                Console.WriteLine($"PASS {description}");
                return;
            }
            Thread.Sleep(10);
        } while (elapsed.Elapsed < TimeSpan.FromSeconds(15));

        throw new TimeoutException($"{description} (loads={loaded} ends={ended}, {player.Position}/{player.Duration}, " +
            $"video={player.VideoCodec} {player.Width}x{player.Height}, audio={player.AudioCodec} aid={player.AudioTrackId}, " +
            $"transfer={player.VideoTransfer}, channels={player.AudioChannels}, rate={player.SampleRate}, " +
            $"sid={player.SubtitleTrackId}, visible={player.ShowingSubtitles}, sub-pos={player.SubtitlePosition}, " +
            $"pause={player.Paused}, EOF={player.Ended}, exactSeek={player.ExactSeekPending}, error={error}, " +
            $"tracks=[{string.Join(", ", player.Tracks)}])");
    }

    Expect("accept HTTP(S) media only without embedded credentials", () =>
        MpvPlayer.IsWebMedia("https://example.org/test%20file.mp4?loc=1") &&
        MpvPlayer.IsWebMedia("http://localhost/test.mp4") &&
        !MpvPlayer.IsWebMedia("https://user:password@example.org/test.mp4") &&
        !MpvPlayer.IsWebMedia("file:///tmp/video.mkv") && !MpvPlayer.IsWebMedia(video));
    player.Load(video);
    Expect("decode MKV, UTF-8 path, FFV1 + FLAC", () =>
        loaded == 1 && player.Loaded && player.Duration > 5.9 && player.Position > 0 &&
        player.Width == 160 && player.Height == 90 && player.VideoCodec == "ffv1" && player.AudioCodec == "flac");
    Check(player.Volume == 80 && !player.Muted, "start playback at 80 percent volume");
    Expect("embedded audio and subtitle metadata", () => player.Tracks.Count == 3 &&
        player.Tracks.Any(t => t.Type == "audio" && t.Codec == "flac" && Language(t) == "zh") &&
        player.Tracks.Any(t => t.Type == "audio" && t.Codec == "aac" && t.Title == "原声") &&
        player.Tracks.Any(t => t.Type == "sub" && !t.External));
    var same = new MediaTrack(2, "sub", "简体中文", "zh-CN", "subrip", true);
    var other = same with { Id = 3, External = false };
    Expect("track language and tooltip", () =>
        TrackDisplay.Name(same, [same]) == "简体中文" &&
        TrackDisplay.Name(same with { Title = "", Language = "chi" }, []) == "中文" &&
        TrackDisplay.Name(same with { Title = "", Language = "und" }, []) == "轨道 2" &&
        TrackDisplay.Details(same).Contains("SUBRIP") && TrackDisplay.Details(same).Contains("外挂"));
    Expect("same-name tracks disambiguated only within their group", () =>
        TrackDisplay.Name(same, [same, other]) != TrackDisplay.Name(other, [same, other]) &&
        TrackDisplay.Name(same, [same, other with { Type = "audio" }]) == "简体中文");
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
    Expect("English track names and original media titles", () =>
        TrackDisplay.Name(same, [same]) == "简体中文" &&
        TrackDisplay.Name(same with { Title = "", Language = "eng" }, []) == "English" &&
        TrackDisplay.Name(same with { Title = "", Language = "chi" }, []) == "Chinese" &&
        TrackDisplay.Name(same with { Title = "", Language = "und" }, []) == "Track 2" &&
        TrackDisplay.Details(same).Contains("External"));
    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
    Expect("all equalizer presets fit the nine available bands", () =>
        PlaybackPresets.Equalizer[0].Gains.All(g => g == 0) &&
        PlaybackPresets.Equalizer.All(item => item.Gains.Length == MpvPlayer.EqualizerBands.Count &&
            item.Gains.All(g => g >= -12 && g <= 12)));
    Expect("enumerate default audio output", () =>
        player.AudioDevice == "auto" && player.AudioDevices.Any(device => device.Name == "auto"));
    player.TogglePause();
    Expect("pause", () => player.Paused);
    Expect("embedded chapters, titles and timestamps", () => player.Chapters.Count == 2 &&
        player.Chapters[0].Title == "第一段" && player.Chapters[1].Title == "Second" &&
        Math.Abs(player.Chapters[1].Start - 3) < .01 && player.Chapter == 0);
    var second = player.Chapters[1];
    Expect("local video supports seeking", () => player.CanSeek && player.CanPreviewSeek);
    player.PreviewSeek(1.2);
    Check(!player.CanPreviewSeek && !player.ExactSeekPending, "only one keyframe preview can be in flight");
    player.PreviewSeek(3.6);
    Expect("keyframe preview stays paused and reopens after decoding", () =>
        player.CanPreviewSeek && player.Paused && Math.Abs(player.Position - 1.2) < .16);
    player.GoToChapter(second);
    Expect("mpv chapter seek preserves pause", () => player.Paused && player.Chapter == 1 &&
        Math.Abs(player.Position - 3) < .2);
    player.SetAudioDelay(.15);
    Expect("delay audio 150 ms", () => Math.Abs(player.AudioDelay - .15) < .001);
    player.SetAudioDelay(-.05);
    Expect("advance audio 50 ms", () => Math.Abs(player.AudioDelay + .05) < .001);
    var audioPanel = new MpvPlayer.Timing(player, true);
    audioPanel.Adjust(1);
    audioPanel.Adjust(1);
    audioPanel.Adjust(1);
    Expect("rapid audio taps accumulate before next poll", () =>
        player.CanAdjustAudio && Math.Abs(player.AudioDelay - .1) < .001 && audioPanel.Readout == "+0,10 秒");
    audioPanel.Adjust(0);
    Expect("audio reset", () => player.AudioDelay == 0);
    audioPanel.Adjust(-1);
    player.Seek(2.5);
    Expect("absolute seek in a decimal-comma locale", () => Math.Abs(player.Position - 2.5) < 0.2);
    player.SetEqualizer([2, 3, -4, 0, 1, 5, 2, 1, -1]);
    player.SetZoomToFill(true);
    player.SetVideo(90, 1.25, -1, 15, 2);
    player.SetVolume(31);
    Expect("apply equalizer and video adjustments before volume change", () => player.Volume == 31);
    player.SetEqualizer(new int[9]);
    player.SetZoomToFill(false);
    player.SetVideo(0, 1, 0, 0, 0);
    Expect("speaker glyphs at volume boundaries", () =>
        VolumeDisplay.Glyph(0, false) == "\uE992" &&
        VolumeDisplay.Glyph(1, false) == VolumeDisplay.Glyph(33, false) &&
        VolumeDisplay.Glyph(33, false) != VolumeDisplay.Glyph(34, false) &&
        VolumeDisplay.Glyph(34, false) == VolumeDisplay.Glyph(66, false) &&
        VolumeDisplay.Glyph(66, false) != VolumeDisplay.Glyph(67, false) &&
        VolumeDisplay.Glyph(67, false) == VolumeDisplay.Glyph(100, false));
    Expect("mute takes priority over volume", () =>
        Enumerable.Range(0, 101).All(volume => VolumeDisplay.Glyph(volume, true) == "\uE74F"));
    player.SetVolume(0);
    Expect("zero volume does not imply mpv mute", () => player.Volume == 0 && !player.Muted);
    player.SetVolume(30);
    player.SetMuted(true);
    player.SetSpeed(.25);
    Expect("quarter speed", () => player.Speed == .25);
    player.SetSpeed(1.5);
    Expect("speed, mute and volume", () => player.Muted && player.Volume == 30 && player.Speed == 1.5);
    player.SetMuted(false);
    Expect("unmute restores the slider value", () => !player.Muted && player.Volume == 30);
    var aac = player.Tracks.Single(t => t.Type == "audio" && t.Codec == "aac");
    player.SetAudioTrack(aac.Id);
    Expect("switch to AAC", () => player.AudioTrackId == aac.Id && player.AudioCodec == "aac");
    var embedded = player.Tracks.Single(t => t.Type == "sub");
    player.SetSubtitleTrack(embedded.Id);
    var subtitlePanel = new MpvPlayer.Timing(player, false);
    subtitlePanel.Adjust(-1);
    subtitlePanel.Adjust(-1);
    Expect("subtitle sync is independent", () => Math.Abs(player.SubtitleDelay + .2) < .001 &&
        Math.Abs(player.AudioDelay + .05) < .001 && subtitlePanel.Readout == "-0,2 秒");
    subtitlePanel.Adjust(0);
    foreach (int style in new[] { 1, 2, 3, 4, 0 }) player.SetSubtitleStyle(style);
    player.SetSubtitleDelay(-0.25);
    Expect("select embedded subtitle and offset", () => player.SubtitleTrackId == embedded.Id && player.SubtitleDelay == -0.25);
    Expect("use lower black bars before moving ASS captions", () =>
        new SubtitleViewport(1400, 200, 200).Position(.12, true, 0) == 100);
    Expect("compensate for cropped image subtitles", () =>
        new SubtitleViewport(1000, -100, -100).Position(.12, true, 0) == 80.7);
    Expect("manual shift remains relative to the visible frame at 4x zoom", () =>
        new SubtitleViewport(1000, -1500, -1500).Position(.12, true, 30) == 51.7);
    foreach (var viewport in new[] { default, new SubtitleViewport(720, 0, 0),
        new SubtitleViewport(1080, -100, -100), new SubtitleViewport(1397, 192, 193) })
    {
        double previous = 100;
        for (int i = 0; i <= 1000; i++)
        {
            double pos = viewport.Position(i / 1000d, true, 5);
            if (pos < 0 || pos > previous || pos > 95) throw new Exception($"Unexpected placement {pos} at {i}");
            previous = pos;
        }
    }
    Console.WriteLine("PASS subtitle motion bounds for missing, cropped and letterboxed geometry");
    player.SetSubtitleViewport(1397, 1227);
    Expect("subtitle position follows visible bottom", () => Math.Abs(player.SubtitlePosition - 87.8) < .06);
    subtitlePanel.Lift(8);
    Expect("manual lift added without changing delay", () => Math.Abs(player.SubtitlePosition - 79.8) < .06 &&
        player.SubtitleDelay == -.25);
    bool PreservedSubtitle() => player.SubtitleTrackId == embedded.Id && player.SubtitleDelay == -.25 &&
        player.SubtitleLift == 8 && Math.Abs(player.SubtitlePosition - 79.8) < .06;
    Check(player.ShowingSubtitles && player.ToggleSubtitles(), "hide the selected subtitle");
    Expect("hidden captions retain track, offset and lift", () => !player.ShowingSubtitles && PreservedSubtitle());
    Check(player.ToggleSubtitles() && player.ToggleSubtitles(), "accept two visibility changes before a poll");
    // Wait for a later command so the initial hidden state cannot pass this check.
    player.SetVolume(32);
    Expect("two quick taps leave captions hidden", () =>
        player.Volume == 32 && !player.ShowingSubtitles && PreservedSubtitle());
    player.ToggleSubtitles();
    Expect("restore captions without resetting adjustments", () => player.ShowingSubtitles && PreservedSubtitle());
    player.SetSubtitleViewport(1397, 1397);
    Expect("idle restores manual position", () => player.SubtitlePosition == 92);
    player.SetSubtitleLift(0);
    Expect("reset manual lift", () => player.SubtitlePosition == 100);
    player.SetSubtitleTrack(null);
    Expect("disable subtitles", () => player.SubtitleTrackId is null);
    player.SetSubtitleViewport(1000, 800);
    player.AddSubtitle(subtitle);
    Expect("attach external SRT subtitle", () =>
        player.Tracks.Any(t => t.Type == "sub" && t.Codec is "subrip" or "srt" && t.External && t.Id == player.SubtitleTrackId));
    Expect("SRT attached over visible toolbar", () => Math.Abs(player.SubtitlePosition - 80) < .06);
    player.ToggleSubtitles();
    Expect("hide external SRT", () => !player.ShowingSubtitles && player.SubtitleTrackId.HasValue);
    player.AddSubtitle(styledSubtitle);
    Expect("adding external ASS restores visibility", () => player.ShowingSubtitles &&
        player.Tracks.Any(t => t.Codec == "ass" && t.External && t.Id == player.SubtitleTrackId));
    Expect("ASS placement leaves room for outlines", () => Math.Abs(player.SubtitlePosition - 78.8) < .06);
    var external = player.SubtitleTrackId;
    player.SetSubtitleTrack(null);
    Expect("select Off after switching tracks", () => player.SubtitleTrackId is null && !player.ShowingSubtitles);
    player.ToggleSubtitles();
    Expect("restore the last external track after Off", () =>
        player.ShowingSubtitles && player.SubtitleTrackId == external);
    player.SetSubtitleLift(15);
    player.AddSubtitle(missing);
    Expect("recoverable subtitle error", () => error?.Contains("字幕") == true && player.Loaded, expectError: true);
    error = null;

    player.Seek(5.5);
    player.SetPaused(false);
    Expect("end of file", () => ended == 1 && player.Ended && player.Paused);
    player.TogglePause();
    Expect("replay", () => !player.Ended && !player.Paused && player.Position is > 0 and < 2);
    player.Seek(5.8);
    Expect("end before explicit seek", () => player.Ended && player.Paused);
    player.Seek(2.5);
    player.TogglePause();
    Expect("play does not overwrite a pending seek at EOF", () =>
        !player.Ended && !player.Paused && player.Position is >= 2.4 and < 3.5);
    player.Seek(5.8);
    Expect("end before chapter", () => player.Ended && player.Paused);
    player.GoToChapter(second);
    player.SetPaused(false);
    Expect("play respects a chapter chosen at EOF", () =>
        !player.Ended && !player.Paused && player.Chapter == 1 && player.Position is >= 2.9 and < 4);
    player.SetPaused(true);
    player.Seek(5.7);
    Expect("pause near end for a pending slider release", () => player.Paused && player.Position >= 5.6);
    int endsBeforeDrag = ended;
    player.SetPaused(false);
    // Simulate an occupied UI thread. mpv has reached EOF, but the user
    // has released the slider at an earlier position before the next Poll.
    Thread.Sleep(500);
    player.Seek(2);
    Expect("queued EOF cannot advance after the user seeks back", () =>
        !player.Ended && !player.Paused && ended == endsBeforeDrag && player.Position is >= 2 and < 3);
    var oldTrack = player.ForCurrentFile(() => player.SetAudioTrack(2));
    player.ToggleSubtitles();
    Expect("hide subtitles before replacing media", () => !player.ShowingSubtitles && player.SubtitleTrackId == external);
    player.Load(video);
    Check(!player.CanSeek && !player.CanPreviewSeek && !player.ExactSeekPending &&
        !player.ShowingSubtitles && !player.ToggleSubtitles(), "seek and subtitle state reset before the next item loads");
    Expect("reload with identical metadata", () => loaded == 2 && player.Tracks.Count == 3 &&
        player.Duration > 5.9 && player.Width == 160 && player.SubtitleDelay == 0 && player.Chapter == 0);
    Check(player.Volume == 32, "loading another item preserves the chosen volume");
    Expect("fresh file shows its own forced subtitle", () => player.Position > 0 &&
        player.ShowingSubtitles && player.SubtitleTrackId == embedded.Id);
    player.GoToChapter(second);
    oldTrack();
    audioPanel.Adjust(1);
    subtitlePanel.Adjust(1);
    subtitlePanel.Lift(8);
    player.SetVolume(72);
    Expect("old track and chapter actions ignored and per-file offsets cleared", () =>
        player.Volume == 72 && player.Chapter == 0 && player.Position < 2 && player.AudioTrackId == 1 &&
        player.SubtitleLift == 0 && player.AudioDelay == 0 && player.SubtitleDelay == 0);

    player.Load(missing);
    player.Load(video);
    player.Load(audio);
    Expect("rapid replacement and audio-only FLAC", () => loaded == 3 && player.PlaybackReady && player.AudioOnly && player.Position > 0 &&
        player.VideoCodec == "" && player.Width == 0 && player.AudioCodec == "flac" && player.Tracks.Count == 1);
    Expect("no stale chapter or sync menu on audio-only file", () =>
        player.Chapters.Count == 0 && !player.CanAdjustAudio);
    Check(!player.CanPreviewSeek && !player.ShowingSubtitles && !player.ToggleSubtitles(),
        "no preview or stale subtitle shortcut on music without subtitles");
    player.Stop();
    Expect("stop", () => !player.Loaded && !player.Ended && player.Tracks.Count == 0);
    player.Load(missing);
    Expect("unreadable media error", () => !player.Loaded && error is not null, expectError: true);
    error = null;
    player.Load(video);
    Expect("recovery after error", () => loaded == 4 && player.Loaded && player.Position > 0);
    player.Load(hdr);
    Expect("decode HEVC Main 10 and detect PQ source transfer", () =>
        loaded == 5 && player.Position > 0 && player.VideoCodec == "hevc" && player.IsHdr && player.VideoTransfer == "pq");
    Expect("decode 5.1 E-AC-3", () =>
        player.AudioCodec == "eac3" && player.SampleRate == 48000 && player.AudioChannels.Contains("5.1"));
    if (File.Exists(sample))
    {
        player.SetSpeed(1);
        player.SetMuted(false);
        player.Load(sample);
        Expect("Luma-test.mkv: play 24s H.264 720p with stereo FLAC", () =>
            loaded == 6 && player.Loaded && player.Position > 0.1 && Math.Abs(player.Duration - 24) < 0.2 &&
            player.VideoCodec == "h264" && player.Width == 1280 && player.Height == 720 && !player.IsHdr &&
            player.AudioCodec == "flac" && player.AudioChannels == "stereo" && player.SampleRate == 48000);
        var surround = player.Tracks.Single(t => t.Type == "audio" && t.Codec == "ac3");
        var chinese = player.Tracks.Single(t => t.Type == "sub" && Language(t) == "zh");
        var english = player.Tracks.Single(t => t.Type == "sub" && Language(t) == "en");
        player.SetAudioTrack(surround.Id);
        player.SetSubtitleTrack(chinese.Id);
        Expect("Luma-test.mkv: decode AC-3 5.1 with Chinese subtitles selected", () =>
            player.AudioTrackId == surround.Id && player.AudioCodec == "ac3" && player.SampleRate == 48000 &&
            player.AudioChannels.Contains("5.1") && player.SubtitleTrackId == chinese.Id);
        player.SetPaused(true);
        player.SetSubtitleTrack(english.Id);
        Expect("Luma-test.mkv: six chapter labels", () => player.Chapters.Count == 6 &&
            player.Chapters[1].Title == "Center and LFE" && player.Chapters[3].Start == 12);
        player.GoToChapter(player.Chapters[3]);
        Expect("Luma-test.mkv: skip to fourth chapter and select English subtitles", () =>
            player.SubtitleTrackId == english.Id && player.Paused && player.Chapter == 3 &&
            Math.Abs(player.Position - 12) < 0.1);
        player.SetPaused(false);
        Expect("Luma-test.mkv: resume with new tracks", () =>
            !player.Paused && !player.Ended && player.Position > 12.1 &&
            player.SubtitleTrackId == english.Id && player.AudioTrackId == surround.Id);
        // The clip has a keyframe every two seconds. A premature time-pos
        // update alone cannot prove which frame was actually decoded.
        player.SetPaused(true);
        player.SetSubtitleTrack(chinese.Id);
        Expect("prepare a keyframe seek with surround audio", () =>
            player.Paused && player.AudioTrackId == surround.Id && player.SubtitleTrackId == chinese.Id);
        player.PreviewSeek(8);
        player.Seek(4);
        Check(player.ExactSeekPending && !player.CanPreviewSeek, "slider release supersedes the outstanding preview");
        player.PreviewSeek(10);
        Expect("exact seek wins over later previews", () =>
            player.CanPreviewSeek && !player.ExactSeekPending && Math.Abs(player.Position - 4) < .02);
        player.StepFrame(false);
        Check(!player.CanPreviewSeek, "frame stepping blocks preview requests");
        Expect("the decoded frame after 4 seconds is in the correct GOP", () =>
            player.Paused && Math.Abs(player.Position - 4 - 1d / 24) < .02);
        player.StepFrame(true);
        Expect("step back to the requested keyframe", () => player.Paused && Math.Abs(player.Position - 4) < .02);
    }
    else Console.WriteLine("SKIP optional artifacts/Luma-test.mkv (not generated)");
    var picture = Path.Combine(directory.FullName, "Picture 01 图片.png");
    RunFfmpeg("-f", "lavfi", "-i", "color=red:size=160x90", "-frames:v", "1", "-threads", "1", picture);
    player.Load(picture);
    Expect("open a still picture through libmpv", () =>
        player.PlaybackReady && !player.AudioOnly && player.Width == 160 && player.VideoCodec == "png" && player.IsStillImage);
    Check(!player.CanPreviewSeek && !player.ToggleSubtitles(), "no preview or subtitle shortcut on a still picture");
    player.Load(video);
    Expect("normal playback resumes after a still picture", () =>
        player.Loaded && !player.IsStillImage && player.VideoCodec == "ffv1" && player.Position > 0);
    player.Load(video, 3.5);
    Check(!player.PlaybackReady && !player.AudioOnly, "opening video clears the previous presentation");
    Expect("first playback starts at the saved time without a second seek", () =>
        player.PlaybackReady && !player.AudioOnly && player.Position is >= 3.45 and < 4.5 && !player.ExactSeekPending);
    foreach (var start in new[] { 0d, 3.5 })
    {
        player.Load(video, start, holdFirstFrame: true);
        Expect("decode the launch frame while paused", () => player.PlaybackReady && player.Paused &&
            player.Width == 160 && Math.Abs(player.Position - start) < .05);
        Thread.Sleep(250);
        player.Poll();
        Check(Math.Abs(player.Position - start) < .05 && player.Paused && !player.DisplayPaused,
            "opening animation does not consume the clip or present a manual pause");
        player.ReleaseFirstFrame();
        Expect("continue from the held frame", () => !player.Paused && player.Position > start + .1);
    }
    player.Load(video, 0, holdFirstFrame: true);
    Expect("prepare another first frame", () => player.PlaybackReady && player.Paused);
    player.TogglePause();
    player.ReleaseFirstFrame();
    Thread.Sleep(200);
    player.Poll();
    Check(player.DisplayPaused && player.Position < .05, "presentation respects an explicit pause");
    player.Load(video, 0, holdFirstFrame: true);
    player.Load(video);
    Expect("a file-local start does not affect the next load", () =>
        player.PlaybackReady && !player.Paused && !player.WaitingForPresentation &&
        player.VideoCodec == "ffv1" && player.Position is > 0 and < 1.5);
    FrameNavigationTests.Run(player, video, audio, picture, (title, check) => Expect(title, check));

    var variable = Path.Combine(directory.FullName, "variable-frame-rate.mkv");
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=240x144:rate=25:duration=7",
        "-vf", "select='eq(mod(n,6),0)+eq(mod(n,6),1)+eq(mod(n,6),3)'", "-fps_mode", "vfr",
        "-c:v", "libx264", "-preset", "veryfast", "-g", "25", variable);
    FrameNavigationTests.VariableRate(player, variable, (title, check) => Expect(title, check));

    // The first picture is one second into the audio timeline. Backward
    // clamps there, so a second step must not require time-pos to change.
    var offset = Path.Combine(directory.FullName, "video-offset.mkv");
    RunFfmpeg("-itsoffset", "1", "-f", "lavfi", "-i", "testsrc2=size=256x144:rate=24:duration=4",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=5", "-fps_mode", "vfr",
        "-c:v", "libx264", "-preset", "veryfast", "-g", "24", "-c:a", "flac", offset);
    player.Load(offset);
    Expect("video with delayed first picture", () => player.CanStepFrame && player.Position > .05);
    player.SetPaused(true);
    player.Seek(0);
    var offsetSeek = Stopwatch.StartNew();
    Expect("seek to nonzero first picture", () => player.Paused && offsetSeek.ElapsedMilliseconds >= 350 &&
        Math.Abs(player.Position - 1) < .01);
    player.StepFrame(true);
    player.StepFrame(false);
    Expect("a clamped backstep does not swallow the next step", () =>
        player.Paused && !player.FrameStepsPending && Math.Abs(player.Position - 1 - 1d / 24) < .01);

    // Transport streams can initially report the requested time, then
    // land on the next keyframe after decoding. Check the settled picture.
    var transport = Path.Combine(directory.FullName, "transport.ts");
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=24:duration=6",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=6",
        "-c:v", "mpeg2video", "-g", "24", "-c:a", "mp2", transport);
    player.Load(transport);
    Expect("seekable MPEG transport stream", () => player.CanStepFrame && player.Position > 0);
    player.SetPaused(true);
    player.Seek(2.5);
    var transportSeek = Stopwatch.StartNew();
    Expect("MPEG-TS precise seek between keyframes", () => player.Paused &&
        transportSeek.ElapsedMilliseconds >= 300 && Math.Abs(player.Position - 2.5) < .08);

    var slow = Path.Combine(directory.FullName, "slow.mkv");
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=1/2:duration=10",
        "-c:v", "ffv1", slow);
    player.Load(slow);
    Expect("low frame rate video", () => player.CanStepFrame && player.Duration >= 9.9);
    player.SetPaused(true);
    player.Seek(8);
    Expect("pause on the last low-rate frame", () => player.Paused && Math.Abs(player.Position - 8) < .05);
    int beforeStep = ended;
    player.StepFrame(false);
    var settle = Stopwatch.StartNew();
    Expect("stepping at the last frame does not advance the queue", () =>
        settle.ElapsedMilliseconds >= 400 && player.Paused && ended == beforeStep && player.Position >= 7.95);
    await player.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
    Console.WriteLine("PASS clean shutdown");
    await SegmentRepeatTests.Run(video, audio, picture);
}
finally
{
    directory.Delete(recursive: true);
}

// Matroska can report ISO 639-2 or BCP 47 depending on the muxer/demuxer.
static string Language(MediaTrack track) => track.Language.Split('-')[0].ToLowerInvariant() switch
{
    "zh" or "chi" or "zho" => "zh",
    "en" or "eng" => "en",
    _ => ""
};

static string FindSample()
{
    // dotnet run can use the project directory as its working directory.
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root != null && !File.Exists(Path.Combine(root.FullName, "LumaPlayer.slnx")))
        root = root.Parent;
    return Path.Combine(root?.FullName ?? Environment.CurrentDirectory, "artifacts", "Luma-test.mkv");
}

static void RunFfmpeg(params string[] arguments)
{
    var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, ArgumentList = { "-loglevel", "error", "-nostdin" } };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg unavailable.");
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException("FFmpeg failed to create test media.");
}
