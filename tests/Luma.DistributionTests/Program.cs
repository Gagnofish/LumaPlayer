using Luma.Core;

// This test never connects to the network or loads a binary. Pass the path of
// the original mpv ZIP as an optional argument to exercise the success path.
var temp = Directory.CreateTempSubdirectory("Luma-distribution-");
try
{
    await UpdateInstall.Run(temp.CreateSubdirectory("updates").FullName, Check);
    string app = temp.CreateSubdirectory("便携 目录").FullName;
    string portable = Path.Combine(app, "libmpv-2.dll");
    string cache = Path.Combine(temp.FullName, "LumaPlayer", "Engines", "0.42.0");
    string dll = Path.Combine(cache, "libmpv-2.dll");
    string license = Path.Combine(cache, "LICENSE.LGPL");
    using var transport = new FakeGithub();
    using var client = new HttpClient(transport);
    var store = new MpvStore(app, temp.FullName, client);

    Check(!store.Installed && !await store.VerifyAsync(), "no automatic download at startup");
    Check(store.Load(_ => 1, allowSetup: true) == 0 && transport.Requests == 0,
        "opening with no engine offers setup without downloading");
    await Rejects<DllNotFoundException>(() => Task.FromResult(store.Load(_ => 1)));
    File.WriteAllText(portable, "user supplied build");
    await Rejects<BadImageFormatException>(() => Task.FromResult(
        store.Load(_ => throw new BadImageFormatException(), allowSetup: true)));
    await Rejects<OperationCanceledException>(() => Task.FromResult(
        store.Load(_ => 1, allowSetup: true, new CancellationToken(canceled: true))));
    await store.InstallAsync();
    Check(store.Installed && await store.VerifyAsync() && store.Load(path => path == portable ? 1 : 0) == 1 &&
        transport.Requests == 0 && !Directory.Exists(cache), "app-local override never contacts GitHub");
    File.Delete(portable);

    await Rejects<HttpRequestException>(() => store.InstallAsync());
    Check(!store.Installed && !Directory.EnumerateFileSystemEntries(cache).Any(), "offline cleanup");
    File.WriteAllText(dll, "damaged");
    File.WriteAllText(license, "damaged license");
    Check(store.Installed && !await store.VerifyAsync(), "fast presence check is distinct from integrity check");
    await Rejects<InvalidDataException>(() => Task.FromResult(store.Load(_ => 1)));

    transport.Open = () => new MemoryStream("untrusted response"u8.ToArray());
    await Rejects<InvalidDataException>(() => store.InstallAsync());
    Check(File.ReadAllText(dll) == "damaged" && File.ReadAllText(license) == "damaged license" &&
        !Directory.EnumerateDirectories(cache).Any(), "bad archive rejected before publication");

    using var cancellation = new CancellationTokenSource();
    transport.Open = () => new MemoryStream(new byte[1024 * 1024]);
    await Rejects<OperationCanceledException>(() => store.InstallAsync(
        new InlineProgress(value => { if (value > 0) cancellation.Cancel(); }), cancellation.Token));
    Check(File.ReadAllText(dll) == "damaged" && !Directory.EnumerateDirectories(cache).Any(),
        "mid-download cancellation preserves existing data");

    if (args.Length == 0)
    {
        Console.WriteLine("SKIP optional real archive test (supply the official ZIP as an argument)");
        return;
    }

    var archive = Path.GetFullPath(args.Single());
    transport.Open = () => File.OpenRead(archive);
    var requests = transport.Requests;
    var values = new List<int>();
    await Task.WhenAll(store.InstallAsync(new InlineProgress(values.Add)), store.InstallAsync());
    Check(transport.Requests == requests + 1 && await store.VerifyAsync() &&
        new FileInfo(dll).Length == 125790720 && new FileInfo(license).Length == 26410 &&
        Directory.EnumerateFileSystemEntries(cache).Count() == 2,
        "concurrent requests share one verified official ZIP and repair only the DLL and license");
    Check(values[0] == 0 && values[^1] == 100 && values.Count > 3 && values.SequenceEqual(values.Order()),
        "monotone progress with completion after publication");
    Check(store.Load(path => path == dll ? 1 : 0) == 1, "resolver uses the verified versioned cache");
    await Rejects<DllNotFoundException>(() => Task.FromResult(
        store.Load(_ => throw new DllNotFoundException(), allowSetup: true)));
    int mappings = 0;
    Check(store.Load(path => { mappings++; return path == dll ? 1 : 0; }, allowSetup: true) == 1 &&
        mappings == 1, "startup maps the verified DLL once and preserves loader failures");

    var originalLicense = File.ReadAllBytes(license);
    File.WriteAllText(license, "changed");
    Check(!await store.VerifyAsync(), "detect changed license");
    Check(store.Load(_ => 1, allowSetup: true) == 0, "startup rejects a damaged license before mapping");
    File.WriteAllBytes(license, originalLicense);
    using (var edit = File.OpenWrite(dll)) edit.WriteByte(0);
    Check(!await store.VerifyAsync(), "detect one-byte change to cached library");
    Check(store.Load(_ => 1, allowSetup: true) == 0, "startup rejects a byte change before mapping");
    await Rejects<InvalidDataException>(() => Task.FromResult(store.Load(_ => 1)));
    File.WriteAllText(portable, "custom");
    Check(await store.VerifyAsync() && store.Load(path => path == portable ? 1 : 0) == 1,
        "adjacent custom build still takes priority over damaged cache");
}
finally { temp.Delete(recursive: true); }

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS {description}");
}

static async Task Rejects<T>(Func<Task> run) where T : Exception
{
    try { await run(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

sealed class InlineProgress(Action<int> callback) : IProgress<int>
{
    public void Report(int value) => callback(value);
}

sealed class FakeGithub : HttpMessageHandler
{
    public int Requests { get; private set; }
    public Func<Stream> Open { get; set; } = () => throw new HttpRequestException("offline");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        const string url = "https://github.com/mpv-player/mpv/releases/download/v0.42.0/libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip";
        if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri != url)
            throw new InvalidOperationException("Unexpected mpv download source.");
        Requests++;
        return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(Open()) });
    }
}
