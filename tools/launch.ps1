param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_RUN_ID -notmatch '^\d+$') {
    throw 'Input testing requires a disposable GitHub-hosted Windows runner.'
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class MotionTest {
 [DllImport("user32",EntryPoint="SystemParametersInfoW")] static extern bool Get(uint action,uint opt,out int value,uint flags);
 [DllImport("user32",EntryPoint="SystemParametersInfoW")] static extern bool Set(uint action,uint opt,IntPtr value,uint flags);
 public static int Current(){
   int value;
   if(!Get(0x1042,0,out value,0))throw new Exception("Cannot query client area animation.");
   return value;
 }
 public static bool Animate(int value){return Set(0x1043,0,new IntPtr(value),2);}
}
'@
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Diagnostics;
public static class Record {
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int x,y,w,h; }
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Point p);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr h,IntPtr after,string cls,string title);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr current);
    public static void Capture(Process p,string dir) {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        Directory.CreateDirectory(dir);
        IntPtr window; int pid;
        var sw=Stopwatch.StartNew();
        do{
           if(p.HasExited||sw.ElapsedMilliseconds>10000)throw new Exception("No foreground app");
           Thread.Sleep(2);
           window=GetForegroundWindow();
           GetWindowThreadProcessId(window,out pid);
        }while(pid!=p.Id || !IsWindowVisible(window));
        Rect box; GetClientRect(window, out box);
        var pt=new Point();ClientToScreen(window,ref pt);
        int w=box.w,h=box.h;
        Console.WriteLine("Window {0}x{1} at {2}, t={3}",w,h,pt,sw.ElapsedMilliseconds);
        var bitmaps=new Dictionary<int,Bitmap>();
        var data=new List<string>();
        using(var image=new Bitmap(w,h,PixelFormat.Format24bppRgb))
        using(var g=Graphics.FromImage(image)) {
          sw.Restart();
          while(sw.ElapsedMilliseconds<2400){
            if(GetForegroundWindow()!=window || p.HasExited) break;
            var handle=FindWindowEx(window,IntPtr.Zero,"STATIC",null);
            Rect host;GetClientRect(handle,out host);
            g.CopyFromScreen(pt,new Point(),image.Size);
            var t=(int)sw.ElapsedMilliseconds;
            int bright=0;
            for(int x=0;x<17;x++)for(int y=0;y<9;y++){
                Color c=image.GetPixel((x+2)*w/21,(y+2)*h/13);
                if(c.R>175 && c.G>175 && c.B>175) bright++;
            }
            string row=String.Format("{0} {1}x{2} {3} {4} {5:X6} {6:X6} {7:X6} {8:X6} {9:X6} {10:X6}",t,host.w,host.h,IsWindowVisible(handle)?1:0,bright,image.GetPixel(w/4,h/2).ToArgb()&0xffffff,image.GetPixel(w/2,h/2).ToArgb()&0xffffff,image.GetPixel(3*w/4,h/2).ToArgb()&0xffffff,image.GetPixel(w/4,h/5).ToArgb()&0xffffff,image.GetPixel(w/8,h/3).ToArgb()&0xffffff,image.GetPixel(w/4,h-32).ToArgb()&0xffffff);
            data.Add(row);
            if(t<1850||bright>2||bitmaps.Count==0||t%180<15)
                bitmaps[t]=new Bitmap(image,w/2,h/2);
            Thread.Sleep(1);
          }
        }
        File.WriteAllLines(Path.Combine(dir,"frames.txt"),data);
        foreach(var entry in bitmaps){
          entry.Value.Save(Path.Combine(dir,entry.Key.ToString("D4")+".png"),ImageFormat.Png);
          entry.Value.Dispose();
        }
        Console.WriteLine("Frames {0} saved {1}, app title {2}",data.Count,bitmaps.Count,p.MainWindowTitle);
    }
}
'@
$old=[MotionTest]::Current()
try {
    $dst="$env:LOCALAPPDATA/LumaPlayer"
    New-Item -ItemType Directory -Force $dst | Out-Null
    foreach ($i in 1,2,3,4,5,6){
        $animated=if ($i -in 3,4) {0} else {1}
        [void][MotionTest]::Animate($animated)
        $theme=if($i -in 2,4,6){'Light'}else{'Dark'}
        @{Theme=$theme;UseSystemAccent=$true} |ConvertTo-Json | Set-Content -Encoding UTF8 "$dst/library.json"
        $order=if($i%2 -eq 1){@('before','after')}else{@('after','before')}
        foreach ($version in $order) {
        $target=if($version -eq 'before'){"$pwd/artifacts/before"}else{$Folder}
        if($i -in 5,6){
           $recent=@{Path=(Get-Item "$PSScriptRoot/launch.mkv").FullName;LastPlayed=[datetime]::UtcNow.ToString("o");Position=6.0;Duration=12.0}
           ConvertTo-Json -InputObject @($recent) | Set-Content -Encoding UTF8 "$dst/history.json"
        }else{'[]' | Set-Content -Encoding UTF8 "$dst/history.json"}
        Write-Host "GROUP $version $i"
        Write-Host "Test $i theme $theme animation" ([MotionTest]::Current())
        $p=Start-Process "$target/LumaPlayer.exe" -ArgumentList "$PSScriptRoot/launch.mkv" -WorkingDirectory $target -PassThru
        try{
            [Record]::Capture($p,"$pwd/artifacts/startup/$version/$i")
            $all="$pwd/artifacts/startup/$version/$i"
            $last=-100
            Get-Content "$all/frames.txt" | ForEach-Object {
               Write-Host "FRAME$i $_"
               $data=$_ -split ' '
               $time=[int]$data[0]
               $path=Join-Path $all ('{0:0000}.png' -f $time)
               if((Test-Path $path) -and ($time-$last -ge 74 -or ($time -ge 280 -and $time -lt 1300) -or $data[2] -ne $vis -or $data[4] -ne $color -or [int]$data[3] -gt 100)){
                  $bytes=[Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
                  for ($n=0; $n -lt $bytes.Length; $n+=3800) {
                      Write-Host "STILL $i-$time" $bytes.Substring($n,[Math]::Min(3800,$bytes.Length-$n))
                  }
                  $last=$time
                  $vis=$data[2]; $color=$data[4]
               }
            }
            Get-Content "$dst/startup.txt" -Encoding UTF8
            if(Test-Path "$dst/last-error.txt"){Get-Content "$dst/last-error.txt" -Encoding UTF8;throw 'WinUI error'}
        }finally{
            if(!$p.HasExited){$null=$p.CloseMainWindow();if(!$p.WaitForExit(5000)){$p.Kill()}}
        }
        }
    }
}finally{[void][MotionTest]::Animate($old)}
