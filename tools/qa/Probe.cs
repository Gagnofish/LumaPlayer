using System.Runtime.InteropServices;
using System.Diagnostics;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using P = System.Drawing.Point;

namespace LumaPlayer;
internal sealed partial class PlayerWindow
{
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern void mouse_event(uint flags,int x,int y,uint data,nuint info);
    [StructLayout(LayoutKind.Sequential)] struct Shape {public int size,flags;public nint cursor;public P pt;}
    [DllImport("user32")] private static extern bool GetCursorInfo(ref Shape shape);
    private async Task ProbeAsync()
    {
        if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted" || !File.Exists("Luma-test.mkv"))return;
        try {
            for(int i=0;i<100 && (_player?.Position < .15 || _launchCover!=null || _player==null);i++)await Task.Delay(50);
            var p=_player!; var s=_surface!;
            void Move(int x,int y){
                P at=new P(x,y);ClientToScreen(_hwnd,ref at);
                if(GetForegroundWindow()!=_hwnd || !IsChild(_hwnd,WindowFromPoint(at)) && WindowFromPoint(at)!=_hwnd)throw new Exception("Test window not in front");
                SetCursorPos(at.X,at.Y); mouse_event(1,1,0,0,0);
            }
            bool Visible() {
                var ci=new Shape {size=Marshal.SizeOf<Shape>()};
                if(!GetCursorInfo(ref ci))throw new Exception("No cursor info");
                return (ci.flags&1)!=0 && ci.cursor!=0;
            }
            void Inspect(string label) {
                var ci=new Shape {size=Marshal.SizeOf<Shape>()};
                GetCursorInfo(ref ci);
                var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_root);
                var island=Microsoft.UI.Content.ContentIsland.GetByVisual(visual);
                var src=island==null ? null : Microsoft.UI.Input.InputPointerSource.GetForIsland(island);
                StartupLog.Mark($"MOUSE {label} source={src!=null}/{src?.Cursor?.GetType().Name} global={ci.flags}/{ci.cursor} local={GetCursor()} at={ci.pt} over={s.Pointer.IsOverVideo} active={GetForegroundWindow()==_hwnd} bar={_motion.Level:F3} pause={p.Paused} time={p.Position:F2}");
            }
            int flashes=0;
            async Task WaitHidden(string mode) {
                var watch=Stopwatch.StartNew();
                while(_motion.Visible && watch.ElapsedMilliseconds<5000)await Task.Delay(14);
                Inspect($"{mode} hiding");
                while(_motion.Level!=0 && watch.ElapsedMilliseconds<5400)await Task.Delay(14);
                Inspect($"{mode} hidden {watch.ElapsedMilliseconds}ms");
                int visible=0;
                for (int i=0;i<20;i++) {
                    await Task.Delay(10);
                    if (Visible()) {visible++;Inspect($"{mode} flash {i}");}
                }
                Inspect($"{mode} samplesShowing={visible}/20");
                flashes+=visible;
                if (_motion.Level!=0)throw new InvalidOperationException("Playback bar failed to hide");
                // Simulate a WinUI/WM_SETCURSOR shape refresh at an unchanged position.
                SetCursor(LoadCursorW(0,32512));
                Inspect($"{mode} shapeReset");
                await Task.Delay(275);
                Inspect($"{mode} settled");
            }
            Move(420,333);await Task.Delay(170);Inspect("start");if (!Visible())throw new Exception("Missing initial cursor");
            await WaitHidden("window");
            Move(426,333);await Task.Delay(120);Inspect("wake");if (!Visible())throw new Exception("Cursor missing after moving");
            p.SetPaused(true);await Task.Delay(180);Inspect("pause");
            p.Seek(1);await Task.Delay(240);SetFullScreen(true);await Task.Delay(590);
            p.SetPaused(false);Move(480,330);await Task.Delay(90);
            await WaitHidden("full");
            p.SetPaused(true);await Task.Delay(300);Inspect("pause-key");if (!Visible())throw new Exception("Cursor missing after pausing");
            SetFullScreen(false);await Task.Delay(530);
            ToggleNowPlaying();await Task.Delay(620);Inspect("home");
            ToggleNowPlaying();await Task.Delay(620);p.Seek(1);await Task.Delay(190);p.SetPaused(false);
            Move(486,303);await Task.Delay(100);await WaitHidden("back");
            ToggleNowPlaying();await Task.Delay(650);p.SetPaused(true);Inspect("home-after-idle");if (!Visible())throw new Exception("Cursor missing on Home");
            await CheckSourcesAsync();
            if (flashes>0)throw new InvalidOperationException("Flashes: "+flashes);
            StartupLog.Mark("PASS probe");
        } catch(Exception e) {StartupLog.Mark($"FAIL probe {e}");Environment.ExitCode=1;}
        finally {await ShutDownAsync();}
    }
}
