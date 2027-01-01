using System.Net;
using System.Text.Json;

namespace Luma.Core;

public enum ReleaseStatus { Skipped, Current, Available, Unpublished, Failed }
public sealed record ReleaseResult(ReleaseStatus Status, Version? Version = null);

public sealed class ReleaseCheck(Version installed, string? directory = null, HttpClient? client = null)
{
    public static readonly Uri ReleasePage = new("https://github.com/Gagnofish/LumaPlayer/releases/latest");
    private const string Endpoint = "https://api.github.com/repos/Gagnofish/LumaPlayer/releases/latest";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024
    };
    private sealed record Release(string? tag_name, bool? draft, bool? prerelease, Asset?[]? assets);
    private sealed record Asset(string? name, string? state);
    private readonly string _folder = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer");
    private string DisabledPath => Path.Combine(_folder, "updates.disabled");
    public Version Installed { get; } = new(installed.Major, installed.Minor, Math.Max(0, installed.Build));
    public bool Automatic => !File.Exists(DisabledPath);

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

    public async Task<ReleaseResult> CheckAsync(bool automatic, CancellationToken cancellation = default)
    {
        if (!Reserve(automatic)) return new(ReleaseStatus.Skipped);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.UserAgent.ParseAdd($"LumaPlayer/{Installed}");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await (client ?? Http).SendAsync(request, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(ReleaseStatus.Unpublished);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize<Release>(json);
            if (release is not { draft: false, prerelease: false, tag_name: { } tag } ||
                !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version) ||
                version.Build < 0 || version.Revision != -1 || $"v{version}" != tag ||
                release.assets?.Any(a => a is { name: "LumaPlayer-win-x64.zip", state: "uploaded" or null }) != true)
                return new(ReleaseStatus.Unpublished);
            return new(version > Installed ? ReleaseStatus.Available : ReleaseStatus.Current, version);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            return new(ReleaseStatus.Failed);
        }
    }
}
