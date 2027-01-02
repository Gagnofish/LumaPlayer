using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Luma.Core.UiText;

[assembly: InternalsVisibleTo("Luma.DistributionTests")]

namespace Luma.Core;

public static class MpvDistribution
{
    internal static readonly MpvStore Store = new(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), ReleaseAsset.DownloadClient);
    private static readonly Lock LoadLock = new();
    private static nint _module;

    public static bool Installed => Store.Installed;
    public static string CurrentDescription => Store.Description;
    public static Task<bool> VerifyAsync(CancellationToken token = default) => Store.VerifyAsync(token);
    public static Task InstallAsync(IProgress<int>? progress = null, CancellationToken token = default) =>
        Store.InstallAsync(progress, token);

    // Verify and map the same open files on a worker. The P/Invoke resolver
    // can then reuse the module without hashing the DLL again on the UI thread.
    public static Task<bool> PrepareAsync(CancellationToken token = default) =>
        Task.Run(() => LoadWindows(allowSetup: true, token) != 0, token);

    // Never unload or switch the native module in an active process.
    internal static nint LoadWindows(bool allowSetup = false, CancellationToken token = default)
    {
        lock (LoadLock)
        {
            if (_module == 0) _module = Store.Load(NativeLibrary.Load, allowSetup, token);
            return _module;
        }
    }
}

internal sealed class MpvStore(string appDirectory, string localData, HttpClient client, string? appData = null)
{
    internal static readonly ReleaseAsset Baseline = new(true, new Version(0, 42, 0), 56_277_779,
        "8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce");
    private const string DllName = "libmpv-2.dll", LicenseName = "LICENSE.LGPL";
    private sealed record Record(string Version, string Dll, string License);
    private static readonly Record Bundled = new(Baseline.Version.ToString(),
        "94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4",
        "72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9");
    private readonly string _adjacent = Path.Combine(appDirectory, DllName);
    private readonly string _root = Path.Combine(appData ?? Path.Combine(localData, "LumaPlayer"), "Engines");
    private readonly SemaphoreSlim _installLock = new(1, 1);
    private string Active => Path.Combine(_root, "active.json");
    private string Previous => Path.Combine(_root, "previous.json");
    private string Cached(Record info, string file) => Path.Combine(_root, info.Version, file);
    private volatile string? _loadedVersion;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _failed = new();
    internal bool Custom => File.Exists(_adjacent);
    internal bool Installed => Custom || Candidates().Any(info => File.Exists(Cached(info, DllName)));
    internal Version CurrentVersion => Version.Parse(Candidates().First().Version);
    internal string Description
    {
        get
        {
            if (Custom) return Pick("mpv   Custom engine (managed manually)", "mpv   自定义内核（手动管理）");
            if (!Installed) return Pick("mpv   Not installed", "mpv   尚未安装");
            var current = CurrentVersion.ToString();
            return _loadedVersion is { } loaded && loaded != current
                ? Pick($"mpv   {loaded} (restart to use {current})", $"mpv   {loaded}（重启后使用 {current}）")
                : $"mpv   {current}";
        }
    }

    // The selector contains only version and digests. Never take an arbitrary
    // filename from disk, or use a selector to replace the pinned baseline.
    private Record? Read(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > 2048) return null;
            var entry = JsonSerializer.Deserialize<Record>(file);
            return entry is { Version: not null } && ReleaseCheck.ParseVersion("v" + entry.Version, out var v) &&
                v > Baseline.Version && !_failed.ContainsKey(entry.Version) &&
                ReleaseAsset.ValidHash(entry.Dll) && ReleaseAsset.ValidHash(entry.License) &&
                File.Exists(Cached(entry, DllName)) && File.Exists(Cached(entry, LicenseName)) ? entry : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private IEnumerable<Record> Candidates()
    {
        if (Read(Active) is { } active) yield return active;
        if (Read(Previous) is { } previous) yield return previous;
        yield return Bundled;
    }

