global using Microsoft.UI.Xaml;
global using Microsoft.UI.Xaml.Controls;
global using Microsoft.UI.Xaml.Media;
global using static LumaPlayer.View;
global using static Microsoft.UI.Xaml.Visibility;
global using H = Microsoft.UI.Xaml.HorizontalAlignment;
global using V = Microsoft.UI.Xaml.VerticalAlignment;
global using Luma.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using System.Runtime.InteropServices;

namespace LumaPlayer;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint window, string text, string title, uint flags);

    [STAThread]
    private static void Main()
    {
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new App();
            });
        }
        catch (Exception e) { Report(e); }
    }

    internal static void Report(Exception e)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaPlayer", "last-error.txt");
        string details = e.GetBaseException().Message;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, e.ToString());
            details += $"\n\n诊断记录已保存在 {path}";
        }
        catch (Exception) { /* Preserve the original error when the profile is read-only. */ }
        MessageBox(0, details, "Luma 播放器", 0x10);
    }
}

// The application uses native controls constructed in C#, including their built-in XAML templates.
internal sealed partial class App : Application, IXamlMetadataProvider
{
    private XamlControlsXamlMetaDataProvider? _metadata;
    private XamlControlsXamlMetaDataProvider Provider => _metadata ??= new();
    private PlayerWindow? _window;

    public App()
    {
        UnhandledException += (_, args) => Program.Report(args.Exception);
        Resources.MergedDictionaries.Add(new XamlControlsResources());
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new PlayerWindow();
        _window.Activate();
    }

    public IXamlType GetXamlType(Type type) => Provider.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => Provider.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => Provider.GetXmlnsDefinitions();
}
