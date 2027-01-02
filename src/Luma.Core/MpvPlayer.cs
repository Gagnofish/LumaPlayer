using static Luma.Core.UiText;
using System.Globalization;
using static Luma.Core.MpvNative;

namespace Luma.Core;

public sealed record MediaTrack(int Id, string Type, string Title, string Language, string Codec, bool External);
public sealed record AudioOutput(string Name, string Description);

/// <summary>
/// Use from one UI thread. Once the player is initialized, no synchronous
/// player queries are allowed on the HWND thread. The video thread may be
/// waiting for that very thread to process window creation or resize messages.
/// </summary>
public sealed partial class MpvPlayer : IDisposable, IAsyncDisposable
{
    private nint _handle;
    public bool IsDisposed => _handle == 0;
    private Task? _shutdown;
    private ulong _generation;
    internal ulong FileGeneration => _generation;
    private bool _loadAccepted;
    private bool _started;
    private bool _seekable, _leavingEnd, _pendingEnd, _transportStream;
    private double? _seekTarget;
    private bool HasVideoFrames { get; set; }
    private double FrameDuration { get; set; }
    private enum Request : byte { Load, Stop, Control, Seek, Subtitle, AudioTrack, SubtitleTrack, Device, TestFrame, Segment, Preview, FrameForward }