    internal async Task<bool> VerifyAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Custom) return true;
        foreach (var item in Candidates())
        {
            if (await MatchesAsync(item, token).ConfigureAwait(false)) return true;
            if (item != Bundled) _failed.TryAdd(item.Version, 0);
        }
        return false;
    }

    private async Task<bool> MatchesAsync(Record info, CancellationToken token)
    {
        try
        {
            return await HashAsync(Cached(info, LicenseName), token).ConfigureAwait(false) == info.License &&
                await HashAsync(Cached(info, DllName), token).ConfigureAwait(false) == info.Dll;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal nint Load(Func<string, nint> load, bool allowSetup = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Custom) return load(_adjacent);
        Exception? problem = null;
        Exception? loadFailure = null;
        foreach (var info in Candidates())
        {
            token.ThrowIfCancellationRequested();
            string path = Cached(info, DllName);
            if (!File.Exists(path) || !File.Exists(Cached(info, LicenseName))) continue;
            bool verified = false;
            try
            {
                // Keep a read-only share while mapping precisely the verified file.
                using var dll = File.OpenRead(path);
                using var license = File.OpenRead(Cached(info, LicenseName));
                if (Convert.ToHexStringLower(SHA256.HashData(license)) != info.License ||
                    Convert.ToHexStringLower(SHA256.HashData(dll)) != info.Dll)
                    throw new InvalidDataException(Pick("The mpv engine failed verification. Download it again.", "播放内核校验失败，请重新下载。"));
                token.ThrowIfCancellationRequested();
                verified = true;
                var module = load(path);
                _loadedVersion = info.Version;
                return module;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or DllNotFoundException
                                      or BadImageFormatException or UnauthorizedAccessException)
            {
                if (verified) loadFailure = e;
                else problem = e;
                if (info != Bundled) _failed.TryAdd(info.Version, 0);
            }
        }
        // Only offer a download for a missing or damaged cache. A verified
        // library that Windows could not map needs a different error message.
        if (loadFailure != null) throw loadFailure;
        if (allowSetup) return 0;
        throw problem ?? new DllNotFoundException(Pick("The mpv engine was not found.", "未找到播放内核。"));
    }

    internal Task InstallAsync(IProgress<int>? progress = null, CancellationToken token = default) =>
        InstallVersionAsync(Baseline, progress, token);

    internal async Task InstallVersionAsync(ReleaseAsset asset, IProgress<int>? progress, CancellationToken token)
    {
        if (!asset.Engine || asset.Version <= Baseline.Version && asset != Baseline)
            throw new InvalidDataException(Pick("This version of mpv is unsupported.", "不支持的内核版本。"));
        await _installLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            progress?.Report(0);
            if (Custom && asset != Baseline)
                throw new InvalidOperationException(Pick("Update your custom engine manually.", "自定义内核需手动管理。"));
            if (!await VerifyAsync(token).ConfigureAwait(false) || CurrentVersion < asset.Version)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                try { await InstallCoreAsync(asset, progress, timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException e) when (!token.IsCancellationRequested)
                {
                    throw new HttpRequestException(Pick("The mpv download timed out. Check your connection and try again.",
                        "播放内核下载超时，请检查网络后重试。"), e);
                }
            }
            progress?.Report(100);
        }
        finally { _installLock.Release(); }
    }

    private async Task InstallCoreAsync(ReleaseAsset asset, IProgress<int>? progress, CancellationToken token)
    {
        var version = asset.Version.ToString();
        var folder = Path.Combine(_root, version);
        var stage = Directory.CreateDirectory(Path.Combine(folder, Path.GetRandomFileName())).FullName;
        try
        {
            string archive = Path.Combine(stage, "libmpv.zip");
            await asset.DownloadAsync(client, archive, progress, token).ConfigureAwait(false);
            await using var file = File.OpenRead(archive);
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != asset.Hash)
                throw new InvalidDataException(Pick("The mpv archive failed verification.", "播放内核压缩包校验失败。"));
            progress?.Report(85);
            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > 512)
                throw new InvalidDataException(Pick("The archive contains too many files.", "压缩包文件数量异常。"));
            var license = await ExtractAsync(zip, stage, LicenseName, 1024 * 1024, token).ConfigureAwait(false);
            var dll = await ExtractAsync(zip, stage, DllName, 384 * 1024 * 1024, token).ConfigureAwait(false);
            var info = new Record(version, await HashAsync(dll, token).ConfigureAwait(false),
                await HashAsync(license, token).ConfigureAwait(false));
            if (asset == Baseline && info != Bundled)
                throw new InvalidDataException(Pick("The mpv files failed verification.", "内核文件校验失败。"));
            ReleaseAsset.CheckBinary(dll, true);
            using (var header = new StreamReader(Entry(zip, "include/mpv/client.h", 1024 * 1024).Open()))
            {
                var api = await header.ReadToEndAsync(token).ConfigureAwait(false);
                if (!Regex.IsMatch(api, @"(?m)^#define[ \t]+MPV_CLIENT_API_VERSION[ \t]+MPV_MAKE_VERSION\(2,\s*\d+\)"))
                    throw new InvalidDataException(Pick("The mpv API version is incompatible.", "内核 API 版本不兼容。"));
            }
            progress?.Report(98);
            token.ThrowIfCancellationRequested();
            // Serialize the short commit across processes. The old DLL can
            // stay mapped until the next player launch.
            using var gate = File.Open(Path.Combine(_root, "install.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            if (Custom) throw new InvalidOperationException(Pick("Update your custom engine manually.", "自定义内核需手动管理。"));
            if (CurrentVersion > asset.Version) return;
            if (!await MatchesAsync(info, token).ConfigureAwait(false))
            {
                File.Move(license, Cached(info, LicenseName), overwrite: true);
                File.Move(dll, Cached(info, DllName), overwrite: true);
            }
            if (asset != Baseline)
            {
                var marker = Path.Combine(stage, "active.json");
                await File.WriteAllTextAsync(marker, JsonSerializer.Serialize(info), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (File.Exists(Active)) File.Replace(marker, Active, Previous);
                else File.Move(marker, Active);
                _failed.TryRemove(info.Version, out _);
            }
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static ZipArchiveEntry Entry(ZipArchive zip, string name, long limit)
    {
        var found = zip.Entries.Where(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (found.Length != 1 || found[0].FullName != name || found[0].Length <= 0 || found[0].Length > limit)
            throw new InvalidDataException(Pick($"The mpv package has a missing or invalid file ({name}).", $"内核包中的 {name} 不兼容。"));
        return found[0];
    }

    private static async Task<string> ExtractAsync(ZipArchive zip, string directory, string name,
        long limit, CancellationToken token)
    {
        var entry = Entry(zip, name, limit);
        var path = Path.Combine(directory, name);
        await using var source = entry.Open();
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        await source.CopyToAsync(destination, token).ConfigureAwait(false);
        if (destination.Length != entry.Length)
            throw new InvalidDataException(Pick("The extracted file is incomplete.", "解压数据不完整。"));
        return path;
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
    }
}
