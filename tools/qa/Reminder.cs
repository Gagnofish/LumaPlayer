using System.Net;
using System.Text.Json;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace LumaPlayer;
internal sealed partial class PlayerWindow
{
    // Only release metadata is simulated. Run the normal scheduler and InfoBar.
    private sealed class NoticeFeed : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            Interlocked.Increment(ref FeedCalls);
            if (Environment.GetEnvironmentVariable("LUMA_REMINDER")=="offline")throw new HttpRequestException();
            if (req.RequestUri?.AbsolutePath!="/repos/Gagnofish/LumaPlayer/releases/latest")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var app=new { tag_name="v0.2.30", draft=false,prerelease=false,assets=new[]{new {
                name="LumaPlayer-Setup-x64.exe", state="uploaded",size=1000000,
                digest="sha256:"+new string('b',64),
                browser_download_url="https://github.com/Gagnofish/LumaPlayer/releases/download/v0.2.30/LumaPlayer-Setup-x64.exe"
            }}};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(JsonSerializer.Serialize(app))});
        }
    }

    private static int FeedCalls;
    private async Task CheckReminderAsync(string mode)
    {
        if(Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")return;
        try
        {
            StartUpdateCheck();
            await Task.Delay(850);
            if(mode is "movie" or "music" or "picture") {
                var notice=_updateBar!;
                var p=_player!;
                var client=AppWindow.ClientSize;
                for(int i=0;i<25&&!p.Loaded;i++)await Task.Delay(50);
                StartupLog.Mark($"NOTICE {mode} view={_playingView} loaded={p.Loaded} bar={notice.IsOpen}/{notice.IsLoaded} feed={FeedCalls}");
                SourceExpect(_playingView && p.Loaded && notice.IsOpen && notice.IsLoaded && FeedCalls==0,
                    $"pending {mode} notice without extra requests");
                SourceExpect(mode=="picture"?_stillImage:mode=="music"?p.AudioOnly:!p.AudioOnly && !_stillImage, "right media type "+mode);
                p.SetPaused(true); RevealControls();await Task.Delay(420);
                double top=notice.TransformToVisual(_root).TransformPoint(new()).Y;
                double stage=_stage.TransformToVisual(_root).TransformPoint(new()).Y;
                SourceExpect(top>=_titleBar.ActualHeight && top+notice.ActualHeight<=stage && notice.ActualHeight>30,
                    $"{mode} notice below title at {top}..{top+notice.ActualHeight} stage={stage}");
                var id=mode=="movie"?"film":mode=="music"?"filmAudio":"filmPhoto";
                await CaptureMenu(id,0,0,client.Width,client.Height,()=>{});
                if (mode=="picture") {
                    SourceInvoke(SourceElements(notice).OfType<Button>().Single(x=>x.Name=="CloseButton"));
                    await Task.Delay(440);
                    ToggleNowPlaying();await Task.Delay(750);
                    SourceExpect(!notice.IsOpen && !_playingView,"closed on media stays closed on Home");
                    Navigate(Location.Settings);await Task.Delay(380);
                    Navigate(Location.Home);ToggleNowPlaying();await Task.Delay(680);
                    SourceExpect(_playingView && !notice.IsOpen && _notifications.ActualHeight==0,"dismissed notice after settings");
                }else if (mode=="movie") {
                    await Task.Delay(1320);
                    await CaptureMenu("filmReady",0,0,client.Width,client.Height,()=>{});
                    ToggleNowPlaying();await Task.Delay(880);
                    SourceExpect(!_playingView && notice.IsLoaded && notice.IsOpen && notice.Parent==_home,"pending on return to Home");
                    var origin=notice.TransformToVisual(_root).TransformPoint(new());
                    var edge=_transport.TransformToVisual(_root).TransformPoint(new());
                    SourceExpect(Math.Abs(edge.Y-origin.Y-notice.ActualHeight)<2,"notice directly above transport");
                    await CaptureMenu("filmHome",0,0,client.Width,client.Height,()=>{});
                    Navigate(Location.Queue);await Task.Delay(530);
                    SourceExpect(!notice.IsLoaded && notice.IsOpen,"active reminder on detached Home");
                    ToggleNowPlaying();await Task.Delay(790);
                    SourceExpect(_playingView && notice.IsLoaded && notice.IsOpen && notice.Parent==_notifications,"notice returns to playback");
                    p.Seek(0);await Task.Delay(230);p.SetPaused(false);
                    if(GetForegroundWindow()!=_hwnd)throw new Exception("focus changed");
                    var pt=new System.Drawing.Point(428,281);
                    ClientToScreen(_hwnd,ref pt);SetCursorPos(pt.X,pt.Y);mouse_event(1,1,0,0,0);
                    await Task.Delay(4260);
                    var ci=new Shape{size=System.Runtime.InteropServices.Marshal.SizeOf<Shape>()};
                    SourceExpect(GetCursorInfo(ref ci) && (ci.flags&1)==0 && _notifications.Opacity==0 && !_notifications.IsHitTestVisible &&
                        _transport.Opacity==0 && notice.IsOpen, "overlay does not pin the playback controls or pointer");
                    if(GetForegroundWindow()!=_hwnd)throw new Exception("focus changed");
                    SetCursorPos(pt.X+30,pt.Y);mouse_event(1,1,0,0,0);await Task.Delay(650);
                    SourceExpect(_notifications.IsHitTestVisible && _transport.Opacity==1 && _notifications.Opacity==1,"overlay returns with controls");
                    var v=(Button)notice.ActionButton;
                    await SourceClick(v,v.ActualWidth/2);await Task.Delay(420);
                    SourceExpect(_aboutDialog!=null && _updateOptions!=null && _playingView && !notice.IsOpen && _updateDownload==null,"View updates on video");
                    await CaptureMenu("filmDetails",0,0,client.Width,client.Height,()=>{});
                    _aboutDialog!.Hide();await Task.Delay(350);
                    SourceExpect(_playingView && !_modal && !notice.IsOpen && _surface!.Frame!=null, "close details and stay in playback");
                }
                return;
            }
            if(mode=="offline") {
                SourceExpect(_updateBar?.IsOpen==true && FeedCalls==0,"old notice appears before a due check");
                SourceInvoke(SourceElements(_updateBar!).OfType<Button>().Single(x=>x.Name=="CloseButton"));
                await Task.Delay(3450);
                SourceExpect(!_updateBar!.IsOpen && FeedCalls==2,"same reminder stays closed after automatic offline retry");
                return;
            }
            await Task.Delay(3350);
            bool updated=mode=="updated";
            StartupLog.Mark($"NOTICE {mode} scheduled requests={FeedCalls} open={_updateBar?.IsOpen} message={_updateBar?.Message}");
            if (FeedCalls!=(mode=="first"?2:0) || (_updateBar?.IsOpen==true)==updated || _aboutDialog!=null || _updateDownload!=null)
                throw new Exception("Unexpected check or notice");
            if(updated)return;
            var bar=_updateBar!;
            if (mode=="first") {
                var close=SourceElements(bar).OfType<Button>().Single(x=>x.Name=="CloseButton");
                SourceInvoke(close);await Task.Delay(320);
                SourceExpect(!bar.IsOpen,"notice dismissed");
                CheckUpdates(automatic:false);await Task.Delay(520);
                SourceExpect(bar.IsOpen && FeedCalls==4,"manual check opens the notice again");
                SourceInvoke(close);await Task.Delay(300);
                SourceExpect(!bar.IsOpen,"notice dismissed before exit");
            }else{
                SourceExpect(bar.IsOpen && _updateReport==null,"relaunch reminds without download permissions or new requests");
                var c=AppWindow.ClientSize;
                SourceInvoke((Button)bar.ActionButton);await Task.Delay(830);
                SourceExpect(!bar.IsOpen && _aboutDialog!=null && _updateOptions!=null && FeedCalls==2 &&
                    _updateReport?.HasUpdate==true && _confirmation==null && _updateDownload==null &&
                    !SourceElements(_updateOptions).OfType<CheckBox>().Any(),"view checks metadata, no toggle or download");
                await CaptureMenu("details",0,0,c.Width-2,c.Height-2,()=>{});
                _aboutDialog!.Hide();await Task.Delay(410);
            }
        }
        catch(Exception e) { StartupLog.Mark($"FAIL notice {e}");Environment.ExitCode=1; }
        finally {await ShutDownAsync();}
    }
}
