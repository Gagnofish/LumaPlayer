using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO.Compression;

namespace LumaPlayer;
internal sealed partial class PlayerWindow
{
    // Record only rectangles of our own synthetic test UI on the disposable runner.
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h,nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,int[] spec,uint flags,out nint bits,nint sec,uint os);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint bmp);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint m,int x,int y,int w,int h,nint s,int sx,int sy,uint rop);
    private Task CaptureMenu(string name,int x,int y,int w,int h,Action action)
    {
        var pt=new System.Drawing.Point(x,y);
        if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted" || !ClientToScreen(_hwnd,ref pt) ||
            x<0 || y<0 || x+w>AppWindow.ClientSize.Width || y+h>AppWindow.ClientSize.Height) throw new Exception("Wrong viewport");
        var signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock=new Stopwatch();
        var job=Task.Run(()=>{
            var saved=new List<(long t,byte[] data)>();
            var src=GetDC(0);var mem=CreateCompatibleDC(src);
            var dib=CreateDIBSection(src,new int[]{40,w,-h,0x200001,0,0,0,0,0,0,0},0,out var bits,0,0);
            var prev=SelectObject(mem,dib);
            try{
                do{
                    if(GetForegroundWindow()!=_hwnd || !BitBlt(mem,0,0,w,h,src,pt.X,pt.Y,0x40CC0020))break;
                    GdiFlush();
                    var t=clock.ElapsedMilliseconds;
                    var data=new byte[w*h*4];Marshal.Copy(bits,data,0,data.Length);
                    if(saved.Count==0 || !data.AsSpan().SequenceEqual(saved[^1].data))saved.Add((t,data));
                    signal.TrySetResult();
                    Thread.Sleep(2);
                }while(name.StartsWith("change") && clock.ElapsedMilliseconds<930);
            } finally {
                signal.TrySetResult();SelectObject(mem,prev);DeleteObject(dib);DeleteDC(mem);ReleaseDC(0,src);
            }
            using var file=File.AppendText("samples.txt");
            foreach(var frame in saved) {
                using var raw=new MemoryStream();
                using(var z=new ZLibStream(raw,CompressionLevel.Fastest,true))z.Write(frame.data);
                var str=Convert.ToBase64String(raw.ToArray());
                for(int i=0;i<str.Length;i+=4000)
                    file.WriteLine($"STRIP {name} {x} {y} {w} {h} {frame.t} {str.Substring(i,Math.Min(str.Length-i,4000))}");
            }
        });
        async Task Start(){
            await signal.Task;
            clock.Start();action();
            await job;
        }
        return Start();
    }
}
