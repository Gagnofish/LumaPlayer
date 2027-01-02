using System.Text.Json;

namespace Luma.Core;

/// <summary>A local index of opened files, default media folders and user-selected folders.
/// Playlists are independent, so removing a source never edits the user's lists.</summary>
public sealed class MediaLibrary
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    // Shared with the installer. Pictures can be opened directly without
    // turning album art or other folder images into video library entries.
    private static readonly Dictionary<string, HashSet<string>> Formats = LoadFormats();

    private static Dictionary<string, HashSet<string>> LoadFormats()
    {
        using var source = typeof(MediaLibrary).Assembly.GetManifestResourceStream("Luma.MediaFormats.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(source)!
            .ToDictionary(group => group.Key, group => new HashSet<string>(group.Value, Names));
    }

    public static bool IsAudio(string path) => Formats["Music"].Contains(Path.GetExtension(path));
    public static bool IsPicture(string path) => Formats["Pictures"].Contains(Path.GetExtension(path));
    public static bool IsMedia(string path) => IsAudio(path) || Formats["Video"].Contains(Path.GetExtension(path));

    // Keep confirmation, verification and Setup on the same three allowlists.
    public static IReadOnlyList<string> Extensions(MediaGroup group) =>
        Formats[group.ToString()].Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private sealed class Index
    {
        public string Theme { get; set; } = "Dark";
        public bool UseSystemAccent { get; set; }
        public bool Discovered { get; set; }
        public List<string> Files { get; set; } = [];
        public Dictionary<string, List<string>> Sources { get; set; } = new(Names);
        public Dictionary<string, List<string>> Playlists { get; set; } = new(Names);
        public Dictionary<string, DateTimeOffset> Added { get; set; } = new(Names);

        [System.Text.Json.Serialization.JsonIgnore]
        public IEnumerable<string> All => Files.Concat(Sources.Values.SelectMany(items => items));

        // Keep dates for files still represented by at least one source. Publish
        // a fresh dictionary so the UI can sort safely during a background scan.
        public void ReindexDates(DateTimeOffset newDate) =>
            Added = All.Distinct(Names).ToDictionary(path => path,
                path => Added.GetValueOrDefault(path, newDate), Names);
    }

    private readonly string _file;
    private readonly Lock _lock = new();
    private Index _data = new();
    private Dictionary<string, DateTimeOffset> _added = new(Names);
    private bool _memoryOnly;

    public IReadOnlyList<string> Music { get; private set; } = [];
    public IReadOnlyList<string> Videos { get; private set; } = [];
    public IReadOnlyList<string> Folders { get; private set; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Playlists { get; private set; } =
        new Dictionary<string, IReadOnlyList<string>>(Names);

    public MediaLibrary(string? path = null)
    {
        _file = path ?? Path.Combine(StartupLog.Folder, "library.json");
        Load();
        Publish();
    }

    public bool UseSystemAccent
    {
        get => _data.UseSystemAccent;
        set => Update(data => data.UseSystemAccent = value);
    }

    public string Theme
    {
        get => _data.Theme;
        set
        {
            if (value is "Dark" or "Light" or "System")
                Update(data => data.Theme = value);
        }
    }

    /// <summary>UTC library import time, or MinValue for unknown and pre-upgrade entries.</summary>
    public DateTimeOffset AddedAt(string path) => _added.GetValueOrDefault(path);

    public Task AddFolderAsync(string path) => Task.Run(() =>
    {
        if (Absolute(path) is not { } folder || !Directory.Exists(folder)) return;
        var files = Scan(folder);
        Update(data => data.Sources[folder] = files);
    });

    public Task DiscoverAsync() => DiscoverAsync(DefaultFolders());

    private static IEnumerable<string> DefaultFolders()
    {
        // Resolve known folders on the worker, including redirected libraries.
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    public Task DiscoverAsync(IEnumerable<string> folders) => Task.Run(() =>
    {
        lock (_lock)
        {
            if (_data.Discovered) return;
        }
        var scanned = folders.Select(Absolute).OfType<string>().Except(Folders, Names)
            .Where(Directory.Exists).ToDictionary(folder => folder, Scan, Names);
        Update(data =>
        {
            // The other player may have finished discovery, then removed a folder.
            if (data.Discovered) return;
            foreach (var (folder, files) in scanned) data.Sources.TryAdd(folder, files);
            data.Discovered = true;
        });
    });

    public Task RefreshAsync() => Task.Run(() =>
    {
        // Never hold the write lock while walking the disk.
        string[] loose;
        lock (_lock) loose = _data.Files.ToArray();
        var scanned = Folders.ToDictionary(folder => folder, Scan, Names);
        var missing = loose.Where(p => !File.Exists(p)).ToHashSet(Names);
        Update(data =>
        {
            data.Files.RemoveAll(missing.Contains);
            foreach (var (folder, files) in scanned)
                if (data.Sources.ContainsKey(folder)) data.Sources[folder] = files;
        });
    });

    public void RemoveFolder(string path)
    {
        if (Absolute(path) is { } folder) Update(data => data.Sources.Remove(folder));
    }

    public void Remember(IEnumerable<string> paths)
    {
        var items = Media(paths).Where(path => !_added.ContainsKey(path) && File.Exists(path)).ToList();
        if (items.Count != 0)
            Update(data => data.Files.AddRange(items.Except(data.All, Names).ToArray()));
    }

    public void Forget(string path)
    {
        if (Absolute(path) is not { } file) return;
        Update(data =>
        {
            data.Files.RemoveAll(p => Names.Equals(p, file));
            foreach (var source in data.Sources.Values) source.RemoveAll(p => Names.Equals(p, file));
        });
    }

    public bool CreatePlaylist(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        bool created = false;
        Update(data => created = data.Playlists.TryAdd(name.Trim(), []));
        return created;
    }

    public bool RenamePlaylist(string name, string replacement)
    {
        name = name.Trim();
        replacement = replacement.Trim();
        if (replacement.Length == 0) return false;
        bool renamed = false;
        Update(data =>
        {
            // Reuse the latest list under the same lock. Re-adding tracks here
            // would discard unavailable media and edits from another window.
            if (!Names.Equals(name, replacement) && data.Playlists.ContainsKey(replacement)) return;
            if (!data.Playlists.Remove(name, out var entries)) return;
            data.Playlists.Add(replacement, entries);
            renamed = true;
        });
        return renamed;
    }

    public void AddToPlaylist(string name, IEnumerable<string> paths)
    {
        var items = Media(paths).Where(File.Exists).ToList();
        Update(data =>
        {
            if (data.Playlists.TryGetValue(name.Trim(), out var list))
                list.AddRange(items.Except(list, Names).ToArray());
        });
    }

    public void RemoveFromPlaylist(string name, string path)
    {
        if (Absolute(path) is not { } file) return;
        Update(data =>
        {
            if (data.Playlists.TryGetValue(name.Trim(), out var list))
                list.RemoveAll(p => Names.Equals(file, p));
        });
    }

    public void DeletePlaylist(string name) => Update(data => data.Playlists.Remove(name.Trim()));

    private static List<string> Scan(string folder)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
            };
            return Directory.EnumerateFiles(folder, "*", options).Where(IsMedia).Distinct(Names).ToList();
        }
        catch (Exception e) when (StorageError(e)) { return []; }
    }

    private static bool StorageError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static string? Absolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception e) when (StorageError(e)) { return null; }
    }

    private static IEnumerable<string> Media(IEnumerable<string> paths) =>
        paths.Select(Absolute).OfType<string>().Where(IsMedia).Distinct(Names);

    private void Publish()
    {
        _added = _data.Added;
        var files = _added.Keys.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToLookup(IsAudio);
        Music = files[true].ToArray();
        Videos = files[false].ToArray();
        Folders = _data.Sources.Keys.ToArray();
        Playlists = _data.Playlists.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value.ToArray(), Names);
    }

    private void Load()
    {
        try
        {
            using var stream = File.Open(_file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var saved = JsonSerializer.Deserialize<Index>(stream);
            if (saved is null) return;
            var index = new Index { Files = Media(saved.Files ?? []).ToList(), Discovered = saved.Discovered, UseSystemAccent = saved.UseSystemAccent };
            if (saved.Theme is "Light" or "System") index.Theme = saved.Theme;
            foreach (var (path, files) in saved.Sources ?? [])
                if (Path.IsPathFullyQualified(path) && Absolute(path) is { } folder)
                    index.Sources[folder] = Media(files ?? []).ToList();
            foreach (var (name, files) in saved.Playlists ?? [])
                if (!string.IsNullOrWhiteSpace(name)) index.Playlists[name.Trim()] = Media(files ?? []).ToList();
            foreach (var (path, date) in saved.Added ?? []) index.Added[path] = date.ToUniversalTime();
            index.ReindexDates(DateTimeOffset.MinValue);
            _data = index;
        }
        catch (Exception e) when (StorageError(e) || e is JsonException) { }
    }

    private void Update(Action<Index> change)
    {
        // Both shells use the same file. Re-read before applying each edit so a
        // second window doesn't overwrite a playlist or a change of theme.
        lock (_lock)
        {
            using var gate = _memoryOnly ? null : Acquire();
            try
            {
                if (gate != null) Load();
                change(_data);
                _data.ReindexDates(DateTimeOffset.UtcNow);
                if (gate != null) Save();
                else _memoryOnly = true;
            }
            finally
            {
                gate?.ReleaseMutex();
                Publish();
            }
        }
    }

    private static Mutex? Acquire()
    {
        try
        {
            var gate = new Mutex(false, "LumaPlayer.MediaLibrary");
            try { if (gate.WaitOne(500)) return gate; }
            catch (AbandonedMutexException) { return gate; }
            gate.Dispose();
        }
        catch (Exception e) when (StorageError(e) || e is WaitHandleCannotBeOpenedException) { }
        return null;
    }

    private void Save()
    {
        try
        {
            var folder = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
            var temp = Path.Combine(folder.FullName, Path.GetRandomFileName());
            try
            {
                using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(stream, _data);
                File.Move(temp, _file, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (StorageError(e)) { _memoryOnly = true; }
    }
}
