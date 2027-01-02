using System.Globalization;
using Luma.Core;

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS {description}");
}

var temp = Directory.CreateTempSubdirectory("luma-library-");
try
{
    string storage = Path.Combine(temp.FullName, "library.json");
    string root = temp.CreateSubdirectory("音乐").FullName;
    string sub = Directory.CreateDirectory(Path.Combine(root, "专题")).FullName;
    string song = Path.Combine(root, "Track.FLAC");
    string movie = Path.Combine(sub, "片段.mov");
    string loose = Path.Combine(temp.FullName, "A.ogg");
    string missing = Path.Combine(temp.FullName, "Missing.mp4");
    string text = Path.Combine(root, "notes.txt");
    foreach (var file in new[] { song, movie, loose, text }) File.WriteAllText(file, "");

    Check((await MusicCatalog.ReadAsync([])).Count == 0, "empty catalog");
    var missingSong = Path.Combine(root, "遗失.现场版.mp3");
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
    foreach (var tag in new[] { "en-US", "zh-TW", "zh-Hans", "zh-HK", "fr-FR", "", "zh-CN" })
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(tag);
        UiText.Initialize();
        var chinese = tag.StartsWith("zh-", StringComparison.Ordinal);
        Check(UiText.LanguageTag == (chinese ? "zh-CN" : "en-US") &&
              CultureInfo.CurrentCulture.Name == "de-DE" &&
              await Task.Run(() => UiText.Pick("Home", "主页")) == (chinese ? "主页" : "Home"),
              $"UI culture {tag} selects the display language independently of regional formats");
        var localizedSong = (await MusicCatalog.ReadAsync([missingSong]))[0];
        Check(localizedSong.Title == "遗失.现场版" && localizedSong.Artist == (chinese ? "未知艺术家" : "Unknown artist") &&
              localizedSong.Genre == (chinese ? "未知流派" : "Unknown genre"), $"localized missing metadata {tag}");
    }
    Check(MediaLibrary.IsPicture("holiday.JpG") && MediaLibrary.IsPicture("still.HEIC") &&
        !MediaLibrary.IsMedia("cover.png") && !MediaLibrary.IsPicture("movie.MKV") &&
        !MediaLibrary.IsPicture("caption.srt") && !MediaLibrary.IsPicture("a.zip") &&
        MediaLibrary.IsAudio("sound.thd") && MediaLibrary.IsMedia("movie.ivf"),
        "picture, music and video classification excludes covers from the video library");
    var categories = Enum.GetValues<MediaGroup>();
    var allFormats = categories.SelectMany(MediaLibrary.Extensions).ToList();
    Check(allFormats.Count == allFormats.Distinct(StringComparer.OrdinalIgnoreCase).Count() &&
          allFormats.All(ext => ext.Length > 1 && ext[0] == '.' && ext.Skip(1).All(char.IsAsciiLetterOrDigit)),
          "each file extension belongs to exactly one default app category");
    foreach (var group in categories)
    {
        var formats = MediaLibrary.Extensions(group);
        Check(formats.Count > 0 && formats.SequenceEqual(formats.Order(StringComparer.OrdinalIgnoreCase)) &&
            formats.All(ext => MediaLibrary.IsPicture("item" + ext) == (group == MediaGroup.Pictures) &&
                               MediaLibrary.IsAudio("item" + ext) == (group == MediaGroup.Music) &&
                               MediaLibrary.IsMedia("item" + ext) == (group != MediaGroup.Pictures)),
            $"default app confirmation and library agree on {group} formats");
    }
    var tracks = await MusicCatalog.ReadAsync([song, missingSong, loose]);
    Check(tracks[1] == new SongMetadata(missingSong, "遗失.现场版", "未知艺术家", "未知专辑", "未知流派"),
          "missing tag fallback retains Unicode filename and metadata placeholders");
    Check(tracks.Select(track => track.Path).SequenceEqual([song, missingSong, loose]) &&
          tracks[0].Title == "Track" && tracks[2].Title == "A", "untagged files preserve order and titles");
    Check((await MusicCatalog.ReadAsync([loose, song])).SequenceEqual([tracks[2], tracks[0]]),
          "a second metadata scan follows the current order");

    string discovery = Path.Combine(temp.FullName, "discovery.json");
    var firstRun = new MediaLibrary(discovery);
    var inactive = new MediaLibrary(discovery);
    var started = DateTimeOffset.UtcNow;
    await firstRun.DiscoverAsync([root, root, sub, "", missing]);
    Check(firstRun.Folders.SequenceEqual([root, sub]) && firstRun.Music.SequenceEqual([song]) &&
          firstRun.Videos.SequenceEqual([movie]), "discover available default folders once, skipping missing sources");
    var initial = firstRun.AddedAt(movie);
    Check(initial >= started && initial <= DateTimeOffset.UtcNow && initial.Offset == TimeSpan.Zero &&
          firstRun.AddedAt(song.ToUpperInvariant()) == initial, "discovery records UTC import time for each file");
    firstRun.RemoveFolder(root);
    await inactive.DiscoverAsync([root, sub]);
    Check(inactive.Folders.SequenceEqual([sub]) && !inactive.Music.Any(),
          "late discovery cannot bring back a removed folder");
    Check(inactive.AddedAt(movie) == initial && inactive.AddedAt(song) == DateTimeOffset.MinValue,
          "removing a folder preserves dates only in remaining sources");
    inactive.RemoveFolder(sub);
    var reopened = new MediaLibrary(discovery);
    await reopened.DiscoverAsync([root, sub]);
    Check(!reopened.Folders.Any() && !reopened.Music.Any() && !reopened.Videos.Any(),
          "removed defaults stay removed after restart");

    string oldFile = Path.Combine(temp.FullName, "legacy.json");
    File.WriteAllText(oldFile, System.Text.Json.JsonSerializer.Serialize(new { Files = new[] { song } }));
    var legacy = new MediaLibrary(oldFile);
    legacy.Remember([song, loose]);
    legacy = new MediaLibrary(oldFile);
    Check(legacy.Music.Count == 2 && legacy.AddedAt(song) == DateTimeOffset.MinValue &&
          legacy.AddedAt(loose) >= started, "legacy entries sort below newly imported files");

    const string url = "https://example.invalid/media/Clip?token=Aa";
    const string different = "https://example.invalid/media/Clip?token=aa";
    var mixed = await MediaLibrary.ResolveSelectionAsync([loose, root, sub, song, url, url, different]);
    Check(mixed.Length == 5 && mixed.ToHashSet().SetEquals([loose, song, movie, url, different]),
          "files, recursive folders and case-sensitive URLs share one deduplicated import");
    var art = Path.Combine(temp.FullName, "cover.jpg");
    File.WriteAllText(art, "");
    Check((await MediaLibrary.ResolveSelectionAsync([art], pictures: true)).SequenceEqual([art]),
          "queue can include individually selected pictures");
    foreach (string invalid in new[] { "https://user:pass@example.invalid/clip", "file:///video.mp4", missing, text, art })
    {
        bool rejected = false;
        try { await MediaLibrary.ResolveSelectionAsync([song, invalid]); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "invalid mixed input cannot silently submit only part of the selection");
    }
    using (var canceled = new CancellationTokenSource())
    {
        canceled.Cancel();
        bool stopped = false;
        try { await MediaLibrary.ResolveSelectionAsync([root], token: canceled.Token); }
        catch (OperationCanceledException) { stopped = true; }
        Check(stopped, "cancel folder import");
    }
    var listFile = Path.Combine(temp.FullName, "lists.json");
    File.WriteAllText(listFile, System.Text.Json.JsonSerializer.Serialize(new { Playlists = new { Original = new[] { song } } }));
    var lists = new MediaLibrary(listFile);
    lists.AddToPlaylist("Original", mixed);
    var timestamp = lists.PlaylistAddedAt("original", movie);
    Check(timestamp >= started && lists.PlaylistAddedAt("Original", song) == default &&
          lists.PlaylistAddedAt("Original", url) == timestamp, "legacy playlist dates and new batch dates");
    lists.AddToPlaylist("ORIGINAL", [url, movie, "file:///video.mp4", "https://user:pass@example.invalid/clip"]);
    Check(lists.RenamePlaylist("Original", "Saved"), "rename mixed playlist");
    lists = new MediaLibrary(listFile);
    Check(lists.Playlists["Saved"].Count == mixed.Length && lists.Playlists["Saved"].ToHashSet().SetEquals(mixed) &&
          lists.PlaylistAddedAt("Saved", url) == timestamp && !lists.Folders.Any() && !lists.Videos.Any() && !lists.Music.Any(),
          "explicit playlist URLs and dates survive restart independently of library sources");
    lists.RemoveFromPlaylist("Saved", url);
    Check(lists.Playlists["Saved"].Contains(different) && !lists.Playlists["Saved"].Contains(url) &&
          lists.PlaylistAddedAt("Saved", url) == default && lists.PlaylistAddedAt("Saved", different) == timestamp,
          "removal respects case in a signed URL");
    lists.DeletePlaylist("Saved");
    Check(!File.ReadAllText(listFile).Contains("example.invalid"), "deleting the list also removes stored link dates");

    var library = new MediaLibrary(storage);
    Check(library.Theme == "Dark" && library.Music.Count == 0 && library.Videos.Count == 0 &&
          library.Folders.Count == 0 && library.Playlists.Count == 0, "new profile");
    Check(MediaLibrary.IsAudio(song) && MediaLibrary.IsAudio("file.M4A") &&
          !MediaLibrary.IsAudio(movie) && MediaLibrary.IsMedia(movie) &&
          !MediaLibrary.IsMedia(text) && !MediaLibrary.IsMedia("movie.mkv.srt"), "media classification");
    await library.AddFolderAsync(missing);
    await library.AddFolderAsync("invalid\0path");
    Check(library.Folders.Count == 0, "missing and invalid folders ignored");

    await library.AddFolderAsync(root);
    var folderDate = library.AddedAt(movie);
    await library.AddFolderAsync(root + Path.DirectorySeparatorChar);
    await library.AddFolderAsync(sub);
    Check(library.Folders.Count == 2 && library.Music.SequenceEqual([song]) &&
          library.Videos.SequenceEqual([movie]), "overlapping recursive roots deduplicate");
    library.Remember([song, movie, loose, loose, text, missing, "bad\0path"]);
    var looseDate = library.AddedAt(loose);
    library.Theme = "Light";
    library.Theme = "unknown";
    library.UseSystemAccent = true;
    library = new MediaLibrary(storage);
    Check(library.UseSystemAccent, "Windows accent preference survives restart");
    Check(library.Theme == "Light" && library.Music.SequenceEqual([loose, song]) &&
          library.Videos.SequenceEqual([movie]), "single files, folders, and theme persist");
    Check(folderDate >= started && looseDate >= folderDate && library.AddedAt(movie) == folderDate &&
          library.AddedAt(loose) == looseDate, "rescans and duplicate opens do not reset import dates");
    library.RemoveFolder(root.ToUpperInvariant());
    Check(library.Music.SequenceEqual([loose]) && library.Videos.SequenceEqual([movie]) &&
          File.Exists(song), "removing parent keeps nested source and loose files");
    Check(library.CreatePlaylist(" Road ") && !library.CreatePlaylist("road") &&
          !library.CreatePlaylist("  "), "unique non-empty trimmed playlist names");
    library.AddToPlaylist("road", [movie, loose, loose, text, missing]);
    library.AddToPlaylist("ROAD", [movie, song]);
    library = new MediaLibrary(storage);
    Check(library.Playlists["Road"].SequenceEqual([movie, loose, song]), "playlist persists order without duplicates");
    library.Forget(loose.ToUpperInvariant());
    library.Forget(movie);
    Check(library.AddedAt(movie) == default && library.AddedAt(loose) == default,
          "forget clears dates even for playlist tracks");
    Check(!library.Music.Any() && !library.Videos.Any() && library.Playlists["ROAD"].Count == 3 &&
          File.Exists(loose) && File.Exists(movie), "forget doesn't delete files or change lists");
    library.RemoveFromPlaylist("road", movie.ToUpperInvariant());
    Check(library.Playlists["road"].SequenceEqual([loose, song]), "remove a playlist entry");
    var refreshed = DateTimeOffset.UtcNow;
    await library.RefreshAsync();
    Check(library.Videos.SequenceEqual([movie]), "explicit refresh reindexes watched folders");
    Check(library.AddedAt(movie) >= refreshed, "rediscovered file gets a fresh import date");
    File.Move(movie, Path.ChangeExtension(movie, "mp3"));
    library.Remember([loose]);
    File.Delete(loose);
    await library.RefreshAsync();
    Check(!library.Videos.Any() && library.Music.SequenceEqual([Path.ChangeExtension(movie, "mp3")]),
          "refresh sees renamed and missing files");
    Check(library.AddedAt(movie) == default && library.AddedAt(loose) == default &&
          library.AddedAt(Path.ChangeExtension(movie, "mp3")) >= refreshed,
          "refresh removes obsolete dates and dates new files");
    Directory.Delete(sub, true);
    await library.RefreshAsync();
    Check(!library.Music.Any() && library.Folders.SequenceEqual([sub]), "disconnected folder can be rescanned later");

    var second = new MediaLibrary(storage);
    library.CreatePlaylist("Other");
    Check(!second.RenamePlaylist("Road", " other ") && !second.RenamePlaylist("Road", " ") &&
          !second.RenamePlaylist("Missing", "Other name") && second.Playlists["Road"].SequenceEqual([loose, song]) &&
          !second.Playlists["Other"].Any(), "rename cannot replace a different playlist or create an empty name");
    string latest = Path.Combine(root, "New.mp3");
    File.WriteAllText(latest, "");
    library.AddToPlaylist("Road", [latest]);
    Check(second.RenamePlaylist("road", " 新名称 ") && !second.Playlists.ContainsKey("Road") &&
          new MediaLibrary(storage).Playlists["新名称"].SequenceEqual([loose, song, latest]),
          "rename keeps missing files, order and concurrent track additions");
    Check(second.RenamePlaylist("新名称", "road") && second.RenamePlaylist("road", " Road ") &&
          new MediaLibrary(storage).Playlists.Keys.Any(key => key == "Road"), "case-only playlist rename survives restart");
    var stale = new MediaLibrary(storage);
    library.DeletePlaylist("Other");
    library.DeletePlaylist("Road");
    Check(!stale.RenamePlaylist("Road", "Restored"), "a stale rename cannot restore a deleted list");
    second.Theme = "System";
    library = new MediaLibrary(storage);
    Check(library.Theme == "System" && !library.Playlists.Any(), "stale writer doesn't resurrect removed playlists");
    var windows = Enumerable.Range(0, 8).Select(_ => new MediaLibrary(storage)).ToArray();
    Parallel.For(0, windows.Length, i => windows[i].CreatePlaylist($"Playlist {i}"));
    Check(new MediaLibrary(storage).Playlists.Count == windows.Length, "concurrent windows keep all lists");

    File.WriteAllText(storage, "{bad");
    library = new MediaLibrary(storage);
    Check(!library.Music.Any() && !library.Folders.Any(), "bad JSON does not prevent startup");
    library.Remember([song]);
    Check(new MediaLibrary(storage).Music.SequenceEqual([song]), "recover from corrupt storage");
    File.WriteAllText(storage, """{"Theme":null,"Files":[null,"bad\u0000file"],"Sources":null,"Playlists":{"Mix":null}}""");
    library = new MediaLibrary(storage);
    Check(!library.Music.Any() && library.Theme == "Dark" && library.Playlists["Mix"].Count == 0,
          "malformed records are ignored");
    var fallback = new MediaLibrary(Path.Combine(storage, "invalid.json"));
    fallback.Theme = "Light";
    fallback.Remember([song]);
    Check(fallback.Theme == "Light" && fallback.Music.SequenceEqual([song]), "unwritable storage works in memory");
}
finally
{
    temp.Delete(recursive: true);
}
