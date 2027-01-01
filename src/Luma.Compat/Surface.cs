using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Luma.Compat;

public sealed class Surface : HwndHost
{
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        // WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_DISABLED.
        var handle = CreateWindowExW(0, "STATIC", null, 0x4E000000, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new HandleRef(this, handle);
    }
    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string? name, uint style, int x, int y,
        int w, int h, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32")]
    private static extern bool DestroyWindow(nint hwnd);
}
