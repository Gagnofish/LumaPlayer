param([string]$version)
$ErrorActionPreference='Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {throw 'Hosted only'}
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
$old=[MotionTest]::Current()
[void][MotionTest]::Animate(1)
$dir="$pwd/artifacts/$version"
Copy-Item native/win-x64/libmpv-2.dll $dir
Copy-Item tools/qa/blue.mkv "$dir/Blue.mkv"
Copy-Item tools/qa/clip.mkv "$dir/Luma-test.mkv"
$env:LUMAPLAYER_TEST_LANGUAGE='zh-CN'
$env:LUMAPLAYER_CHECK_PLAYBACK='1'
$app=Start-Process -FilePath "$dir/LumaPlayer.exe" -ArgumentList "$dir\Luma-test.mkv" -WorkingDirectory $dir -PassThru
try {
    $done=$app.WaitForExit(75000)
    Write-Host "VERSION $version"
    Get-Content "$env:LOCALAPPDATA/LumaPlayer/startup.txt" -Encoding UTF8
    if(Test-Path "$env:LOCALAPPDATA/LumaPlayer/last-error.txt"){Get-Content "$env:LOCALAPPDATA/LumaPlayer/last-error.txt" -Encoding UTF8}
    if (Test-Path "$dir/samples.txt"){Get-Content "$dir/samples.txt"}
    if(!$done -or $app.ExitCode -ne 0){ throw "Failed with $($app.ExitCode)" }
}finally{
    if (!$app.HasExited){$app.Kill();$app.WaitForExit()}
    $app.Dispose()
    [void][MotionTest]::Animate($old)
}
