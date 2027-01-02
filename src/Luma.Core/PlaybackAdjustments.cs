using static Luma.Core.UiText;
using static Luma.Core.MpvNative;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Luma.EngineTests")]

namespace Luma.Core;

public sealed record MediaChapter(int Index, double Start, string Title);

// mpv draws ordinary text against the full window (sub-use-margins=yes).
// ASS dialogue and image subtitles use the video rectangle. Positive margins
// represent letterboxing, negative ones represent video cropped by zoom.
internal readonly record struct SubtitleViewport(double Height, double Top, double Bottom)
{
    public double Position(double covered, bool videoRelative, int lift)
    {
        double content = Height - Top - Bottom;
        double correction = Math.Clamp(covered, 0, 1);
        double manual = lift;
        if (videoRelative)
        {
            // Bitmap captions can extend right to the last line of the image.
            // Don't multiply a manual adjustment by a large video zoom.
            if (Height > 0 && content > Height) manual *= Height / content;
            double cropped = Height > 0 ? Math.Max(0, -Bottom / Height) : 0;
            double gap = Math.Min(.012, (correction + cropped) * .1);
            correction = Height > 0 && content > 0
                ? Math.Max(0, ((correction + gap) * Height - Bottom) / content)
                : correction + gap;
        }
        // Quantize to a tenth of a percent so repeated layout events do not
        // flood the asynchronous command queue. Never push text below default.
        return Math.Round(Math.Clamp(100 * (1 - correction) - manual, 0, 100), 1);
    }
}

public sealed partial class MpvPlayer
{
    private SubtitleViewport _subtitleViewport;
    private double _covered, _lastSubtitlePosition = double.NaN;
    private bool _videoRelative;
    public double SubtitlePosition { get; private set; } = 100;
    public int SubtitleLift { get; private set; }
    public double AudioDelay { get; private set; }
    public int Chapter { get; private set; } = -1;
    public IReadOnlyList<MediaChapter> Chapters { get; private set; } = [];
    public bool CanAdjustAudio => Loaded && Width > 0 && AudioTrackId.HasValue;

    // A menu can outlive a file change. Keep rapid taps independent of mpv's
    // asynchronous acknowledgements and ignore actions from a previous file.
    public sealed class Timing(MpvPlayer player, bool audio)
    {
        private readonly ulong _file = player._generation;
        private double _delay = audio ? player.AudioDelay : player.SubtitleDelay;
        private bool Current => !player.IsDisposed && player.Loaded && player._generation == _file;
        public static string TitleFor(bool audioTrack) => audioTrack
            ? Pick("Audio sync", "音画同步") : Pick("Subtitle sync and position", "字幕同步与位置");
        public string Title => TitleFor(audio);
        public string Hint => audio ? Pick("Positive values delay the audio.", "正值表示声音延后播放。") : Pick("Positive values delay the subtitles.", "正值表示字幕延后显示。");
        public string Step => audio ? Pick("0.05 s", "0.05 秒") : Pick("0.1 s", "0.1 秒");
        public string Readout => audio ? Pick($"{_delay:+0.00;-0.00;0.00} s", $"{_delay:+0.00;-0.00;0.00} 秒") : Pick($"{_delay:+0.0;-0.0;0.0} s", $"{_delay:+0.0;-0.0;0.0} 秒");

        public void Adjust(int direction)
        {
            if (!Current) return;
            _delay = direction == 0 ? 0 : Math.Round(_delay + Math.Sign(direction) * (audio ? .05 : .1), 2);
            if (audio) player.SetAudioDelay(_delay);
            else player.SetSubtitleDelay(_delay);
        }

        public void Lift(int percent)
        {
            if (!audio && Current) player.SetSubtitleLift(percent);
        }
    }

    private void ResetAdjustments()
    {
        _subtitleViewport = default;
        _lastSubtitlePosition = double.NaN;
        _videoRelative = false;
        SubtitlePosition = 100;
        AudioDelay = SubtitleLift = 0;
        Chapter = -1;
        Chapters = [];
    }

    public void SetAudioDelay(double seconds)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        Send(Request.Control, "set", "audio-delay", Number(seconds));
    }

    public void GoToChapter(MediaChapter chapter)
    {
        // Menus can remain open over an automatic change of file.
        if (!Loaded || chapter.Index < 0 || chapter.Index >= Chapters.Count ||
            !ReferenceEquals(chapter, Chapters[chapter.Index])) return;
        PrepareSeek(chapter.Start);
        Send(Request.Seek, "set", "chapter", Number(chapter.Index));
    }

    public void SetSubtitleLift(int percent)
    {
        SubtitleLift = Math.Clamp(percent, 0, 30);
        PlaceSubtitles();
    }

    public void SetSubtitleViewport(int height, int visibleBottom)
    {
        if (height < 1 || visibleBottom < 1) return;
        double covered = 1 - Math.Clamp((double)visibleBottom / height, 0, 1);
        if (_covered == covered) return;
        _covered = covered;
        PlaceSubtitles();
    }

    private void PlaceSubtitles()
    {
        if (!Loaded || IsDisposed || SubtitleTrackId == null) return;
        double target = _subtitleViewport.Position(_covered, _videoRelative, SubtitleLift);
        if (_lastSubtitlePosition == target) return;
        _lastSubtitlePosition = target;
        Send(Request.Control, "set", "sub-pos", Number(target));
    }

    private void ReadChapters(Node value)
    {
        var chapters = new List<MediaChapter>();
        foreach (var item in value.Items)
        {
            double start = item["time"].Number;
            string title = item["title"].String.ReplaceLineEndings(" ").Trim();
            if (title.Length == 0) title = Pick($"Chapter {chapters.Count + 1}", $"第 {chapters.Count + 1} 章");
            chapters.Add(new(chapters.Count, start, title));
        }
        Chapters = chapters;
    }
}
