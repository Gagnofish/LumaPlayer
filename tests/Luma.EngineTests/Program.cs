using System.Diagnostics;
using System.Globalization;
using Luma.Core;

// Requires FFmpeg with libx265 and libmpv.so.2 (Linux) or libmpv-2.dll beside the executable
// (Windows). No network, graphics adapter, audio output or sample files needed.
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
        } while (elapsed.Elapsed < TimeSpan.FromSeconds(5));

        throw new TimeoutException($"{description} (loads={loaded} ends={ended}, {player.Position}/{player.Duration}, " +
            $"video={player.VideoCodec} {player.Width}x{player.Height}, audio={player.AudioCodec} aid={player.AudioTrackId}, " +
            $"transfer={player.VideoTransfer}, channels={player.AudioChannels}, rate={player.SampleRate}, " +
            $"sid={player.SubtitleTrackId}, pause={player.Paused}, EOF={player.Ended}, error={error})");
    }

    player.Load(video);
    Expect("decode MKV, UTF-8 path, FFV1 + FLAC", () =>
        loaded == 1 && player.Loaded && player.Duration > 5.9 && player.Position > 0 &&
        player.Width == 160 && player.Height == 90 && player.VideoCodec == "ffv1" && player.AudioCodec == "flac");
    Expect("embedded audio and subtitle metadata", () => player.Tracks.Count == 3 &&
        player.Tracks.Any(t => t.Language == "zho") && player.Tracks.Any(t => t.Title == "原声"));
    Expect("enumerate default audio output", () =>
        player.AudioDevice == "auto" && player.AudioDevices.Any(device => device.Name == "auto"));
    player.TogglePause();
    Expect("pause", () => player.Paused);
    player.Seek(2.5);
    Expect("absolute seek in a decimal-comma locale", () => Math.Abs(player.Position - 2.5) < 0.2);
    player.SetVolume(30);
    player.SetMuted(true);
    player.SetSpeed(1.5);
    Expect("speed, mute and volume", () => player.Muted && player.Volume == 30 && player.Speed == 1.5);
    player.SetAudioTrack(2);
    Expect("switch to AAC", () => player.AudioTrackId == 2 && player.AudioCodec == "aac");
    player.SetSubtitleTrack(1);
    player.SetSubtitleDelay(-0.25);
    Expect("select embedded subtitle and offset", () => player.SubtitleTrackId == 1 && player.SubtitleDelay == -0.25);
    player.SetSubtitleTrack(null);
    Expect("disable subtitles", () => player.SubtitleTrackId is null);
    player.AddSubtitle(subtitle);
    Expect("attach external SRT subtitle", () =>
        player.Tracks.Any(t => t.Type == "sub" && t.External && t.Id == player.SubtitleTrackId));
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
    await player.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS clean shutdown");
}
finally
{
    directory.Delete(recursive: true);
}

static void RunFfmpeg(params string[] arguments)
{
    var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, ArgumentList = { "-loglevel", "error", "-nostdin" } };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg unavailable.");
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException("FFmpeg failed to create test media.");
}
