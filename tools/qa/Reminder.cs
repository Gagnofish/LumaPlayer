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
            if(mode=="movie") {
                SourceExpect(_playingView && _updateBar?.IsOpen==true && !_updateBar.IsLoaded && FeedCalls==0, "cached notice never covers the video");
                _player!.SetPaused(true);
                RevealControls(); await Task.Delay(550);
                var client=AppWindow.ClientSize;
                await CaptureMenu("film",0,0,client.Width,client.Height,()=>{});
                ToggleNowPlaying(); await Task.Delay(850);
                SourceExpect(!_playingView && _updateBar!.IsLoaded && _updateBar.IsOpen,"pending on return to Home");
                var origin=_updateBar!.TransformToVisual(_root).TransformPoint(new());
                var edge=_transport.TransformToVisual(_root).TransformPoint(new());
                SourceExpect(Math.Abs(edge.Y-origin.Y-_updateBar.ActualHeight)<2,"notice directly above transport");
                await CaptureMenu("filmHome",0,0,client.Width,client.Height,()=>{});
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
