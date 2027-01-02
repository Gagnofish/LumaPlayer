using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;

namespace LumaPlayer;

// Read-only checks. Capabilities and Open With entries describe what the
// installer supports. The effective handler is resolved by the Windows Shell.
internal sealed class DefaultAppRegistration
{
    internal MediaGroup Group { get; }
    internal string Name => $"Luma Player - {Group}";
    internal string ProgId => $"LumaPlayer.{Group}";
    internal Uri Settings => new($"ms-settings:defaultapps?registeredAppUser={Uri.EscapeDataString(Name)}");
    internal IReadOnlyList<string> Extensions { get; }
    private readonly string _player;

    internal DefaultAppRegistration(MediaGroup group, string player)
    {
        Group = group;
        Extensions = MediaLibrary.Extensions(group);
        _player = player;
    }

    internal bool Installed()
    {
        string caps = $@"Software\Gagnofish\LumaPlayer\Capabilities\{Group}";
        using var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
        using var map = Registry.CurrentUser.OpenSubKey(caps + @"\FileAssociations");
        using var command = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        return File.Exists(_player) && Is(apps, Name, caps) &&
            Is(command, "", $"\"{_player}\" \"%1\"") &&
            Extensions.All(ext => Is(map, ext, ProgId));

        static bool Is(RegistryKey? key, string property, string expected) =>
            string.Equals(key?.GetValue(property) as string, expected, StringComparison.OrdinalIgnoreCase);
    }

    internal bool IsDefault(string extension)
    {
        const int executable = 2, progId = 20;
        return string.Equals(Query(extension, progId), ProgId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Query(extension, executable), _player, StringComparison.OrdinalIgnoreCase);
    }

    internal string[] Remaining() => Extensions.Where(ext => !IsDefault(ext)).ToArray();

    private static string? Query(string ext, int kind)
    {
        int size = 512;
        var value = new StringBuilder(size);
        int status = AssocQueryString(0, kind, ext, null, value, ref size);
        if (status != 0 && size > value.Capacity && size <= 32768)
        {
            value.EnsureCapacity(size);
            status = AssocQueryString(0, kind, ext, null, value, ref size);
        }
        return status == 0 ? value.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int kind, string association,
        string? extra, [Out] StringBuilder value, ref int length);
}
