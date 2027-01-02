using static Luma.Core.UiText;

namespace Luma.Core;

public sealed class UpdateReport
{
    private readonly MpvStore _store;

    internal UpdateReport(Version version, MpvStore store, ReleaseResult player, ReleaseResult engine)
    {
        Player = player;
        Engine = engine;
        PlayerText = Describe($"Luma Player   {version}", player);
        _store = store;
    }

    public ReleaseResult Player { get; }
    public ReleaseResult Engine { get; }
    public string PlayerText { get; }
    public string EngineText => Describe(_store.Description, Engine, missingEngine: !_store.Installed);
    private bool App => Player.Status == ReleaseStatus.Available;
    private bool Mpv => Engine.Status == ReleaseStatus.Available;
    public bool Skipped => Player.Status == ReleaseStatus.Skipped && Engine.Status == ReleaseStatus.Skipped;
    public bool HasUpdate => App || Mpv;
    public string ActionLabel => App && Mpv ? Pick("Update all", "全部更新") :
        App ? Pick("Update player", "更新播放器") : Pick("Update mpv", "更新内核");
    public string Reminder { get; internal init; } = "";
    public string Summary => Summarize(App ? Player.Version : null, Mpv ? Engine.Version : null);
    internal static string Summarize(Version? player, Version? engine) => player != null && engine != null
        ? Pick($"Luma Player {player} and mpv {engine} are available", $"可更新 Luma Player {player} 和 mpv {engine}")
        : player != null ? Pick($"Luma Player {player} is available", $"可更新 Luma Player {player}")
        : engine != null ? Pick($"mpv {engine} is available", $"可更新 mpv {engine}") : "";

    public string Confirmation => Summary + Pick(". Luma Player will download and verify the files from GitHub.", "。将从 GitHub 下载并校验文件。") +
        (Mpv ? Pick("\n\nRestart Luma Player to use the new mpv engine. The previous version stays on your device.",
            "\n\nmpv 会安装到新目录，重启播放器后生效。原内核会保留。") : "") +
        (App ? Pick("\n\nStay on this page to open the installer automatically, or return later to launch it. Close Luma Player when prompted.",
            "\n\n在更新页面等待下载完成可直接打开安装程序，也可稍后从此页启动。请按提示关闭播放器并完成安装。") : "");

    private static string Describe(string current, ReleaseResult result, bool missingEngine = false) => result.Status switch
    {
        ReleaseStatus.Available => $"{current}   →   {result.Version}",
        ReleaseStatus.Current when missingEngine => current + Pick($"   ·   Install {result.Version} on first playback", $"，首次播放可安装 {result.Version}"),
        ReleaseStatus.Current => current + Pick("   ·   Up to date", "   ·   已是最新版本"),
        ReleaseStatus.Custom => current + (result.Version == null ? "" : Pick($"   ·   Official version {result.Version}", $"   ·   官方版本 {result.Version}")),
        ReleaseStatus.Incompatible => current + Pick($"   ·   No verified package for {result.Version}", $"   ·   {result.Version} 暂无可验证的兼容安装包"),
        ReleaseStatus.Unpublished => current + Pick("   ·   No stable release yet", "   ·   暂无正式版"),
        ReleaseStatus.Failed => current + Pick("   ·   Check failed. Try again later.", "   ·   检查失败，请稍后重试"),
        _ => current
    };
}

public sealed class UpdateOutcome
{
    private readonly string? _hash;
    public string Message { get; }
    public string? InstallerPath { get; }

    internal UpdateOutcome(string message, string? path, string? hash)
    {
        Message = message;
        InstallerPath = path;
        _hash = hash;
    }

    public async Task LaunchInstallerAsync(CancellationToken token)
    {
        if (InstallerPath == null || _hash == null) throw new InvalidOperationException();
        // A deferred launch may come much later than the original download.
        // Keep the verified file open through handoff to the Windows shell.
        using var input = File.OpenRead(InstallerPath);
        var hash = await System.Security.Cryptography.SHA256.HashDataAsync(input, token).ConfigureAwait(false);
        if (Convert.ToHexStringLower(hash) != _hash)
            throw new InvalidDataException(Pick("The installer has changed since it was downloaded.", "安装程序已更改。"));
        token.ThrowIfCancellationRequested();
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(InstallerPath)
            { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(InstallerPath)! });
    }
}

public sealed partial class ReleaseCheck
{
    private sealed class DownloadProgress(IProgress<string> target, string product) : IProgress<int>
    {
        public void Report(int value) => target.Report(value < 80
            ? Pick($"Downloading {product}   {value * 100 / 80}%", $"正在下载{product}   {value * 100 / 80}%")
            : Pick($"Verifying {product}…", $"正在校验{product}…"));
    }

    // Only the confirmation click calls this. A failure in one repository
    // must not prevent a valid, independent update of the other product.
    public async Task<UpdateOutcome> ApplyAsync(UpdateReport report, IProgress<string> progress,
        CancellationToken cancellation = default)
    {
        string? path = null;
        var messages = new List<string>();
        if (report.Engine is { Status: ReleaseStatus.Available, Package: { Engine: true } engine })
        {
            try
            {
                await _engine.InstallVersionAsync(engine, new DownloadProgress(progress, Pick("mpv", "mpv 内核")), cancellation)
                    .ConfigureAwait(false);
                messages.Add(Pick($"mpv {engine.Version} installed. Restart Luma Player to use it.", $"mpv {engine.Version} 已安装，重启播放器后生效。"));
            }
            catch (Exception e) when (UpdateFailure(e, cancellation))
            {
                messages.Add(Pick("The mpv update failed. Your existing engine is unchanged. Check for updates again.",
                    "mpv 更新失败，已保留原内核。请重新检查更新。"));
            }
        }
        if (report.Player is { Status: ReleaseStatus.Available, Package: { Engine: false } app } && app.Version > Installed)
        {
            try
            {
                path = await DownloadInstallerAsync(app, new DownloadProgress(progress, Pick("the Luma Player installer", "播放器安装程序")), cancellation)
                    .ConfigureAwait(false);
                messages.Add(Pick($"Luma Player {app.Version} verified. Follow the installer prompts to finish updating.",
                    $"Luma Player {app.Version} 安装包已校验，请按安装程序提示完成更新。"));
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested && messages.Count > 0)
            {
                messages.Add(Pick("Player download canceled.", "已取消播放器下载。"));
            }
            catch (Exception e) when (UpdateFailure(e, cancellation))
            {
                messages.Add(Pick("Couldn't download or verify the installer. Check for updates again.",
                    "播放器安装包下载或校验失败，请重新检查更新。"));
            }
        }
        return new(string.Join(Environment.NewLine, messages), path, report.Player.Package?.Hash);
    }

    private static bool UpdateFailure(Exception e, CancellationToken token) =>
        !token.IsCancellationRequested && e is IOException or UnauthorizedAccessException
            or HttpRequestException or InvalidDataException or BadImageFormatException or InvalidOperationException
            or OperationCanceledException or NotSupportedException;

    private async Task<string> DownloadInstallerAsync(ReleaseAsset asset, IProgress<int> progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var directory = Directory.CreateDirectory(Path.Combine(_folder, "Updates", asset.Version.ToString())).FullName;
        var path = Path.Combine(directory, InstallerName);
        string stage = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            progress.Report(0);
            await asset.DownloadAsync(_download, stage, progress, timeout.Token).ConfigureAwait(false);
            ReleaseAsset.CheckBinary(stage, false);
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(stage, path, overwrite: true);
            return path;
        }
        finally
        {
            try { File.Delete(stage); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
