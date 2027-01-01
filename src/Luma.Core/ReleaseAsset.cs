using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using static Luma.Core.UiText;

namespace Luma.Core;

// Construct URLs only from known repositories, a parsed version and fixed
// filenames. Never execute an arbitrary release URL or an unchecked payload.
internal sealed record ReleaseAsset(bool Engine, Version Version, long Size, string Hash)
{
    internal static readonly HttpClient DownloadClient = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    internal static string EngineName(Version version) => $"libmpv-v{version}-x86_64-w64-mingw32-lgpl.zip";
    private string Repo => Engine ? ReleaseCheck.EngineRepo : ReleaseCheck.PlayerRepo;
    private string Name => Engine ? EngineName(Version) : ReleaseCheck.InstallerName;
    internal string Url => $"https://github.com/{Repo}/releases/download/v{Version}/{Name}";
    internal static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);

    private async Task<HttpResponseMessage> OpenAsync(HttpClient client, CancellationToken token)
    {
        Uri next = new(Url);
        for (int i = 0; i < 4; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, next);
            request.Headers.UserAgent.ParseAdd("LumaPlayer");
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
            {
                if (response.Headers.Location is not { IsAbsoluteUri: true } redirect ||
                    redirect.Scheme != Uri.UriSchemeHttps || !redirect.IsDefaultPort || redirect.UserInfo.Length != 0 ||
                    redirect.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"
                        or "github-releases.githubusercontent.com"))
                    throw new InvalidDataException(Pick("The download address is outside GitHub Releases.",
                        "下载地址不属于 GitHub 发行服务。"));
                next = redirect;
            }
        }
        throw new InvalidDataException(Pick("Too many download redirects.", "下载重定向次数过多。"));
    }

    internal async Task DownloadAsync(HttpClient client, string path, IProgress<int>? progress, CancellationToken token)
    {
        using var response = await OpenAsync(client, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] bytes = new byte[81920];
        long received = 0;
        int last = 0;
        while (true)
        {
            int count = await source.ReadAsync(bytes, token).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > Size) throw new InvalidDataException(Pick("The download exceeds the expected size.", "下载大小异常。"));
            hash.AppendData(bytes, 0, count);
            await output.WriteAsync(bytes.AsMemory(0, count), token).ConfigureAwait(false);
            int percent = (int)(received * 80 / Size);
            if (percent != last) progress?.Report(percent);
            last = percent;
        }
        token.ThrowIfCancellationRequested();
        if (received != Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != Hash)
            throw new InvalidDataException(Pick("The download is incomplete or failed SHA-256 verification.",
                "下载文件不完整或 SHA-256 校验失败。"));
    }

    // Inno may use a 32-bit bootstrapper. The libmpv loaded into this process
    // must be an x64 DLL, regardless of what the archive was called.
    internal static void CheckBinary(string path, bool engine)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        var h = pe.PEHeaders;
        if (h.PEHeader == null || h.IsDll != engine || !h.CoffHeader.Characteristics.HasFlag(Characteristics.ExecutableImage)
            || h.CoffHeader.Machine is not (Machine.Amd64 or Machine.I386) ||
            engine && h.CoffHeader.Machine != Machine.Amd64)
            throw new InvalidDataException(Pick("This Windows binary is incompatible.", "不兼容的 Windows 程序。"));
    }
}
