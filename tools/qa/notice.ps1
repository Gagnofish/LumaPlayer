$ErrorActionPreference="Stop"
if($env:RUNNER_ENVIRONMENT -ne 'github-hosted'){throw 'Hosted only'}
if (!(Test-Path artifacts/next/LumaPlayer.exe)){
    Copy-Item tools/qa/Strips.cs src/LumaPlayer/Strips.cs
    Copy-Item tools/qa/Notice.cs src/LumaPlayer/Notice.cs
    $f="src/LumaPlayer/PlayerWindow.cs"
    Set-Content $f ((Get-Content $f -Raw).Replace('else StartUpdateCheck();','else await CheckNoticeAsync();'))
    $f="src/LumaPlayer/Updates.cs"
    Set-Content $f ((Get-Content $f -Raw).Replace('new(typeof(PlayerWindow).Assembly.GetName().Version!);','new(new Version("0.2.28"),Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString()),new HttpClient(new NoticeFeed()));'))
    $f="src/Luma.Core/UiText.cs"
    Set-Content $f ((Get-Content $f -Raw).Replace('if (StartupLog.Diagnostic && test is','if (test is'))
    exit
}
$dir="$pwd/artifacts/next"
Copy-Item native/win-x64/libmpv-2.dll $dir
Copy-Item tools/qa/clip.mkv "$dir/Luma-test.mkv"
$env:LUMAPLAYER_TEST_LANGUAGE='zh-CN'
Write-Output "VERSION next"
foreach ($mode in 'home','movie') {
    $params=@{FilePath="$dir/LumaPlayer.exe";WorkingDirectory=$dir;PassThru=$true}
    if($mode -eq 'movie'){$params.ArgumentList="$dir\Luma-test.mkv"}
    $app=Start-Process @params
    try{
        $done=$app.WaitForExit(35000)
        Get-Content "$env:LOCALAPPDATA/LumaPlayer/startup.txt" -Encoding UTF8
        if(Test-Path "$env:LOCALAPPDATA/LumaPlayer/last-error.txt"){Get-Content "$env:LOCALAPPDATA/LumaPlayer/last-error.txt" -Encoding UTF8}
        if(!$done -or $app.ExitCode -ne 0){throw "Failed with $($app.ExitCode)"}
    }finally{
        if(!$app.HasExited){$app.Kill();$app.WaitForExit()}
        $app.Dispose()
    }
}
if(Test-Path "$dir/samples.txt"){Get-Content "$dir/samples.txt"}
