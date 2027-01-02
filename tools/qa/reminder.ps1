$ErrorActionPreference='Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {throw 'Hosted only'}
$dir="$pwd/artifacts/next"
$env:LUMAPLAYER_TEST_LANGUAGE='zh-CN'
[void](New-Item -ItemType Directory -Path "$dir/test-profile" -Force)
Set-Content "$dir/test-profile/updates.disabled" ""
foreach ($mode in 'first','offline','movie','restart','updated'){
  $env:LUMA_REMINDER=$mode
  if ($mode -eq 'offline') {
    (Get-Item "$dir/test-profile/update-check").LastWriteTimeUtc=[DateTime]::UtcNow.AddDays(-400)
    (Get-Item "$dir/test-profile/pending-updates.json").LastWriteTimeUtc=[DateTime]::UtcNow.AddDays(-400)
  }
  $params=@{FilePath="$dir/LumaPlayer.exe";WorkingDirectory=$dir;PassThru=$true}
  if($mode -eq 'movie'){$params.ArgumentList="$dir\Luma-test.mkv"}
  $app=Start-Process @params
  try{
      $done=$app.WaitForExit(18000)
      Get-Content "$env:LOCALAPPDATA/LumaPlayer/startup.txt" -Encoding UTF8
      if(Test-Path "$env:LOCALAPPDATA/LumaPlayer/last-error.txt"){Get-Content "$env:LOCALAPPDATA/LumaPlayer/last-error.txt" -Encoding UTF8}
      if(!$done -or $app.ExitCode -ne 0){ throw "Failed with $($app.ExitCode)" }
  }finally{
      if (!$app.HasExited){$app.Kill();$app.WaitForExit()}
      $app.Dispose()
  }
}
if(Test-Path "$dir/samples.txt"){Get-Content "$dir/samples.txt"|Where-Object {$_ -like "STRIP details *" -or $_ -like "STRIP film*"}}
