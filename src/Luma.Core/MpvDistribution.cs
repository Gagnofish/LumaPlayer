using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

[assembly: InternalsVisibleTo("Luma.DistributionTests")]

namespace Luma.Core;

/// <summary>Only InstallAsync makes a network request. Call it after user consent.</summary>
public static class MpvDistribution
{
    private static readonly MpvStore Store = new(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
    private static readonly Lock LoadLock = new();
    private static nint _module;

    public static bool Installed => Store.Installed;
    public static Task<bool> VerifyAsync(CancellationToken token = default) => Store.VerifyAsync(token);
    public static Task InstallAsync(IProgress<int>? progress = null, CancellationToken token = default) =>
        Store.InstallAsync(progress, token);

    // The resolver can be called for each imported function. Pin the first
    // successfully loaded module to avoid mixing versions within a process.
    internal static nint LoadWindows()
    {
        lock (LoadLock)
        {
            if (_module == 0) _module = Store.Load(NativeLibrary.Load);
            return _module;
        }
    }
}

internal sealed class MpvStore(string appDirectory, string localData, HttpClient client)
{
    private const string Version = "0.42.0";
    private const string Url = $"https://github.com/mpv-player/mpv/releases/download/v{Version}/libmpv-v{Version}-x86_64-w64-mingw32-lgpl.zip";
    private const long ArchiveSize = 56_277_779;
    private const string ZipHash = "8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce";
    private const string DllName = "libmpv-2.dll";
    private const string DllHash = "94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4";
    private const string LicenseName = "LICENSE.LGPL";
    private const string LicenseHash = "72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9";

    private readonly string _adjacent = Path.Combine(appDirectory, DllName);
    private readonly string _cache = Path.Combine(localData, "LumaPlayer", "Engines", Version);
    private string CachedDll => Path.Combine(_cache, DllName);
    private string CachedLicense => Path.Combine(_cache, LicenseName);
    private readonly SemaphoreSlim _installLock = new(1, 1);

    internal bool Installed => File.Exists(_adjacent) || File.Exists(CachedDll);

    internal async Task<bool> VerifyAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        // An adjacent library is explicitly supplied by the user and may be
        // a different compatible build. Only the managed cache is pinned.
        if (File.Exists(_adjacent)) return true;
        if (!File.Exists(CachedDll) || !File.Exists(CachedLicense)) return false;
        try
        {
            return await MatchesAsync(CachedLicense, LicenseHash, token).ConfigureAwait(false)
                && await MatchesAsync(CachedDll, DllHash, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal nint Load(Func<string, nint> load)
    {
        if (File.Exists(_adjacent)) return load(_adjacent);
        if (!File.Exists(CachedDll) || !File.Exists(CachedLicense))
            throw new DllNotFoundException("未找到播放内核。");
        // Keep a read-only share until LoadLibrary has mapped the verified
        // file. This also protects callers that never called VerifyAsync.
        using var dll = File.OpenRead(CachedDll);
        using var license = File.OpenRead(CachedLicense);
        if (Convert.ToHexStringLower(SHA256.HashData(license)) != LicenseHash ||
            Convert.ToHexStringLower(SHA256.HashData(dll)) != DllHash)
            throw new InvalidDataException("播放内核校验失败，请重新下载。");
        return load(CachedDll);
    }

    internal async Task InstallAsync(IProgress<int>? progress = null, CancellationToken token = default)
    {
        await _installLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            progress?.Report(0);
            if (!await VerifyAsync(token).ConfigureAwait(false))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                try { await InstallCoreAsync(progress, timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException e) when (!token.IsCancellationRequested)
                {
                    throw new HttpRequestException("播放内核下载超时，请检查网络后重试。", e);
                }
            }
            progress?.Report(100);
        }
        finally { _installLock.Release(); }
    }

    private async Task InstallCoreAsync(IProgress<int>? progress, CancellationToken token)
    {
        // Stage on the destination volume. The DLL is the final commit point,
        // and no partial executable is ever visible at the active path.
        var stage = Directory.CreateDirectory(Path.Combine(_cache, Path.GetRandomFileName())).FullName;
        try
        {
            var zipPath = Path.Combine(stage, "libmpv.zip");
            await DownloadAsync(zipPath, progress, token).ConfigureAwait(false);
            await using var file = File.OpenRead(zipPath);
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != ZipHash)
                throw new InvalidDataException("播放内核压缩包校验失败。");
            progress?.Report(85);
            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            var license = await ExtractAsync(zip, stage, LicenseName, LicenseHash, token).ConfigureAwait(false);
            var dll = await ExtractAsync(zip, stage, DllName, DllHash, token).ConfigureAwait(false);
            progress?.Report(98);
            token.ThrowIfCancellationRequested();
            try
            {
                File.Move(license, CachedLicense, overwrite: true);
                File.Move(dll, CachedDll, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another player may already have installed and mapped this DLL.
                if (!await VerifyAsync(token).ConfigureAwait(false)) throw;
            }
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task DownloadAsync(string path, IProgress<int>? progress, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.UserAgent.ParseAdd("LumaPlayer");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = CreateFile(path);
        var buffer = new byte[81920];
        long received = 0;
        int last = 0;
        while (true)
        {
            int count = await source.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > ArchiveSize) throw new InvalidDataException("播放内核下载大小异常。");
            await destination.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int percent = (int)(received * 80 / ArchiveSize);
            if (percent != last) progress?.Report(percent);
            last = percent;
        }
    }

    private static async Task<string> ExtractAsync(ZipArchive zip, string directory, string name,
        string expectedHash, CancellationToken token)
    {
        // Only extract the two exact, fixed filenames after validating the entire ZIP.
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"压缩包缺少 {name}。");
        var path = Path.Combine(directory, name);
        await using (var source = entry.Open())
        await using (var destination = CreateFile(path))
            await source.CopyToAsync(destination, token).ConfigureAwait(false);
        if (!await MatchesAsync(path, expectedHash, token).ConfigureAwait(false))
            throw new InvalidDataException($"{name} 校验失败。");
        return path;
    }

    private static FileStream CreateFile(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);

    private static async Task<bool> MatchesAsync(string path, string expected, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == expected;
    }
}
