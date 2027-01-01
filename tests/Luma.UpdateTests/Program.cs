using System.Net;
using System.Text.Json;
using Luma.Core;
using static Luma.Core.ReleaseStatus;

static void Check(bool condition, string test)
{
    if (!condition) throw new InvalidOperationException(test);
    Console.WriteLine($"PASS {test}");
}

static string Release(string tag, bool draft = false, bool prerelease = false,
    string name = "LumaPlayer-win-x64.zip", string state = "uploaded") => JsonSerializer.Serialize(new
    {
        tag_name = tag, draft, prerelease, html_url = "https://example.invalid/",
        assets = new[] { new { name, state } }
    });

var folder = Directory.CreateTempSubdirectory("luma-updates-");
try
{
    var fixture = new Fixture { Json = Release("v0.10.0") };
    using var client = new HttpClient(fixture);
    ReleaseCheck NewCheck() => new(new Version(0, 2, 0, 0), folder.FullName, client);
    var check = NewCheck();
    var update = await check.CheckAsync(true);
    Check(update.Status == Available && update.Version == new Version(0, 10, 0), "numeric stable version comparison");
    Check(ReleaseCheck.ReleasePage.AbsoluteUri == "https://github.com/Gagnofish/LumaPlayer/releases/latest",
        "fixed browser link ignores release JSON URLs");
    Check((await NewCheck().CheckAsync(true)).Status == Skipped && fixture.Count == 1, "cross-launch daily limit");
    var stamp = Path.Combine(folder.FullName, "update-check");
    File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow.AddDays(-2));
    Check(check.SetAutomatic(false) && !NewCheck().Automatic &&
          (await NewCheck().CheckAsync(true)).Status == Skipped && fixture.Count == 1, "persist opt-out");
    fixture.Json = Release("v0.2.0");
    Check((await check.CheckAsync(false)).Status == Current && fixture.Count == 2, "manual check while opted out");
    Check(check.SetAutomatic(true) && NewCheck().Automatic, "re-enable automatic checks");
    fixture.Json = Release("v0.1.9");
    Check((await check.CheckAsync(false)).Status == Current, "no downgrade");
    foreach (var tag in new[] { "v1.0.0-beta.1", "v1.2", "v2.0.0.1", "v01.2.0", "2.0.0" })
    {
        fixture.Json = Release(tag);
        Check((await check.CheckAsync(false)).Status == Unpublished, $"skip non-stable tag {tag}");
    }
    foreach (var invalid in new[] { Release("v1.0.0", draft: true), Release("v1.0.0", prerelease: true),
        Release("v1.0.0", name: "other.zip"), Release("v1.0.0", state: "starter") })
    {
        fixture.Json = invalid;
        Check((await check.CheckAsync(false)).Status == Unpublished, $"skip unavailable package {invalid}");
    }
    fixture.Json = "{";
    Check((await check.CheckAsync(false)).Status == Failed, "malformed response");
    fixture.Status = HttpStatusCode.NotFound;
    Check((await check.CheckAsync(false)).Status == Unpublished, "repository without releases");
    fixture.Status = HttpStatusCode.Forbidden;
    Check((await check.CheckAsync(false)).Status == Failed, "rate-limited request");
    File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow.AddDays(-2));
    fixture.Offline = true;
    Check((await check.CheckAsync(true)).Status == Failed && (await NewCheck().CheckAsync(true)).Status == Skipped,
        "expired check can retry once while offline");
}
finally { folder.Delete(recursive: true); }

sealed class Fixture : HttpMessageHandler
{
    public string Json = "";
    public HttpStatusCode Status = HttpStatusCode.OK;
    public bool Offline;
    public int Count;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get || request.Headers.UserAgent.ToString() != "LumaPlayer/0.2.0" ||
            request.RequestUri?.AbsoluteUri != "https://api.github.com/repos/Gagnofish/LumaPlayer/releases/latest")
            throw new InvalidOperationException("Unexpected release request");
        Count++;
        if (Offline) throw new HttpRequestException();
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Json) });
    }
}
