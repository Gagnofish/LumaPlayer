using System.Net;
using System.Text.Json;

namespace Luma.Core;

public enum ReleaseStatus { Skipped, Current, Available, Unpublished, Failed, Custom, Incompatible }

public sealed record ReleaseResult(ReleaseStatus Status, Version? Version = null)
{
    internal ReleaseAsset? Package { get; init; }
}

/// <summary>One opt-out and one 24-hour reservation cover both repositories.</summary>
public sealed partial class ReleaseCheck
{
    public static readonly Uri ReleasePage = new("https://github.com/Gagnofish/LumaPlayer/releases/latest");
    internal const string PlayerRepo = "Gagnofish/LumaPlayer", EngineRepo = "mpv-player/mpv";
    internal const string InstallerName = "LumaPlayer-Setup-x64.exe";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024
    };
    private sealed record Release(string? tag_name, bool? draft, bool? prerelease, Asset?[]? assets);
    private sealed record Asset(string? name, string? state, string? browser_download_url, string? digest, long size);
    private readonly string _folder;
    private readonly HttpClient _metadata, _download;
    private readonly MpvStore _engine;
    private string DisabledPath => Path.Combine(_folder, "updates.disabled");
    public Version Installed { get; }
    public bool Automatic => !File.Exists(DisabledPath);

    public ReleaseCheck(Version installed, string? directory = null, HttpClient? client = null)
    {
        Installed = new(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        _folder = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaPlayer");
        _metadata = client ?? Http;
        _download = client ?? ReleaseAsset.DownloadClient;
        _engine = directory == null ? MpvDistribution.Store :
            new MpvStore(AppContext.BaseDirectory, _folder, _download, _folder);
    }

    public bool SetAutomatic(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            if (enabled) File.Delete(DisabledPath);
            else File.WriteAllText(DisabledPath, "");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // Claim a rolling 24-hour window before the request, even if GitHub is offline.
    // An exclusive file handle also covers simultaneous player launches.
    private bool Reserve(bool automatic)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            if (automatic && !Automatic) return false;
            using var stamp = File.Open(Path.Combine(_folder, "update-check"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (automatic && stamp.Length > 0 &&
                DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp.SafeFileHandle) < TimeSpan.FromDays(1))
                return false;
            stamp.WriteByte(1);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return !automatic; }
    }

    public Task<ReleaseResult> CheckAsync(bool automatic, CancellationToken cancellation = default) =>
        Reserve(automatic) ? FetchAsync(false, Installed, cancellation)
                           : Task.FromResult(new ReleaseResult(ReleaseStatus.Skipped));

    public async Task<UpdateReport> CheckAllAsync(bool automatic, CancellationToken cancellation = default)
    {
        if (!Reserve(automatic))
            return new(Installed, _engine, new(ReleaseStatus.Skipped), new(ReleaseStatus.Skipped));

        var app = FetchAsync(false, Installed, cancellation);
        if (!_engine.Custom && _engine.CurrentVersion > MpvStore.Baseline.Version)
            await _engine.VerifyAsync(cancellation).ConfigureAwait(false);
        var engine = FetchAsync(true, _engine.CurrentVersion, cancellation);
        await Task.WhenAll(app, engine).ConfigureAwait(false);
        return new(Installed, _engine, await app, _engine.Custom
            ? new(ReleaseStatus.Custom, (await engine).Version) : await engine);
    }

    internal static bool ParseVersion(string? tag, out Version version)
    {
        version = new(0, 0, 0);
        if (tag is not { Length: > 1 and < 36 } || tag[0] != 'v' ||
            !Version.TryParse(tag.AsSpan(1), out var parsed) || parsed.Build < 0 || parsed.Revision != -1 ||
            $"v{parsed}" != tag) return false;
        version = parsed;
        return true;
    }

    private async Task<ReleaseResult> FetchAsync(bool engine, Version installed, CancellationToken cancellation)
    {
        try
        {
            string repo = engine ? EngineRepo : PlayerRepo;
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd($"LumaPlayer/{Installed}");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await _metadata.SendAsync(request, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(ReleaseStatus.Unpublished);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize<Release>(json);
            if (release is not { draft: false, prerelease: false } || !ParseVersion(release.tag_name, out var version))
                return new(ReleaseStatus.Unpublished);

            string name = engine ? ReleaseAsset.EngineName(version) : InstallerName;
            var matches = release.assets?.Where(a => a?.name == name).Take(2).ToArray();
            if (matches is not [ { state: "uploaded", digest: { } digest, size: > 0 } asset ] ||
                asset.size > (engine ? 256L : 512L) * 1024 * 1024 ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || !ReleaseAsset.ValidHash(digest[7..]))
                return new(ReleaseStatus.Incompatible, version);

            var package = new ReleaseAsset(engine, version, asset.size, digest[7..].ToLowerInvariant());
            if (asset.browser_download_url != package.Url ||
                engine && version == MpvStore.Baseline.Version && package != MpvStore.Baseline)
                return new(ReleaseStatus.Incompatible, version);
            return new(version > installed ? ReleaseStatus.Available : ReleaseStatus.Current, version)
                { Package = package };
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            return new(ReleaseStatus.Failed);
        }
    }
}
