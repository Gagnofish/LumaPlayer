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
                SetCursorPos(at.X,at.Y);
            }
            void Inspect(string tag) {
                var ci=new Shape {size=Marshal.SizeOf<Shape>()};
                GetCursorInfo(ref ci);
                StartupLog.Mark($"CURSOR {tag}: visible={ci.flags} get={GetCursor()} hit={WindowFromPoint(ci.pt)} owner={_hwnd} host={s.Handle} {s.Pointer.DebugShape} overUI={_overControls} overCaption={_overCaption} chrome={_motion.Level:F2} paused={p.Paused} time={p.Position:F2}");
            }
            StartupLog.Mark($"VOLUME UI={_volume.Value} text={_volumeValue.Text} mpv={p.Volume} anim={_accessibility.AnimationsEnabled}");
            Move(422,341);
            await Task.Delay(500);Inspect("move");
            await Task.Delay(3400);Inspect("idle");
            Move(436,351);await Task.Delay(110);Inspect("wake");
            p.SetPaused(true);await Task.Delay(210);Inspect("pause");
            ToggleNowPlaying();await Task.Delay(690);Inspect("home");
            void Size(int w,int h) {
                var win=AppWindow.Size;var c=AppWindow.ClientSize;
                AppWindow.Resize(new(w+win.Width-c.Width,h+win.Height-c.Height));
            }
            var errors=new List<int>();
            var trace=new List<string>();
            int collapseMiss=0, samples=0;
            void Sample(object sender, SizeChangedEventArgs args)
            {
                var tile=_nowTile;
                var visible=tile.Visibility==Visibility.Visible;
                int gap=-999;
                if (visible!=s.PreviewVisible)collapseMiss++;
                if(visible && s.PreviewVisible)
                {
                    var pos=new P();var origin=new P();
                    ClientToScreen(_hwnd,ref origin);ClientToScreen(s.Handle,ref pos);
                    gap=pos.Y-origin.Y - (AppWindow.ClientSize.Height-(int)Math.Round((_root.ActualHeight-tile.TransformToVisual(_root).TransformPoint(new()).Y)*_root.XamlRoot.RasterizationScale));
                    errors.Add(gap);
                }
                samples++;
                trace.Add($"{(int)args.NewSize.Width}/{(int)args.NewSize.Height}={(visible?1:0)}:{(s.PreviewVisible?1:0)}:{gap}");
            }
            _root.SizeChanged+=Sample;
            foreach(int i in Enumerable.Range(0,24).Concat(Enumerable.Range(0,24).Reverse()).Concat(Enumerable.Range(0,20).Select(i=>i%2==0?i:20-i))){
                Size(965-i*15,663-i*11);
                await Task.Delay(24);
            }
            await Task.Delay(280);_root.SizeChanged-=Sample;
            StartupLog.Mark("SIZES "+string.Join(",",trace));
            StartupLog.Mark($"RESIZE count={samples} mismatches={collapseMiss} previewSamples={errors.Count} misaligned={errors.Count(x=>Math.Abs(x)>1)} max={errors.Select(x=>Math.Abs(x)).DefaultIfEmpty().Max()}");
            Size(959,656);await Task.Delay(480);
            Move(212,200);
            var menu=(MenuFlyout)_caption.Flyout;
            async Task InspectMenu(string tag,MenuFlyoutSubItem sub) {
                var peer=FrameworkElementAutomationPeer.CreatePeerForElement(sub);
                var command=(IExpandCollapseProvider)peer!.GetPattern(PatternInterface.ExpandCollapse);
                var clock=new Stopwatch();
                var observations=new List<string>();
                void OnLoaded(object sender,RoutedEventArgs args) {
                    DependencyObject? n=sub.Items[0];while(n!=null&&n is not MenuFlyoutPresenter)n=VisualTreeHelper.GetParent(n);
                    if(n is MenuFlyoutPresenter presenter) {
                       var border=(FrameworkElement)VisualTreeHelper.GetChild(n,0);
                       var pop=VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).FirstOrDefault(p=>p.Child==presenter);
                       observations.Add($"loaded={clock.ElapsedMilliseconds}ms border={border.Transitions?.Count} popup={pop?.ChildTransitions?.Count} parent={presenter.Parent?.GetType().Name} bounds={presenter.TransformToVisual(_root).TransformPoint(new())} dim={presenter.ActualWidth}x{presenter.ActualHeight}");
                    }
                }
                sub.Items[0].Loaded+=OnLoaded;
                int prev=_flyoutEntrances;
                if(tag.StartsWith("audio"))
                    await CaptureMenu(tag,390,370,305,250,()=>{clock.Start(); command.Expand();});
                else if(tag=="depth3")
                    await CaptureMenu(tag,540,415,180,202,()=>{clock.Start(); command.Expand();});
                else {clock.Start();command.Expand();await Task.Delay(370);}
                OnLoaded(sub.Items[0],null!);sub.Items[0].Loaded-=OnLoaded;
                StartupLog.Mark($"SUBMENU {tag} {_flyoutEntrances-prev} {string.Join(" / ",observations)}");
            }
            for(int i=0;i<2;i++){
                ShowCaptions();await Task.Delay(390);
                var sub=menu.Items.OfType<MenuFlyoutSubItem>().Last();
                await InspectMenu("audio"+i,sub);
                menu.Hide();await Task.Delay(230);
            }
            ShowCaptions();await Task.Delay(390);
            await InspectMenu("captions",menu.Items.OfType<MenuFlyoutSubItem>().First());
            menu.Hide();await Task.Delay(370);
            Size(726,620);await Task.Delay(400);
            var more=(MenuFlyout)_more.Flyout;
            more.ShowAt(_more);await Task.Delay(340);
            var lang=more.Items.OfType<MenuFlyoutSubItem>().First(t=>t.Text==Pick("Languages and captions","语言和字幕"));
            await InspectMenu("langs",lang);
            await InspectMenu("depth3",lang.Items.OfType<MenuFlyoutSubItem>().Last());
            more.Hide();await Task.Delay(300);
            Size(958,650);await Task.Delay(400);
            ToggleNowPlaying();await Task.Delay(700);
            p.SetPaused(false);Move(398,231);await Task.Delay(4100);Inspect("afterSwitch");
            p.Seek(1);await Task.Delay(400);Move(422,AppWindow.ClientSize.Height-34);await Task.Delay(3400);Inspect("overBar");
            Move(390,242);await Task.Delay(250);_overControls=true; // simulate a missing exit during a popup
            await Task.Delay(3900);Inspect("missedExit");_overControls=false;
            Move(405,235);await Task.Delay(160);Inspect("restored");
            p.SetPaused(true);await Task.Delay(230);
            p.Seek(1);await Task.Delay(450);
            SetFullScreen(true);await Task.Delay(390);p.SetPaused(false);
            Move(394,302);await Task.Delay(4050);Inspect("fullscreen");
            p.SetPaused(true);await Task.Delay(500);Inspect("pauseKey");
            // NEWTEST
            StartupLog.Mark("PASS probe");
        }
        catch(Exception e) {StartupLog.Mark($"FAIL probe {e}");Environment.ExitCode=1;}
        finally {await ShutDownAsync();}
    }
}
