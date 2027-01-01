using System.Text.Json;
using Luma.Core;

var temp = Directory.CreateTempSubdirectory("luma-history-");
try
{
    string storage = Path.Combine(temp.FullName, "history.json");
    string movie = Path.Combine(temp.FullName, "旅行 01.mkv");
    string song = Path.Combine(temp.FullName, "测试.flac");

    static void Check(bool expected, string description)
    {
        if (!expected) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS {description}");
    }

    var history = new PlaybackHistory(storage);
    Check(history.Entries.Count == 0 && history.ResumePosition(movie) == 0, "empty profile");
    history.Record(movie, 4.9, 100);
    Check(history.ResumePosition(movie) == 0, "skip first seconds");
    history.Record(song, 20, 120);
    history.Record(movie.ToUpperInvariant(), 57.5, 100);
    history = new PlaybackHistory(storage);
    Check(history.Entries.Count == 2 && history.Entries[1].Path == song && history.ResumePosition(movie) == 57.5,
          "persist, deduplicate and move last played to front");
    history.Record(movie, 95, 100);
    Check(history.ResumePosition(movie) == 0 && history.Entries[0].Position == 95, "short credits retain progress");
    history.Record(movie, 3550, 3600);
    Check(history.ResumePosition(movie) == 3550, "resume long movie before last 30 seconds");
    history.Record(movie, 3610, 3600);
    Check(history.ResumePosition(movie) == 0 && history.Entries[0].Position == 3600, "clamp completed movie");
    history.Record(movie, 75, 0);
    Check(history.ResumePosition(movie) == 0, "unknown duration");
    history.Record("", 45, 100);
    history.Record("bad\0path", 45, 100);
    history.Record(song, double.NaN, 100);
    history.Record(song, 45, double.PositiveInfinity);
    Check(history.Entries.Count == 2 && history.ResumePosition(song) == 20, "ignore invalid input");

    var second = new PlaybackHistory(storage);
    history.Remove(song);
    second.Record(movie, 10, 100);
    Check(new PlaybackHistory(storage).Entries.Count == 1, "stale instance cannot resurrect removed paths");
    history.Clear();
    Check(new PlaybackHistory(storage).Entries.Count == 0, "clear persisted history");
    for (int i = 0; i < 42; i++) history.Record(Path.Combine(temp.FullName, $"{i}.mkv"), 5, 10);
    history = new PlaybackHistory(storage);
    Check(history.Entries.Count == 40 && Path.GetFileName(history.Entries[^1].Path) == "2.mkv", "evict oldest");

    File.WriteAllText(storage, "{bad json");
    history = new PlaybackHistory(storage);
    Check(history.Entries.Count == 0, "broken JSON");
    history.Record(song, 10, 20);
    Check(new PlaybackHistory(storage).ResumePosition(song) == 10, "recover after corrupt file");
    File.WriteAllText(storage, JsonSerializer.Serialize(new HistoryEntry?[] {
        null, new("bad\0path", 10, 20, DateTimeOffset.UtcNow), new(movie, -5, 60, DateTimeOffset.UtcNow),
        new(movie, 30, 60, DateTimeOffset.UtcNow), new(movie, 15, 60, DateTimeOffset.UtcNow.AddHours(-1))
    }));
    history = new PlaybackHistory(storage);
    Check(history.Entries.Count == 1 && history.ResumePosition(movie) == 30, "filter malformed and duplicate rows");

    history.Clear();
    var writers = Enumerable.Range(0, 8).Select(_ => new PlaybackHistory(storage)).ToArray();
    Parallel.For(0, writers.Length, i => writers[i].Record(Path.Combine(temp.FullName, $"{i}.mp4"), 15, 120));
    Check(new PlaybackHistory(storage).Entries.Count == writers.Length, "concurrent updates survive");
    var fallback = new PlaybackHistory(Path.Combine(storage, "invalid.json"));
    fallback.Record(movie, 10, 100);
    Check(fallback.ResumePosition(movie) == 10, "read-only or unavailable profile keeps in-memory progress");
}
finally
{
    temp.Delete(recursive: true);
}
