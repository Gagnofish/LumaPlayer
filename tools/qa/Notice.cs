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
            if (req.RequestUri?.AbsolutePath!="/repos/Gagnofish/LumaPlayer/releases/latest")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var app=new { tag_name="v0.2.29", draft=false,prerelease=false,assets=new[]{new {
                name="LumaPlayer-Setup-x64.exe", state="uploaded",size=1000000,
                digest="sha256:"+new string('b',64),
                browser_download_url="https://github.com/Gagnofish/LumaPlayer/releases/download/v0.2.29/LumaPlayer-Setup-x64.exe"
            }}};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(JsonSerializer.Serialize(app))});
        }
    }

    private async Task CheckNoticeAsync()
    {
        if(Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted")return;
        var mode=_startupFiles.Length==0?"home":"movie";
        try
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            StartUpdateCheck();
            for(int i=0;i<150 && _updateBar?.IsOpen!=true;i++) await Task.Delay(60);
            StartupLog.Mark($"NOTICE {mode} appeared {clock.ElapsedMilliseconds}ms, play={_playingView} rows={_home.RowDefinitions.Count}");
            if(_updateBar?.IsOpen!=true || _aboutDialog!=null)throw new Exception("Expected automatic message without a dialog.");
            if(_playingView) {
                if(_updateBar.IsLoaded) throw new Exception("Message should stay off video");
                _player?.SetPaused(true);await Task.Delay(100);
                ToggleNowPlaying();
            }
            await Task.Delay(1100);
            var bar=_updateBar;
            var c=AppWindow.ClientSize;
            var pt=bar.TransformToVisual(_root).TransformPoint(new());
            var scale=_root.XamlRoot.RasterizationScale;
            int x=(int)(pt.X*scale), y=(int)(pt.Y*scale);
            int w=(int)(bar.ActualWidth*scale), h=(int)(bar.ActualHeight*scale);
            StartupLog.Mark($"NOTICE {mode} row={Grid.GetRow(bar)} rows={_home.RowDefinitions.Count} origin={x},{y} dim={w}x{h} client={c.Width}x{c.Height} {bar.Message}");
            await CaptureMenu(mode+"Full",0,0,c.Width,c.Height,()=>{});
            if(w>0&&h>0&&x>=0&&y>=0)
                await CaptureMenu(mode+"Bar",x,y,Math.Min(w,c.Width-x),Math.Min(h,c.Height-y),()=>{});
            if(Grid.GetRow(bar)!=2 || _home.RowDefinitions.Count!=3 || h<20 || Math.Abs(y+h-(c.Height-_transport.ActualHeight*scale))>2)
                throw new Exception("Update bar does not sit directly above the transport.");
            if(bar.ActionButton is not Button b)throw new Exception("Missing View updates button");
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(b)!;
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(720);
            StartupLog.Mark($"NOTICE {mode} after click title={_aboutDialog?.Title} open={bar.IsOpen} active={_updateOptions!=null} downloading={_updateDownload!=null}");
            if(_aboutDialog==null || _updateDownload!=null)throw new Exception("Expected only the updates page.");
            if(mode=="home")await CaptureMenu("details",0,0,c.Width,c.Height,()=>{});
            _aboutDialog.Hide();await Task.Delay(300);
        }
        catch(Exception e) { StartupLog.Mark($"FAIL notice {e}");Environment.ExitCode=1; }
        finally {await ShutDownAsync();}
    }
}
