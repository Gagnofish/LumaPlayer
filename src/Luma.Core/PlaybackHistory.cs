using System.Text.Json;

namespace Luma.Core;

public sealed record HistoryEntry(string Path, double Position, double Duration, DateTimeOffset LastPlayed);

public sealed class PlaybackHistory
{
    private const int Capacity = 40;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly string? _file;

    public IReadOnlyList<HistoryEntry> Entries { get; private set; } = [];

    public PlaybackHistory(string? storagePath = null)
    {
        _file = FullPath(storagePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer", "history.json"));
        try { Entries = Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public double ResumePosition(string path)
    {
        var key = FullPath(path);
        var item = Entries.FirstOrDefault(e => Paths.Equals(e.Path, key));
        if (item == null || item.Position < 5 || item.Duration <= 0) return 0;
        // Keep the actual progress for the home screen, even when replay starts at zero.
        double credits = Math.Min(item.Duration * 0.05, 30);
        return item.Duration - item.Position <= credits ? 0 : item.Position;
    }

    public void Record(string path, double position, double duration)
    {
        if (FullPath(path) is not { } key || !double.IsFinite(position) ||
            !double.IsFinite(duration) || duration >= TimeSpan.MaxValue.TotalSeconds) return;
        duration = Math.Max(0, duration);
        position = Math.Clamp(position, 0, duration);
        Update(items =>
        {
            items.RemoveAll(e => Paths.Equals(e.Path, key));
            items.Insert(0, new HistoryEntry(key, position, duration, DateTimeOffset.UtcNow));
            if (items.Count > Capacity) items.RemoveAt(Capacity);
        });
    }

    public void Remove(string path)
    {
        if (FullPath(path) is { } key) Update(items => items.RemoveAll(e => Paths.Equals(e.Path, key)));
    }

    public void Clear() => Update(items => items.Clear());

    private static string? FullPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || MpvPlayer.IsWebMedia(path)) return null;
        string name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['*', '?', '\0']) >= 0)
            return null;
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    private List<HistoryEntry> Read()
    {
        if (_file == null) return [];
        try
        {
            using var stream = File.Open(_file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 8 * 1024 * 1024) return [];
            var rows = JsonSerializer.Deserialize<List<HistoryEntry>>(stream) ?? [];
            return rows.Where(e => e != null && e.LastPlayed != default &&
                                   e.Position >= 0 && e.Position <= e.Duration && e.Duration < TimeSpan.MaxValue.TotalSeconds &&
                                   FullPath(e.Path) is { } key && Paths.Equals(key, e.Path))
                       .OrderByDescending(e => e.LastPlayed)
                       .DistinctBy(e => e.Path, Paths).Take(Capacity).ToList();
        }
        catch (Exception e) when (e is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private void Update(Action<List<HistoryEntry>> change)
    {
        // Merge with the latest snapshot inside the lock so separate players don't
        // discard each other's progress or bring back a deleted entry.
        try
        {
            using var gate = new Mutex(false, "LumaPlayer.PlaybackHistory");
            if (_file != null && TryEnter(gate))
            {
                try
                {
                    var items = Read();
                    change(items);
                    Save(_file, items);
                    Entries = items;
                    return;
                }
                finally { gate.ReleaseMutex(); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        // A read-only profile must never stop playback.
        var fallback = Entries.ToList();
        change(fallback);
        Entries = fallback;
    }

    private static bool TryEnter(Mutex gate)
    {
        try { return gate.WaitOne(150); }
        catch (AbandonedMutexException) { return true; }
    }

    private static void Save(string file, List<HistoryEntry> items)
    {
        if (items.Count == 0)
        {
            File.Delete(file);
            return;
        }
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = Path.Combine(folder.FullName, Path.GetRandomFileName());
        var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) JsonSerializer.Serialize(stream, items);
            File.Move(temp, file, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}
