using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Luma.Core;

public sealed record SongMetadata(string Path, string Title, string Artist, string Album, string Genre);

public static class MusicCatalog
{
    public static string UnknownArtist => UiText.Pick("Unknown artist", "未知艺术家");
    public static string UnknownAlbum => UiText.Pick("Unknown album", "未知专辑");
    public static string UnknownGenre => UiText.Pick("Unknown genre", "未知流派");

    public static Task<IReadOnlyList<SongMetadata>> ReadAsync(IEnumerable<string> files)
    {
        // Preserve the caller's order, including tracks with no Windows property handler.
        var tracks = files.Select(path => new SongMetadata(path, Path.GetFileNameWithoutExtension(path),
            UnknownArtist, UnknownAlbum, UnknownGenre)).ToArray();
        if (tracks.Length == 0 || !OperatingSystem.IsWindows())
            return Task.FromResult<IReadOnlyList<SongMetadata>>(tracks);
        return ReadOnStaAsync(tracks);
    }

    [SupportedOSPlatform("windows")]
    private static Task<IReadOnlyList<SongMetadata>> ReadOnStaAsync(SongMetadata[] tracks)
    {
        var completion = new TaskCompletionSource<IReadOnlyList<SongMetadata>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { ReadWindows(tracks); }
            catch (Exception) { /* Shell automation can be disabled by policy. Keep fallback titles. */ }
            completion.SetResult(tracks);
        }) { IsBackground = true, Name = "LumaPlayer music metadata" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    // Retain only the last scan, never Shell objects. A tag edit invalidates that file's entry.
    private static volatile Dictionary<string, (DateTime Stamp, SongMetadata Song)> _cache = [];

    [SupportedOSPlatform("windows")]
    private static void ReadWindows(SongMetadata[] tracks)
    {
        var previous = _cache;
        var current = new Dictionary<string, (DateTime, SongMetadata)>(StringComparer.OrdinalIgnoreCase);
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
        object? shell = Activator.CreateInstance(type);
        if (shell is null) return;
        try
        {
            foreach (var group in tracks.Index().GroupBy(pair => Path.GetDirectoryName(pair.Item.Path)))
            {
                if (string.IsNullOrEmpty(group.Key)) continue;
                object? folder = null;
                try
                {
                    foreach (var (index, song) in group)
                    {
                        object? item = null;
                        try
                        {
                            var file = new FileInfo(song.Path);
                            if (!file.Exists) continue;
                            var stamp = file.LastWriteTimeUtc;
                            if (previous.TryGetValue(song.Path, out var hit) && hit.Stamp == stamp)
                                tracks[index] = hit.Song with { Path = song.Path };
                            else
                            {
                                folder ??= ((dynamic)shell).NameSpace(group.Key);
                                if (folder is null) continue;
                                item = ((dynamic)folder).ParseName(file.Name);
                                if (item is null) continue;
                                tracks[index] = song with
                                {
                                    Title = Property(item, "System.Title") ?? song.Title,
                                    Artist = Property(item, "System.Music.Artist") ??
                                             Property(item, "System.Music.AlbumArtist") ?? song.Artist,
                                    Album = Property(item, "System.Music.AlbumTitle") ?? song.Album,
                                    Genre = Property(item, "System.Music.Genre") ?? song.Genre
                                };
                            }
                            current[song.Path] = (stamp, tracks[index]);
                        }
                        catch (Exception) { /* A missing file or broken handler must not hide other tracks. */ }
                        finally { Release(item); }
                    }
                }
                finally { Release(folder); }
            }
            _cache = current;
        }
        finally { Release(shell); }
    }

    private static string? Property(dynamic item, string name)
    {
        try
        {
            object? value = item.ExtendedProperty(name);
            // Artists and genres can arrive as either a BSTR or a SAFEARRAY.
            string? text = value is Array values
                ? string.Join(UiText.Pick(", ", "、"), values.OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s)))
                : value as string;
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (Exception) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }
}
