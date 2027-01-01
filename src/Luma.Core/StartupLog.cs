using static Luma.Core.UiText;

namespace Luma.Core;

public static class StartupLog
{
    public static string Folder => Diagnostic && Environment.GetEnvironmentVariable("LUMAPLAYER_CHECK_CURSOR") == "1"
        ? Path.Combine(Path.GetTempPath(), $"LumaCursorCheck-{Environment.ProcessId}")
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer");

    public static bool Diagnostic => Environment.GetEnvironmentVariable("LUMAPLAYER_DIAGNOSTICS") == "1";

    public static void Mark(string stage, bool start = false)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var line = $"{DateTimeOffset.Now:O}  {stage}{Environment.NewLine}";
            var path = Path.Combine(Folder, "startup.txt");
            if (start) File.WriteAllText(path, line);
            else File.AppendAllText(path, line);
        }
        catch (Exception) { /* Logging must work even with a read-only profile. */ }
    }

    public static string Report(Exception e)
    {
        var path = Path.Combine(Folder, "last-error.txt");
        Mark($"失败  0x{e.HResult:X8}  {e.GetType().Name}");
        var message = e.GetBaseException().Message;
        try
        {
            File.WriteAllText(path, e.ToString());
            return Pick($"{message}\n\nDiagnostic details saved to {path}", $"{message}\n\n诊断记录已保存在 {path}");
        }
        catch (Exception) { return message; }
    }
}