    public bool Loaded { get; private set; }
    public bool PlaybackReady { get; private set; }
    public bool AudioOnly => AudioTrackId.HasValue && !HasVideoFrames && !IsStillImage && Width == 0 && Height == 0;
    public bool Paused { get; private set; }
    public bool Ended { get; private set; }
    public bool Muted { get; private set; }
    public double Position { get; private set; }
    public double Duration { get; private set; }
    public bool CanSeek => Loaded && !IsDisposed && !IsStillImage && _seekable && Duration > 0 && double.IsFinite(Duration);
    internal bool CanPreviewSeek => CanStepFrame && !Ended && !_frameSeekPending && !FrameStepsPending;
    internal bool ExactSeekPending => _seekTarget.HasValue;
    internal const int DefaultVolume = 80;
    public double Volume { get; private set; } = DefaultVolume;
    public double Speed { get; private set; } = 1;
    public double SubtitleDelay { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string VideoCodec { get; private set; } = "";
    public string AudioCodec { get; private set; } = "";
    public string VideoTransfer { get; private set; } = "";
    // Source metadata only. HDR output also depends on the Windows display mode and GPU.
    public bool IsStillImage { get; private set; }
    public bool IsHdr => VideoTransfer is "pq" or "hlg";
    public string AudioChannels { get; private set; } = "";
    public int SampleRate { get; private set; }
    public string HardwareDecoder { get; private set; } = "";
    public string AudioDevice { get; private set; } = "auto";
    public int? AudioTrackId { get; private set; }
    public int? SubtitleTrackId { get; private set; }
    private int? _lastSubtitleTrack;
    private bool _subtitleVisible = true;
    public bool ShowingSubtitles => SubtitleTrackId.HasValue && _subtitleVisible;
    public IReadOnlyList<MediaTrack> Tracks { get; private set; } = [];
    public IReadOnlyList<AudioOutput> AudioDevices { get; private set; } = [];

    public event Action? FileLoaded;
    public event Action? PlaybackEnded;
    public event Action<string>? Error;

    public MpvPlayer(nint windowHandle, bool headless = false, bool silent = false)
    {
        if (!headless && windowHandle == 0)
            throw new ArgumentException(Pick("A valid video window handle is required.", "需要有效的视频窗口句柄。"), nameof(windowHandle));

        _handle = mpv_create();
        if (_handle == 0)
            throw new InvalidOperationException(Pick("Couldn’t start libmpv.", "无法创建 libmpv 播放内核。"));
        try
        {
            Option("config", "no");
            Option("load-scripts", "no");
            Option("osc", "no");
            Option("osd-level", "0");
            Option("volume", Number(DefaultVolume));
            Option("input-default-bindings", "no");
            Option("input-vo-keyboard", "no");
            Option("input-cursor", "no");
            Option("drag-and-drop", "no");
            Option("idle", "yes");
            Option("keep-open", "yes");
            // Pause only once the UI has confirmed this EOF still belongs
            // to the current position. A last-moment seek must keep playing.
            Option("keep-open-pause", "no");
            Option("reset-on-next-file", "aid,sid,sub-visibility,sub-delay,audio-delay,sub-pos,ab-loop-a,ab-loop-b,hr-seek-demuxer-offset");
            // Pointer shape and idle visibility belong to the host, not the VO.
            Option("cursor-autohide", "no");
            Option("sub-auto", "exact");
            // Still images stay visible until the user advances or opens another file.
            Option("image-display-duration", "inf");
            // Let the audio view display the Shell thumbnail and track information.
            Option("audio-display", "no");
            if (headless || silent) Option("ao", "null");
            if (headless) Option("vo", "null");
            else
            {
                // Win32 HWNDs are 32-bit values, even in 64-bit applications.
                Option("wid", unchecked((uint)windowHandle).ToString(CultureInfo.InvariantCulture));
                Option("vo", "gpu-next,gpu");
                Option("gpu-api", "d3d11");
                Option("hwdec", "auto-safe");
                Option("target-colorspace-hint", "auto");
            }
            Check(mpv_initialize(_handle), Pick("initialization", "初始化"));
            Observe(0, "pause", "mute", "volume", "speed", "audio-device", "audio-device-list");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Option(string name, string value) => Check(mpv_set_option_string(_handle, name, value), name);
    private void Observe(ulong group, params string[] names)
    {
        foreach (var name in names)
            Check(mpv_observe_property(_handle, group, name, Format.Node), name);
    }

    private static void Check(int status, string context)
    {
        if (status < 0)
            throw new InvalidOperationException(Pick($"libmpv ({context}): {ErrorText(status)}", $"libmpv（{context}）{ErrorText(status)}"));
    }

    // Restrict the URL dialog to direct web media. Never pass an arbitrary
    // protocol or user-supplied command line to the playback engine.
    public static bool IsWebMedia(string? path) =>
        Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
        && !string.IsNullOrWhiteSpace(uri.Host) && uri.UserInfo.Length == 0
        && !path.Any(char.IsControl);

    internal bool WaitingForPresentation { get; private set; }

    public void Load(string path, double startSeconds = 0) => Load(path, startSeconds, holdFirstFrame: false);

    internal void Load(string path, double startSeconds, bool holdFirstFrame)
    {
        var file = IsWebMedia(path) ? new Uri(path).AbsoluteUri : Path.GetFullPath(path);
        ResetFile();
        // Set pause before loadfile so even a tiny clip cannot advance
        // or output sound while the opening animation is still visible.
        if (holdFirstFrame)
        {
            SetPaused(true);
            WaitingForPresentation = true;
        }
        // A file-local start point lets mpv decode the resume frame first.
        // It also expires automatically when the next file replaces this one.
        if (double.IsFinite(startSeconds) && startSeconds > 0)
            Send(Request.Load, "loadfile", file, "replace", "-1", "start=" + Number(startSeconds));
        else
            Send(Request.Load, "loadfile", file, "replace");
        if (!holdFirstFrame) SetPaused(false);
    }

    internal void ReleaseFirstFrame()
    {
        if (WaitingForPresentation && !IsDisposed) SetPaused(false);
    }

    public void Stop()
    {
        ResetFile();
        Send(Request.Stop, "stop");
    }

    private void ResetFile()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        // Observations for the current item use its own nonzero ID. Ignore
        // already queued notifications after a stop or rapid replacement.
        if (_generation != 0) mpv_unobserve_property(_handle, _generation);
        _generation++;
        CancelTestFrame();
        _loadAccepted = _started = Loaded = PlaybackReady = Ended = WaitingForPresentation = false;
        _seekable = _leavingEnd = _pendingEnd = _transportStream = HasVideoFrames = false;
        FrameDuration = 0;
        _seekTarget = null;
        Position = Duration = SubtitleDelay = 0;
        Width = Height = SampleRate = 0;
        VideoCodec = AudioCodec = VideoTransfer = AudioChannels = HardwareDecoder = "";
        IsStillImage = false;
        AudioTrackId = SubtitleTrackId = _lastSubtitleTrack = null;
        _subtitleVisible = true;
        Tracks = [];
        ResetAdjustments();
        ResetSegment();
        ResetFrameNavigation();
    }

    public void TogglePause()
    {
        if (!Loaded) return;
        if (WaitingForPresentation) SetPaused(true);
        else if (Ended || FrameStepsPending) SetPaused(false);
        else Send(Request.Control, "cycle", "pause");
    }

    public void SetPaused(bool paused)
    {
        // A deliberate Play or Pause takes precedence over the eventual
        // compositor callback, even if the decoder is already paused.
        WaitingForPresentation = false;
        if (paused) ClearFrameSteps();
        else InterruptFrameSteps();
        if (Ended && !paused && !_leavingEnd) Seek(0);
        Send(Request.Control, "set", "pause", paused ? "yes" : "no");
    }

    public void Seek(double seconds)
    {
        if (!Loaded || !double.IsFinite(seconds)) return;
        seconds = Math.Max(0, seconds);
        PrepareSeek(seconds);
        Send(Request.Seek, "seek", Number(seconds), "absolute+exact");
    }

    // During a drag a nearby keyframe is sufficient. The final exact seek
    // handles external PGS refresh and whether to leave a repeated section.
    public void PreviewSeek(double seconds)
    {
        if (!CanPreviewSeek ||
            !double.IsFinite(seconds) || seconds < 0 || seconds >= Duration) return;
        // Keep at most one preview in flight. The exact seek on release
        // always takes precedence, even while a keyframe is being decoded.
        Send(Request.Preview, "seek", Number(seconds), "absolute+keyframes");
    }

    private void PrepareSeek(double target)
    {
        InterruptFrameSteps();
        _seekTarget = target;
        CancelSegmentOutside(target);
        // The next Play can arrive before mpv clears eof-reached. Don't
        // overwrite an explicit time or chapter with an implicit replay.
        _leavingEnd = Ended && target < Duration;
    }

    public void SetVolume(double volume) => Send(Request.Control, "set", "volume", Number(Math.Clamp(volume, 0, 100)));
    public void SetMuted(bool muted) => Send(Request.Control, "set", "mute", muted ? "yes" : "no");
    public void SetSpeed(double speed) => Send(Request.Control, "set", "speed", Number(speed));
    public void SetZoomToFill(bool enabled) => Send(Request.Control, "set", "panscan", enabled ? "1" : "0");
    public void SetSubtitleStyle(int style)
    {
        if (style is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(style));
        Send(Request.Control, "set", "sub-color", style == 4 ? "#FFFF00" : "#FFFFFF");
        Send(Request.Control, "set", "sub-back-color", style switch
        {
            1 => "#FF000000", 4 => "#FF0000FF", _ => "#00000000"
        });
        Send(Request.Control, "set", "sub-font", style == 2 ? "Segoe UI Semibold" : "sans-serif");
        Send(Request.Control, "set", "sub-font-size", style switch { 2 => "31", 3 => "75", _ => "55" });
    }

    public void SetSubtitleDelay(double seconds) => Send(Request.Control, "set", "sub-delay", Number(seconds));

    // Track IDs are local to a file and can be reused on the next item.
    public Action ForCurrentFile(Action action)
    {
        var file = _generation;
        return () =>
        {
            if (!IsDisposed && Loaded && file == _generation) action();
        };
    }

    public void SetAudioTrack(int id) => Send(Request.AudioTrack, "set", "aid", Number(id));
    public void SetSubtitleTrack(int? id)
    {
        Send(Request.SubtitleTrack, "set", "sid", id.HasValue ? Number(id.Value) : "no");
        if (id.HasValue) Send(Request.Control, "set", "sub-visibility", "yes");
        RefreshExternalPgs(id);
    }

    // mpv's visibility switch keeps the selected stream (including an external
    // bitmap stream) decoded. Cycling in mpv also handles two taps in one poll.
    public bool ToggleSubtitles()
    {
        if (!Loaded || IsDisposed || IsStillImage) return false;
        if (SubtitleTrackId.HasValue)
        {
            Send(Request.Control, "cycle", "sub-visibility");
            return true;
        }
        var previous = Tracks.FirstOrDefault(t => t.Type == "sub" && t.Id == _lastSubtitleTrack);
        var track = previous ?? Tracks.FirstOrDefault(t => t.Type == "sub");
        if (track == null) return false;
        SetSubtitleTrack(track.Id);
        return true;
    }

    private void RefreshExternalPgs(int? id)
    {
        // After a seek or track switch the SUP demuxer can skip the first
        // packets of the active display set. Reopen only that external PGS
        // track, leaving embedded captions, text and video playback alone.
        if (id is int selected && Tracks.Any(t => t.Id == selected && t.Type == "sub" &&
                t.External && t.Codec is "hdmv_pgs_subtitle" or "pgssub"))
            Send(Request.Subtitle, "sub-reload", Number(selected));
    }
    public void SetAudioDevice(string name) => Send(Request.Device, "set", "audio-device", name);

    public static IReadOnlyList<int> EqualizerBands { get; } = Array.AsReadOnly<int>([62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]);

    public void SetEqualizer(IReadOnlyList<int> gains)
    {
        if (gains.Count != EqualizerBands.Count || gains.Any(g => g is < -12 or > 12))
            throw new ArgumentOutOfRangeException(nameof(gains));
        var filters = gains.Select((g, i) => g == 0 ? null :
            $"equalizer=f={EqualizerBands[i]}:t=o:w=1:g={Number(g)}").Where(f => f != null);
        Send(Request.Control, "set", "af", string.Join(",", filters));
    }

    public void SetVideo(int rotation, double zoom, int brightness, int contrast, int saturation, int hue = 0)
    {
        if (rotation is not (0 or 90 or 180 or 270)) throw new ArgumentOutOfRangeException(nameof(rotation));
        if (!double.IsFinite(zoom) || zoom is < 0.25 or > 4) throw new ArgumentOutOfRangeException(nameof(zoom));
        Send(Request.Control, "set", "video-rotate", Number(rotation));
        Send(Request.Control, "set", "video-zoom", Number(Math.Log2(zoom)));
        Send(Request.Control, "set", "brightness", Number(Math.Clamp(brightness, -100, 100)));
        Send(Request.Control, "set", "contrast", Number(Math.Clamp(contrast, -100, 100)));
        Send(Request.Control, "set", "hue", Number(Math.Clamp(hue, -100, 100)));
        Send(Request.Control, "set", "saturation", Number(Math.Clamp(saturation, -100, 100)));
    }

    public void AddSubtitle(string path)
    {
        if (!Loaded)
        {
            Error?.Invoke(Pick("Open a media file before adding subtitles.", "请先打开媒体文件，再添加字幕。"));
            return;
        }
        Send(Request.Subtitle, "sub-add", Path.GetFullPath(path), "cached", Path.GetFileName(path));
        Send(Request.Control, "set", "sub-visibility", "yes");
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private void Send(Request request, params string[] args)
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        // Old replies must not interrupt a new file selected in quick succession.
        var status = Command(_handle, (_generation << 8) | (byte)request, args);
        if (status < 0) ReportFailure(request, status);
        else if (request is Request.Seek or Request.Preview)
        {
            _frameSeekPending = true;
            _frameSeekCommands++;
        }
    }

    private void ReportFailure(Request request, int status)
    {
        if (request is Request.Seek or Request.Preview)
        {
            _leavingEnd = false;
            _seekTarget = null;
            ResetFrameNavigation();
        }
        if (request == Request.FrameForward) ClearFrameSteps();
        Error?.Invoke(FailureText(request, status));
    }

    private static string FailureText(Request request, int status) => request switch
    {
        Request.Load => Pick("Can’t open this file. Check the file format and read permissions.", "无法打开文件，请检查文件格式和读取权限。"),
        Request.Subtitle => Pick("Can’t load these subtitles. Check the file format and contents.", "无法加载字幕，请检查文件格式和内容。"),
        Request.AudioTrack => Pick("Can’t switch audio tracks.", "无法切换音轨。"),
        Request.SubtitleTrack => Pick("Can’t switch subtitles.", "无法切换字幕。"),
        Request.Device => Pick("Can’t switch audio outputs. Check your device connection.", "无法切换音频输出，请检查设备连接。"),
        Request.Seek or Request.Preview or Request.FrameForward => Pick("Seeking is unavailable for this file right now.", "此媒体暂时无法跳转。"),
        Request.Segment => Pick("Couldn’t repeat this section.", "无法循环播放此片段。"),
        _ => Pick($"Playback failed ({ErrorText(status)}).", $"播放操作失败（{ErrorText(status)}）。")
    };

    /// <summary>Drain pending notifications from a UI timer without waiting for the decoder.</summary>
    public unsafe void Poll()
    {
        for (int i = 0; i < 128 && _handle != 0; i++)
        {
            var ev = *mpv_wait_event(_handle, 0);
            switch (ev.Id)
            {
                case EventId.None:
                    // EOF can have been queued before the thumb was released.
                    // Let the newer seek land and drain the resulting property
                    // changes before advancing the application's queue.
                    if (_pendingEnd && (_seekTarget == null || _seekTarget >= Duration))
                    {
                        _pendingEnd = false;
                        Ended = true;
                        SetPaused(true);
                        PlaybackEnded?.Invoke();
                    }
                    else DispatchFrameSteps();
                    return;
                case EventId.CommandReply when (Request)(byte)ev.UserData == Request.Segment:
                    if (ev.Error < 0) SegmentFailed(ev.UserData, ev.Error);
                    break;
                case EventId.CommandReply when ev.UserData >> 8 == _generation:
                    var request = (Request)(byte)ev.UserData;
                    if (request == Request.TestFrame) CompleteTestFrame(ev);
                    else if (ev.Error < 0) ReportFailure(request, ev.Error);
                    else if (request == Request.Load) _loadAccepted = true;
                    else if (request is Request.Seek or Request.Preview)
                    {
                        if (_frameSeekCommands > 0) _frameSeekCommands--;
                        if (request == Request.Seek) RefreshExternalPgs(SubtitleTrackId);
                    }
                    break;
                case EventId.StartFile when _loadAccepted:
                    _started = true;
                    break;
                case EventId.FileLoaded when _started:
                    Loaded = true;
                    Observe(_generation, "time-pos", "duration", "seekable", "file-format", "width", "height", "container-fps",
                        "video-params/gamma", "audio-params/hr-channels", "audio-params/samplerate",
                        "hwdec-current", "sub-delay", "sub-pos", "sub-visibility", "osd-dimensions", "audio-delay",
                        "chapter-list", "chapter", "track-list", "eof-reached");
                    FileLoaded?.Invoke();
                    break;
                case EventId.Seek when Loaded:
                    _frameSeekPending = true;
                    break;
                // A restart queued before our last seek was accepted belongs
                // to the previous position, even on the very same file.
                case EventId.PlaybackRestart when Loaded && _frameSeekCommands == 0:
                    PlaybackReady = true;
                    _frameSeekPending = false;
                    _seekTarget = null;
                    break;
                case EventId.PropertyChange when ev.UserData == 0 || ev.UserData == _generation:
                    var property = *(Property*)ev.Data;
                    Update(Text(property.Name), property.Format == Format.Node ? *property.Data : default);
                    break;
                case EventId.EndFile when _started:
                    var end = *(EndFile*)ev.Data;
                    if (end.Reason == 4) // MPV_END_FILE_REASON_ERROR
                    {
                        ResetFile();
                        Error?.Invoke(end.Error switch
                        {
                            -13 => Pick("Can’t open this file. Check that it exists and you have permission to read it.", "无法打开媒体，请确认文件存在且有读取权限。"),
                            -14 => Pick("Can’t start audio output. Check your audio device.", "音频输出初始化失败，请检查音频设备。"),
                            -15 => Pick("Can’t start video output. Check your graphics driver.", "视频输出初始化失败，请检查显卡驱动。"),
                            -16 or -17 => Pick("No playable audio or video found. The file may be damaged or unsupported.", "没有可播放的音视频流，请检查文件格式或文件是否损坏。"),
                            _ => Pick($"Can’t play this file ({ErrorText(end.Error)}).", $"无法播放文件（{ErrorText(end.Error)}）。")
                        });
                    }
                    break;
                case EventId.QueueOverflow:
                    Error?.Invoke(Pick("The player couldn’t keep up. Reopen the file.", "播放事件过多，请重新打开文件。"));
                    break;
                case EventId.Shutdown:
                    Dispose();
                    Error?.Invoke(Pick("The playback engine stopped. Restart Luma Player.", "播放内核已退出，请重新启动播放器。"));
                    return;
            }
        }
    }

    private void Update(string name, Node value)
    {
        switch (name)
        {
            case "pause": Paused = value.Flag; break;
            case "mute": Muted = value.Flag; break;
            case "volume": Volume = value.Number; break;
            case "speed": Speed = value.Number; break;
            case "time-pos" when value.IsNumber: Position = TimelinePosition(value.Number); break;
            case "duration": Duration = value.Number; break;
            case "seekable": _seekable = value.Flag; break;
            case "file-format":
                bool transportStream = value.String.Split(',').Contains("mpegts");
                if (_transportStream != transportStream)
                {
                    _transportStream = transportStream;
                    if (HasVideoFrames) UpdateSeekPreroll();
                }
                break;
            case "container-fps": FrameDuration = value.Number > 0 ? 1 / value.Number : 0; break;
            case "width": Width = (int)value.Number; break;
            case "height": Height = (int)value.Number; break;
            case "video-params/gamma": VideoTransfer = value.String; break;
            case "audio-params/hr-channels": AudioChannels = value.String; break;
            case "audio-params/samplerate": SampleRate = (int)value.Number; break;
            case "hwdec-current": HardwareDecoder = value.String; break;
            case "sub-delay": SubtitleDelay = value.Number; break;
            case "audio-delay": AudioDelay = value.Number; break;
            case "chapter-list": ReadChapters(value); break;
            case "chapter": Chapter = value.IsNumber ? (int)value.Number : -1; break;
            case "sub-pos": SubtitlePosition = value.Number; break;
            case "sub-visibility": _subtitleVisible = value.Flag; break;
            case "osd-dimensions":
                _subtitleViewport = new(value["h"].Number, value["mt"].Number, value["mb"].Number);
                PlaceSubtitles();
                break;
            case "audio-device": AudioDevice = value.String; break;
            case "audio-device-list":
                var devices = new List<AudioOutput>();
                foreach (var device in value.Items)
                    devices.Add(new AudioOutput(device["name"].String, device["description"].String));
                AudioDevices = devices;
                break;
            case "track-list":
                UpdateTracks(value);
                break;
            case "eof-reached":
                _pendingEnd = value.Flag && !Ended;
                if (!value.Flag) Ended = _leavingEnd = false;
                break;
        }
    }

    private void UpdateTracks(Node value)
    {
        var tracks = new List<MediaTrack>();
        bool hadVideoFrames = HasVideoFrames;
        IsStillImage = HasVideoFrames = false;
        AudioTrackId = SubtitleTrackId = null;
        VideoCodec = AudioCodec = "";
        foreach (var item in value.Items)
        {
            var type = item["type"].String;
            var id = (int)item["id"].Number;
            var codec = item["codec"].String;
            if (item["selected"].Flag)
            {
                switch (type)
                {
                    case "video":
                        VideoCodec = codec;
                        IsStillImage = item["image"].Flag && !item["albumart"].Flag;
                        HasVideoFrames = !item["image"].Flag && !item["albumart"].Flag;
                        break;
                    case "audio": AudioTrackId = id; AudioCodec = codec; break;
                    case "sub":
                        SubtitleTrackId = _lastSubtitleTrack = id;
                        _videoRelative = codec is "ass" or "ssa" or "hdmv_pgs_subtitle" or "pgssub" or
                            "dvd_subtitle" or "dvdsub" or "dvb_subtitle" or "dvbsub" or "xsub";
                        break;
                }
            }
            if (type is "audio" or "sub")
                tracks.Add(new MediaTrack(id, type, item["title"].String, item["lang"].String,
                    codec, item["external"].Flag));
        }
        Tracks = tracks;
        if (hadVideoFrames != HasVideoFrames) UpdateSeekPreroll();
        PlaceSubtitles();
    }

    private void UpdateSeekPreroll()
    {
        // Seek slightly before the indexed timestamp to avoid decoding
        // from the next GOP. MPEG-TS lacks a reliable keyframe index.
        // Audio-only demuxers such as ASF can expose preroll as a timing offset.
        Send(Request.Control, "set", "hr-seek-demuxer-offset", !HasVideoFrames ? "0" : _transportStream ? "1" : "0.1");
    }

    public void Dispose() => _ = DisposeAsync();

    public ValueTask DisposeAsync()
    {
        if (_shutdown is null)
        {
            var handle = _handle;
            CancelTestFrame();
            _handle = 0;
            // mpv must destroy its own child HWND while the UI thread pumps messages.
            _shutdown = Task.Run(() => mpv_terminate_destroy(handle));
        }
        return new ValueTask(_shutdown);
    }
}
