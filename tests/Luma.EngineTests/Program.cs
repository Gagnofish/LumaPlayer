using System.Diagnostics;
using System.Globalization;
using Luma.Core;

// Requires FFmpeg with libx265 and libmpv.so.2 (Linux) or libmpv-2.dll beside the executable
// (Windows). No network, graphics adapter, audio output or sample files needed.
var sample = FindSample();
if (args.Contains("--require-sample") && !File.Exists(sample))
    throw new FileNotFoundException("Generate the sample with python tools/make-sample.py before testing.", sample);
if (OperatingSystem.IsWindows() && !File.Exists(Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll")))
    throw new FileNotFoundException("Run tools/Get-Mpv.ps1 and rebuild the tests to stage libmpv-2.dll.");

var directory = Directory.CreateTempSubdirectory("Luma-tests-");
try
{
    var video = Path.Combine(directory.FullName, "测试 视频 #1 [HD].mkv");
    var subtitle = Path.Combine(directory.FullName, "外挂 字幕.srt");
    var styledSubtitle = Path.Combine(directory.FullName, "样式 字幕.ass");
    var audio = Path.Combine(directory.FullName, "纯音频.flac");
    var hdr = Path.Combine(directory.FullName, "PQ.mkv");
    var missing = Path.Combine(directory.FullName, "不存在.mkv");
    File.WriteAllText(subtitle, "1\n00:00:00,000 --> 00:00:05,000\nLuma 字幕测试\n");
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=6",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=6", "-i", subtitle,
        "-map", "0:v", "-map", "1:a", "-map", "1:a", "-map", "2:s",
        "-c:v", "ffv1", "-c:a:0", "flac", "-c:a:1", "aac", "-c:s", "srt",
        "-disposition:a:0", "default", "-disposition:a:1", "0",
        "-metadata:s:a:0", "language=zho", "-metadata:s:a:1", "title=原声", video);
    RunFfmpeg("-i", video, "-map", "0:a:0", "-c", "copy", audio);
    RunFfmpeg("-i", subtitle, "-c:s", "ass", styledSubtitle);
    RunFfmpeg("-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=2,format=yuv420p10le",
        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=5.1:d=2", "-c:v", "libx265", "-preset", "ultrafast",
        "-x265-params", "log-level=error:pools=none:frame-threads=1:wpp=0:transfer=smpte2084:colorprim=bt2020:colormatrix=bt2020nc",
        "-c:a", "eac3", "-b:a", "384k", hdr);

    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
    await using var player = new MpvPlayer(0, headless: true);
    int loaded = 0, ended = 0;
    string? error = null;
    player.Error += message => error = message;
    player.FileLoaded += () => loaded++;
    player.PlaybackEnded += () => ended++;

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
            $"sid={player.SubtitleTrackId}, pause={player.Paused}, EOF={player.Ended}, error={error}, " +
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
    Expect("all equalizer presets fit the nine available bands", () =>
        PlaybackPresets.Equalizer[0].Gains.All(g => g == 0) &&
        PlaybackPresets.Equalizer.All(item => item.Gains.Length == MpvPlayer.EqualizerBands.Count &&
            item.Gains.All(g => g >= -12 && g <= 12)));
    Expect("enumerate default audio output", () =>
        player.AudioDevice == "auto" && player.AudioDevices.Any(device => device.Name == "auto"));
    player.TogglePause();
    Expect("pause", () => player.Paused);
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
    foreach (int style in new[] { 1, 2, 3, 4, 0 }) player.SetSubtitleStyle(style);
    player.SetSubtitleDelay(-0.25);
    Expect("select embedded subtitle and offset", () => player.SubtitleTrackId == embedded.Id && player.SubtitleDelay == -0.25);
    player.SetSubtitleTrack(null);
    Expect("disable subtitles", () => player.SubtitleTrackId is null);
    player.AddSubtitle(subtitle);
    Expect("attach external SRT subtitle", () =>
        player.Tracks.Any(t => t.Type == "sub" && t.Codec is "subrip" or "srt" && t.External && t.Id == player.SubtitleTrackId));
    player.AddSubtitle(styledSubtitle);
    Expect("select external ASS subtitle", () =>
        player.Tracks.Any(t => t.Codec == "ass" && t.External && t.Id == player.SubtitleTrackId));
    player.AddSubtitle(missing);
    Expect("recoverable subtitle error", () => error?.Contains("字幕") == true && player.Loaded, expectError: true);
    error = null;

    player.Seek(5.5);
    player.SetPaused(false);
    Expect("end of file", () => ended == 1 && player.Ended && player.Paused);
    player.TogglePause();
    Expect("replay", () => !player.Ended && !player.Paused && player.Position is > 0 and < 2);
    player.Load(video);
    Expect("reload with identical metadata", () => loaded == 2 && player.Tracks.Count == 3 &&
        player.Duration > 5.9 && player.Width == 160 && player.SubtitleDelay == 0);

    player.Load(missing);
    player.Load(video);
    player.Load(audio);
    Expect("rapid replacement and audio-only FLAC", () => loaded == 3 && player.Position > 0 &&
        player.VideoCodec == "" && player.Width == 0 && player.AudioCodec == "flac" && player.Tracks.Count == 1);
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
        player.Seek(12);
        Expect("Luma-test.mkv: seek to midpoint and select English subtitles", () =>
            player.SubtitleTrackId == english.Id && player.Paused && Math.Abs(player.Position - 12) < 0.1);
        player.SetPaused(false);
        Expect("Luma-test.mkv: resume with new tracks", () =>
            !player.Paused && !player.Ended && player.Position > 12.1 &&
            player.SubtitleTrackId == english.Id && player.AudioTrackId == surround.Id);
    }
    else Console.WriteLine("SKIP optional artifacts/Luma-test.mkv (not generated)");
    await player.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
    Console.WriteLine("PASS clean shutdown");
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
