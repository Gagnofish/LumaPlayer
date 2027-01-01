using static Luma.Core.UiText;

namespace Luma.Core;

// Keep the visible label short. Codec and track IDs are still available to
// assistive technologies and in the tooltip, even when the name is clipped.
public static class TrackDisplay
{
    private static string Language(string tag)
    {
        string code = tag.Trim().Replace('_', '-').ToLowerInvariant();
        return code switch
        {
            "zh-hans" or "zh-cn" or "zh-sg" => Pick("Chinese (Simplified)", "简体中文"),
            "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" => Pick("Chinese (Traditional)", "繁体中文"),
            "yue" => Pick("Cantonese", "粤语"), "zh" or "chi" or "zho" or "cmn" => Pick("Chinese", "中文"),
            "eng" or "en" => Pick("English", "英语"), "ja" or "jpn" => Pick("Japanese", "日语"), "ko" or "kor" => Pick("Korean", "韩语"),
            "de" or "ger" or "deu" => Pick("German", "德语"), "fr" or "fra" or "fre" => Pick("French", "法语"),
            "es" or "spa" => Pick("Spanish", "西班牙语"), "ru" or "rus" => Pick("Russian", "俄语"),
            "it" or "ita" => Pick("Italian", "意大利语"), "pt" or "por" => Pick("Portuguese", "葡萄牙语"),
            "und" or "zxx" => "", _ => tag.Trim()
        };
    }

    private static string Label(MediaTrack track)
    {
        var title = track.Title.ReplaceLineEndings(" ").Trim();
        var language = Language(track.Language);
        if (title.Length == 0) return language.Length > 0 ? language : Pick($"Track {track.Id}", $"轨道 {track.Id}");
        if (language.Length == 0 || title.Contains(language, StringComparison.OrdinalIgnoreCase) ||
            (track.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
             track.Language.ToLowerInvariant() is "chi" or "zho" or "cmn") &&
            (title.Contains("国语") || title.Contains("粤语") || title.Contains("普通话") ||
             title.Contains("中文") || title.Contains("Chinese", StringComparison.OrdinalIgnoreCase))) return title;
        return $"{title} ({language})";
    }

    public static string Name(MediaTrack track, IReadOnlyList<MediaTrack> tracks)
    {
        var label = Label(track);
        return tracks.Any(t => t.Type == track.Type && t.Id != track.Id && Label(t) == label)
            ? $"{label} · {track.Id}" : label;
    }

    public static string Details(MediaTrack track) => string.Join(" · ",
        new[] { Pick($"Track {track.Id}", $"轨道 {track.Id}"), track.Title.Trim(), Language(track.Language),
            track.Codec.ToUpperInvariant(), track.External ? Pick("External", "外挂") : "" }
        .Where(part => !string.IsNullOrWhiteSpace(part)).Distinct());
}

public static class PlaybackPresets
{
    public static readonly (string Name, int[] Gains)[] Equalizer =
    [
        (Pick("Flat", "平直"), new int[9]),
        (Pick("Bass boost", "低音增强"), [6, 5, 3, 1, 0, 0, 0, 0, 0]),
        (Pick("Treble boost", "高音增强"), [0, 0, 0, 0, 1, 2, 3, 5, 6]),
        (Pick("Vocals", "人声"), [-2, -1, 1, 3, 4, 3, 1, 0, -1]),
        (Pick("Classical", "古典"), [3, 2, 0, -1, -1, 0, 2, 3, 3]),
        (Pick("Rock", "摇滚"), [5, 3, 1, -1, -2, 0, 3, 4, 5]),
        (Pick("Pop", "流行"), [-1, 1, 3, 4, 2, 0, -1, -1, 0]),
        (Pick("Jazz", "爵士"), [3, 2, 1, 2, -1, -1, 0, 2, 3])
    ];
}
