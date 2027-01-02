using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Luma.Core;
using static Luma.Core.ReleaseStatus;

static void Check(bool condition, string test)
{
    if (!condition) throw new InvalidOperationException(test);
    Console.WriteLine($"PASS {test}");
}

const string playerRepo = "Gagnofish/LumaPlayer";
const string engineRepo = "mpv-player/mpv";
const string installer = "LumaPlayer-Setup-x64.exe";
const string engineZip = "libmpv-v0.43.0-x86_64-w64-mingw32-lgpl.zip";
const string pinnedDigest = "sha256:8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce";
const string digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

// Real release responses contain unrelated assets too. Never fetch an asset,
// trust html_url, or infer one product's version from the other repository.
static string Release(string repo, string tag, string? name = null, string? state = "uploaded",
    string? hash = digest, long? size = null, string? url = null, bool draft = false, bool prerelease = false)
{
    name ??= repo == playerRepo ? installer : $"libmpv-{tag}-x86_64-w64-mingw32-lgpl.zip";
    size ??= repo == playerRepo ? 132_000_000 : 56_277_779;
    url ??= $"https://github.com/{repo}/releases/download/{tag}/{name}";
    return JsonSerializer.Serialize(new
    {
        tag_name = tag, draft, prerelease, html_url = "https://example.invalid/",
        assets = new object[]
        {
            new { name = "SHA256SUMS.txt", state = "uploaded" },
            new { name, state, digest = hash, size, browser_download_url = url }
        }
    }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
}

var folder = Directory.CreateTempSubdirectory("luma-updates-");
try
{
    using var fixture = new Fixture();
    using var client = new HttpClient(fixture);
    ReleaseCheck NewCheck() => new(new Version(0, 2, 8, 0), folder.FullName, client);
    var check = NewCheck();
    var player = fixture.Player;
    var engine = fixture.Engine;
    var newPlayer = Release(playerRepo, "v0.10.0");
    var newEngine = Release(engineRepo, "v0.43.0");
    var currentPlayer = Release(playerRepo, "v0.2.8");
    var currentEngine = Release(engineRepo, "v0.42.0", hash: pinnedDigest);
    player.Json = newPlayer;
    engine.Json = newEngine;
    var both = await check.CheckAllAsync(true);
    Check(!both.Skipped && both.HasUpdate && both.Player.Status == Available && both.Engine.Status == Available &&
        both.Player.Version == new Version(0, 10, 0) && both.Engine.Version == new Version(0, 43, 0) &&
        player.Count == 1 && engine.Count == 1, "one automatic check compares both independent stable releases numerically");
    Check(ReleaseCheck.ReleasePage.AbsoluteUri == "https://github.com/Gagnofish/LumaPlayer/releases/latest",
        "fixed browser link ignores release JSON URLs");
    var restart = await NewCheck().CheckAllAsync(true);
    Check(restart.Skipped && !restart.HasUpdate && restart.Reminder == both.Summary &&
        player.Count == 1 && engine.Count == 1, "restart restores both reminders without a request or an install action");
    var cache = Path.Combine(folder.FullName, "pending-updates.json");
    var remembered = File.ReadAllText(cache);
    File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddYears(-5));
    for (int i = 0; i < 5; i++)
        Check(NewCheck().PendingReminder() == both.Summary && player.Count == 1 && engine.Count == 1,
            $"launch {i + 1} immediately restores even a five-year-old notice without network access");
    Check(!remembered.Contains("https:") && !remembered.Contains(digest[7..]) &&
        remembered.Contains("0.10.0") && remembered.Contains("0.43.0"), "a reminder holds versions only");
    var upgraded = new ReleaseCheck(new Version(0, 10, 0), folder.FullName, client);
    var partial = await upgraded.CheckAllAsync(true);
    Check(partial.Skipped && partial.Reminder.Contains("0.43.0") && !partial.Reminder.Contains("0.10.0"),
        "updating the player clears only its own reminder within the same day");
    var stamp = Path.Combine(folder.FullName, "update-check");
    File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow.AddDays(-2));
    File.WriteAllText(Path.Combine(folder.FullName, "updates.disabled"), "");
    Check((await NewCheck().CheckAllAsync(true)).HasUpdate && player.Count == 2 && engine.Count == 2,
        "a legacy disabled marker cannot suppress a due check after upgrade");
    player.Json = currentPlayer;
    engine.Json = currentEngine;
    var current = await check.CheckAllAsync(false);
    Check(!current.Skipped && !current.HasUpdate && current.Player.Status == Current && current.Engine.Status == Current &&
        player.Count == 3 && engine.Count == 3, "manual check still works inside the daily interval");
    var afterCurrent = await NewCheck().CheckAllAsync(true);
    Check(afterCurrent.Skipped && afterCurrent.Reminder == both.Summary && player.Count == 3 && engine.Count == 3,
        "an older feed response cannot acknowledge a newer release on the user's behalf");

    // Start the single-component cases with a fresh notification history.
    File.Delete(cache);
    player.Json = newPlayer;
    var playerOnly = await check.CheckAllAsync(false);
    Check(playerOnly.HasUpdate && playerOnly.Player.Status == Available && playerOnly.Engine.Status == Current,
        "new installer with current mpv");
    Check(playerOnly.Reminder == playerOnly.Summary && (await NewCheck().CheckAllAsync(true)).Reminder == playerOnly.Summary,
        "a manual check also remembers the update for the next launch");
    player.Offline = true;
    var failedRetry = await check.CheckAllAsync(false);
    Check(failedRetry.Reminder == playerOnly.Summary && !failedRetry.HasUpdate,
        "a temporary network failure preserves a pending notice without enabling installation");
    player.Offline = false;
    Check((await upgraded.CheckAllAsync(true)).Reminder == "" && !File.Exists(cache),
        "opening the installed release stops reminders before the next online check");
    File.WriteAllText(cache, "{invalid");
    Check((await NewCheck().CheckAllAsync(true)).Reminder == "", "ignore damaged reminder data");
    player.Json = Release(playerRepo, "v0.2.7");
    engine.Json = newEngine;
    var engineOnly = await check.CheckAllAsync(false);
    Check(engineOnly.HasUpdate && engineOnly.Player.Status == Current && engineOnly.Engine.Status == Available,
        "new mpv with no player downgrade");
    var engineRequests = engine.Count;
    Check((await check.CheckAsync(false)).Status == Current && engine.Count == engineRequests,
        "legacy player check remains player-only");

    foreach (var tag in new[] { "v1.0.0-beta.1", "v1.2", "v2.0.0.1", "v01.2.0", "2.0.0" })
    {
        player.Json = Release(playerRepo, tag);
        engine.Json = Release(engineRepo, tag);
        var invalid = await check.CheckAllAsync(false);
        Check(!invalid.HasUpdate && invalid.Player.Status == Unpublished && invalid.Engine.Status == Unpublished,
            $"reject non-stable tag {tag} for both products");
    }
    player.Json = Release(playerRepo, "v1.0.0", draft: true);
    engine.Json = Release(engineRepo, "v1.0.0", prerelease: true);
    var unreleased = await check.CheckAllAsync(false);
    Check(!unreleased.HasUpdate && unreleased.Player.Status == Unpublished && unreleased.Engine.Status == Unpublished,
        "ignore drafts and prereleases");

    foreach (var (reason, app, mpv) in new[]
    {
        ("old portable ZIP and standalone mpv", Release(playerRepo, "v0.10.0", "LumaPlayer-win-x64.zip"),
            Release(engineRepo, "v0.43.0", "mpv-v0.43.0-x86_64-w64-mingw32.zip")),
        ("wrong architecture or license", Release(playerRepo, "v0.10.0", "LumaPlayer-Setup-arm64.exe"),
            Release(engineRepo, "v0.43.0", engineZip.Replace("-lgpl", "-gpl"))),
        ("missing or unfinished upload state", Release(playerRepo, "v0.10.0", state: null),
            Release(engineRepo, "v0.43.0", state: "starter")),
        ("missing digest", Release(playerRepo, "v0.10.0", hash: null), Release(engineRepo, "v0.43.0", hash: null)),
        ("invalid SHA-256", Release(playerRepo, "v0.10.0", hash: "sha256:abcd"),
            Release(engineRepo, "v0.43.0", hash: digest[..^1] + "z")),
        ("invalid size", Release(playerRepo, "v0.10.0", size: 0), Release(engineRepo, "v0.43.0", size: long.MaxValue)),
        ("wrong host", Release(playerRepo, "v0.10.0", url: $"https://github.com.example.invalid/{playerRepo}/releases/download/v0.10.0/{installer}"),
            Release(engineRepo, "v0.43.0", url: $"https://example.invalid/{engineRepo}/releases/download/v0.43.0/{engineZip}")),
        ("wrong repository or release path", Release(playerRepo, "v0.10.0", url: $"https://github.com/other/LumaPlayer/releases/download/v0.10.0/{installer}"),
            Release(engineRepo, "v0.43.0", url: $"https://github.com/{engineRepo}/releases/download/v0.44.0/{engineZip}"))
    })
    {
        player.Json = app;
        engine.Json = mpv;
        var bad = await check.CheckAllAsync(false);
        Check(!bad.HasUpdate && bad.Player.Status == Incompatible && bad.Engine.Status == Incompatible, $"reject {reason}");
    }

    player.Json = "{";
    engine.Json = newEngine;
    var badPlayer = await check.CheckAllAsync(false);
    Check(badPlayer.HasUpdate && badPlayer.Player.Status == Failed && badPlayer.Engine.Status == Available,
        "malformed player response does not hide a valid mpv update");
    player.Json = newPlayer;
    engine.Status = HttpStatusCode.Forbidden;
    var badEngine = await check.CheckAllAsync(false);
    Check(badEngine.HasUpdate && badEngine.Player.Status == Available && badEngine.Engine.Status == Failed,
        "rate-limited mpv response does not hide a valid installer");
    player.Status = engine.Status = HttpStatusCode.NotFound;
    var empty = await check.CheckAllAsync(false);
    Check(!empty.HasUpdate && empty.Player.Status == Unpublished && empty.Engine.Status == Unpublished,
        "repositories without releases");

    File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow.AddDays(-2));
    var before = (player.Count, engine.Count);
    player.Offline = engine.Offline = true;
    var offline = await check.CheckAllAsync(true);
    Check(!offline.HasUpdate && offline.Player.Status == Failed && offline.Engine.Status == Failed &&
        (await NewCheck().CheckAllAsync(true)).Skipped && (player.Count, engine.Count) == (before.Item1 + 1, before.Item2 + 1),
        "expired automatic check can retry each source once while offline");

    // Use small, deliberately invalid payloads to exercise progress and error
    // messages for both downloads without staging a real executable.
    player.Offline = engine.Offline = false;
    player.Status = engine.Status = HttpStatusCode.OK;
    player.Json = Release(playerRepo, "v0.10.0", size: 1);
    engine.Json = Release(engineRepo, "v0.43.0", size: 1);
    using var downloads = new HttpClient(new InvalidDownloads());
    var updates = new ReleaseCheck(check.Installed, folder.FullName, downloads);
    var previous = CultureInfo.CurrentUICulture;
    try
    {
        foreach (var language in new[] { "en-US", "zh-CN", "fr-FR" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            bool chinese = language == "zh-CN";
            var report = await check.CheckAllAsync(false);
            Check(report.ActionLabel == (chinese ? "全部更新" : "Update all") &&
                playerOnly.ActionLabel == (chinese ? "更新播放器" : "Update player") &&
                engineOnly.ActionLabel == (chinese ? "更新内核" : "Update mpv") &&
                report.Confirmation.Contains(chinese ? "重启播放器" : "Restart Luma Player"),
                $"{language} update actions and confirmation");
            Check(current.EngineText.Contains(chinese ? "首次播放可安装" : "on first playback") &&
                report.EngineText.Contains(chinese ? "尚未安装" : "Not installed"),
                $"{language} distinguishes a missing engine from an installed current version");
            var progress = new ProgressLog();
            var outcome = await updates.ApplyAsync(report, progress);
            Check(progress.Messages.Contains(chinese ? "正在下载mpv 内核   0%" : "Downloading mpv   0%") &&
                progress.Messages.Contains(chinese ? "正在校验播放器安装程序…" : "Verifying the Luma Player installer…") &&
                outcome.InstallerPath == null && outcome.Message.Contains(chinese ? "mpv 更新失败" : "The mpv update failed"),
                $"{language} localized progress and verification failure");
        }
    }
    finally { CultureInfo.CurrentUICulture = previous; }
}
finally { folder.Delete(recursive: true); }

sealed class ProgressLog : IProgress<string>
{
    public List<string> Messages { get; } = [];
    public void Report(string value) => Messages.Add(value);
}

sealed class InvalidDownloads : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0]) });
}

sealed class Fixture : HttpMessageHandler
{
    public sealed class Source
    {
        public string Json = "";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public bool Offline;
        public int Count;
    }

    public Source Player { get; } = new();
    public Source Engine { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Method != HttpMethod.Get || request.Headers.UserAgent.ToString() != "LumaPlayer/0.2.8" ||
            request.Content != null || request.Headers.Authorization != null || request.Headers.Contains("Cookie"))
            throw new InvalidOperationException("Unexpected update request or private data");
        var source = request.RequestUri?.AbsoluteUri switch
        {
            "https://api.github.com/repos/Gagnofish/LumaPlayer/releases/latest" => Player,
            "https://api.github.com/repos/mpv-player/mpv/releases/latest" => Engine,
            _ => throw new InvalidOperationException("Unexpected release endpoint or automatic download")
        };
        Interlocked.Increment(ref source.Count);
        if (source.Offline) throw new HttpRequestException();
        return Task.FromResult(new HttpResponseMessage(source.Status) { Content = new StringContent(source.Json) });
    }
}
