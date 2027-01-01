using System.Runtime.InteropServices;
using System.Windows;
using Luma.Core;

namespace Luma.Compat;

internal static class Program
{
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint hwnd, string text, string caption, uint flags);

    [STAThread]
    private static int Main()
    {
        StartupLog.Mark("Luma 兼容版启动", true);
        try { return Run(); }
        catch (Exception ex)
        {
            MessageBox(0, StartupLog.Report(ex), "Luma 播放器", 0x10);
            return 1;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run()
    {
        var app = new Application();
        if (StartupLog.Diagnostic)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        return app.Run(new PlayerShell());
    }
}
