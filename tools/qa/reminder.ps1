$ErrorActionPreference='Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {throw 'Hosted only'}
$dir="$pwd/artifacts/next"
$env:LUMAPLAYER_TEST_LANGUAGE='zh-CN'
[void](New-Item -ItemType Directory -Path "$dir/test-profile" -Force)
Set-Content "$dir/test-profile/updates.disabled" ""
foreach ($mode in 'first','restart','updated'){
  $env:LUMA_REMINDER=$mode
  $app=Start-Process -FilePath "$dir/LumaPlayer.exe" -WorkingDirectory $dir -PassThru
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
if(Test-Path "$dir/samples.txt"){Get-Content "$dir/samples.txt"|Where-Object {$_ -like "STRIP details *"}}
