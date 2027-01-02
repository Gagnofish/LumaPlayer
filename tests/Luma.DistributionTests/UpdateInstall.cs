using System.IO.Compression;
using System.Net;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Luma.Core;

internal static class UpdateInstall
{
    // These PE-shaped fixtures are only checked as data, never loaded or executed.
    private static byte[] Binary(bool engine)
    {
        var flags = Characteristics.ExecutableImage | (engine ? Characteristics.Dll : 0);
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString("test"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        var builder = new ManagedPEBuilder(new PEHeaderBuilder(machine: Machine.Amd64, imageCharacteristics: flags),
            new MetadataRootBuilder(metadata), new BlobBuilder());
        var output = new BlobBuilder();
        builder.Serialize(output);
        return output.ToArray();
    }

    private static byte[] Engine(int api)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            using (var dll = zip.CreateEntry("libmpv-2.dll").Open()) dll.Write(Binary(true));
            using (var license = zip.CreateEntry("LICENSE.LGPL").Open()) license.Write("test license"u8);
            using (var header = new StreamWriter(zip.CreateEntry("include/mpv/client.h").Open()))
                header.WriteLine($"#define MPV_CLIENT_API_VERSION MPV_MAKE_VERSION({api}, 7)");
            using var extra = zip.CreateEntry("../not-installed").Open();
            extra.Write("ignored"u8);
        }
        return bytes.ToArray();
    }

    internal static async Task Run(string folder, Action<bool, string> check)
    {
        using var source = new Downloads();
        using var client = new HttpClient(source);
        var app = new Version(0, 2, 8);
        var service = new ReleaseCheck(app, folder, client);
        var store = new MpvStore(folder, folder, client, folder);
        var setup = Binary(false);
        var lib = Engine(2);
        var progress = new Progress<string>();
        ReleaseResult Offer(bool engine, byte[] data, string version)
        {
            var asset = new ReleaseAsset(engine, Version.Parse(version), data.Length, Convert.ToHexStringLower(SHA256.HashData(data)));
            source.Assets[asset.Url] = data;
            return new ReleaseResult(ReleaseStatus.Available, asset.Version) { Package = asset };
        }
        var installer = Offer(false, setup, "0.2.9");
        var engine = Offer(true, lib, "0.43.0");
        var both = new UpdateReport(app, store, installer, engine);
        var result = await service.ApplyAsync(both, progress);
        var cache = Path.Combine(folder, "Engines", "0.43.0");
        check(result.InstallerPath != null && File.ReadAllBytes(result.InstallerPath).SequenceEqual(setup) &&
            store.CurrentVersion == engine.Version && await store.VerifyAsync() &&
            store.Load(path => path == Path.Combine(cache, "libmpv-2.dll") ? 1 : 0) == 1 &&
            Directory.GetFiles(cache).Length == 2 && !Directory.GetFiles(folder, "not-installed", SearchOption.AllDirectories).Any(),
            "confirmed joint update stages the installer and only the two approved runtime files");
        File.WriteAllText(result.InstallerPath!, "changed since download");
        try
        {
            await result.LaunchInstallerAsync(CancellationToken.None);
            throw new InvalidOperationException("Modified installer passed verification");
        }
        catch (InvalidDataException) { check(true, "installer digest rechecked before deferred launch"); }
        var other = new UpdateReport(app, store, installer, Offer(true, Engine(3), "0.44.0"));
        var unsupported = await service.ApplyAsync(other, progress);
        check(unsupported.InstallerPath != null && store.CurrentVersion == engine.Version &&
            await store.VerifyAsync(), "incompatible mpv API preserves old engine and installer still succeeds");
        source.Assets[installer.Package!.Url] = new byte[setup.Length];
        var next = new UpdateReport(app, store, installer, Offer(true, lib, "0.44.0"));
        var partial = await service.ApplyAsync(next, progress);
        check(partial.InstallerPath == null && store.CurrentVersion == next.Engine.Version && await store.VerifyAsync() &&
            File.Exists(Path.Combine(cache, "libmpv-2.dll")), "bad installer hash cannot prevent a valid independent engine update");
        File.WriteAllText(Path.Combine(folder, "Engines", "0.44.0", "libmpv-2.dll"), "damaged");
        check(new MpvStore(folder, folder, client, folder).Load(
                path => path == Path.Combine(cache, "libmpv-2.dll") ? 1 : 0, allowSetup: true) == 1,
            "startup loads the verified previous version directly when the update is corrupt");
        check(await store.VerifyAsync() && store.CurrentVersion == engine.Version,
            "damaged new library falls back to verified previous version");
        var selector = Path.Combine(folder, "Engines", "active.json");
        var original = File.ReadAllText(selector);
        File.WriteAllText(selector, "{}");
        check(store.CurrentVersion == engine.Version && await store.VerifyAsync(),
            "missing version in the active selector falls back to verified previous version");
        File.WriteAllText(selector, original);
        File.WriteAllText(Path.Combine(cache, "libmpv-2.dll"), "also damaged");
        check(!await store.VerifyAsync() && store.CurrentVersion == MpvStore.Baseline.Version,
            "two corrupt managed versions never reselect the broken active entry");
        source.Redirect = new Uri("https://github.com.example.invalid/untrusted");
        var blocked = await service.ApplyAsync(new UpdateReport(app, store, installer, new(ReleaseStatus.Current)), progress);
        check(blocked.InstallerPath == null && source.ExternalCalls == 0, "untrusted download redirect rejected");
        source.Redirect = null;
        File.WriteAllText(Path.Combine(folder, "libmpv-2.dll"), "custom");
        check(store.Custom && await store.VerifyAsync() && store.Load(path => path == Path.Combine(folder, "libmpv-2.dll") ? 1 : 0) == 1,
            "user-provided engine wins over every downloaded version");
    }

    private sealed class Downloads : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Assets = new();
        public Uri? Redirect;
        public int ExternalCalls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (!Assets.TryGetValue(request.RequestUri!.AbsoluteUri, out var data))
            {
                ExternalCalls++;
                throw new HttpRequestException();
            }
            return Task.FromResult(Redirect == null ?
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) } :
                new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = Redirect } });
        }
    }
}
