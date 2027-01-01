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
            "zh-hans" or "zh-cn" or "zh-sg" => "简体中文",
            "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" => "繁体中文",
            "yue" => "粤语", "zh" or "chi" or "zho" or "cmn" => "中文",
            "eng" or "en" => "英语", "ja" or "jpn" => "日语", "ko" or "kor" => "韩语",
            "de" or "ger" or "deu" => "德语", "fr" or "fra" or "fre" => "法语",
            "es" or "spa" => "西班牙语", "ru" or "rus" => "俄语",
            "it" or "ita" => "意大利语", "pt" or "por" => "葡萄牙语",
            "und" or "zxx" => "", _ => tag.Trim()
        };
    }

    private static string Label(MediaTrack track)
    {
        var title = track.Title.ReplaceLineEndings(" ").Trim();
        var language = Language(track.Language);
        if (title.Length == 0) return language.Length > 0 ? language : $"轨道 {track.Id}";
        if (language.Length == 0 || title.Contains(language, StringComparison.OrdinalIgnoreCase) ||
            language == "中文" && (title.Contains("国语") || title.Contains("粤语") || title.Contains("普通话"))) return title;
        return $"{title} ({language})";
    }

    public static string Name(MediaTrack track, IReadOnlyList<MediaTrack> tracks)
    {
        var label = Label(track);
        return tracks.Any(t => t.Type == track.Type && t.Id != track.Id && Label(t) == label)
            ? $"{label} · {track.Id}" : label;
    }

    public static string Details(MediaTrack track) => string.Join(" · ",
        new[] { $"轨道 {track.Id}", track.Title.Trim(), Language(track.Language),
            track.Codec.ToUpperInvariant(), track.External ? "外挂" : "" }
        .Where(part => !string.IsNullOrWhiteSpace(part)).Distinct());
}

public static class PlaybackPresets
{
    public static readonly (string Name, int[] Gains)[] Equalizer =
    [
        ("平直", new int[9]),
        ("低音增强", [6, 5, 3, 1, 0, 0, 0, 0, 0]),
        ("高音增强", [0, 0, 0, 0, 1, 2, 3, 5, 6]),
        ("人声", [-2, -1, 1, 3, 4, 3, 1, 0, -1]),
        ("古典", [3, 2, 0, -1, -1, 0, 2, 3, 3]),
        ("摇滚", [5, 3, 1, -1, -2, 0, 3, 4, 5]),
        ("流行", [-1, 1, 3, 4, 2, 0, -1, -1, 0]),
        ("爵士", [3, 2, 1, 2, -1, -1, 0, 2, 3])
    ];
}
