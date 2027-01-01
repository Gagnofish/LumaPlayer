@echo off
setlocal DisableDelayedExpansion
set "LUMA_DIAG_DIR=%~dp0"
set "LUMAPLAYER_DIAGNOSTICS=1"
echo LumaPlayer offline startup check. No upload. This can take 10 seconds.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
 "$ErrorActionPreference='Stop'; $dir=$env:LUMA_DIAG_DIR; $log=Join-Path $env:LOCALAPPDATA 'LumaPlayer';" ^
 "$report=New-Object Text.StringBuilder; function Note([string]$s){" ^
 "  if($env:USERNAME){$s=$s -replace ('(?<!\w)'+[regex]::Escape($env:USERNAME)+'(?!\w)'),'[user]'};" ^
 "  [void]$report.AppendLine($s); Write-Host $s" ^
 "}" ^
 "function CheckEvent($start,$proc,$name) {" ^
 "  $query='*[System[Provider[@Name=''Application Error''] and (EventID=1000)] and EventData[Data[@Name=''AppName'']=''{0}'']]' -f $name;" ^
 "  try { foreach($event in (Get-WinEvent -LogName Application -FilterXPath $query -MaxEvents 5 -ErrorAction Stop)) {" ^
 "    if($event.TimeCreated -lt $start){continue}; $data=@{};" ^
 "    foreach($d in ([xml]$event.ToXml()).Event.EventData.Data){ $data[$d.Name]=$d.InnerText }" ^
 "    if($data.AppName -ne $name -or [int]$data.ProcessId -ne $proc.Id){continue};" ^
 "    $module=$data.ModuleName; if($module -notmatch '^[\w.-]+\.(dll|exe)$'){$module='unknown'};" ^
 "    if($data.ExceptionCode -match '^(0x)?[0-9a-f]{8}$'){Note ('Event 1000: '+$data.ExceptionCode+' in '+$module);return}" ^
 "  }}catch{}; Note 'No matching Application Error event found or readable.'" ^
 "}" ^
 "function CheckError($start) {" ^
 "  $stages=Join-Path $log 'startup.txt'; if([IO.File]::GetLastWriteTime($stages) -ge $start){" ^
 "    $count=@(Get-Content -LiteralPath $stages -Encoding UTF8 -TotalCount 32).Count; Note ('Managed startup markers reached: '+$count);" ^
 "  }" ^
 "  $file=Join-Path $log 'last-error.txt'; if(-not [IO.File]::Exists($file)){Note 'No last-error.txt.';return};" ^
 "  if([IO.File]::GetLastWriteTime($file) -lt $start){Note 'Older last-error.txt ignored.';return};" ^
 "  $text=(Get-Content -LiteralPath $file -Encoding UTF8 -TotalCount 32) -join ' ';" ^
 "  $pattern='\b(0x[0-9A-Fa-f]{8}|(?:System|Microsoft|WinRT|LumaPlayer|Luma)\.[\w.]+Exception|(?:LumaPlayer|Luma\.Compat)\.[\w.]+(?=\())\b';" ^
 "  $tokens=[regex]::Matches($text,$pattern) | ForEach-Object {$_.Value} | Select-Object -Unique -First 10;" ^
 "  Note ('New last-error.txt (types and codes only): '+($tokens -join ' '));" ^
 "}" ^
 "try {" ^
 "  $arch=$env:PROCESSOR_ARCHITECTURE; if($env:PROCESSOR_ARCHITEW6432){$arch=$env:PROCESSOR_ARCHITEW6432};" ^
 "  Note ('Windows '+[Environment]::OSVersion.Version+' / '+$arch);" ^
 "  $name='LumaPlayer.exe'; if(-not [IO.File]::Exists((Join-Path $dir $name))){$name='LumaPlayer-Compat.exe'};" ^
 "  $exe=Join-Path $dir $name; if(-not [IO.File]::Exists($exe)){Note 'Place Diagnose.cmd next to LumaPlayer.exe or LumaPlayer-Compat.exe in the extracted folder.';return};" ^
 "  $version=(Get-Item -LiteralPath $exe).VersionInfo.FileVersion; Note ('Version: '+$version);" ^
 "  if(-not $version){Note 'Invalid app file. Extract the complete ZIP into a new empty folder.';return};" ^
 "  $size=(Get-Item -LiteralPath $exe).Length; Note ('Starting '+$name+' ('+$size+' bytes)');" ^
 "  if($name -eq 'LumaPlayer.exe' -and $size -lt 10MB){" ^
 "    $required='hostfxr.dll','hostpolicy.dll','coreclr.dll','LumaPlayer.runtimeconfig.json','LumaPlayer.dll','Luma.Core.dll','Microsoft.ui.xaml.dll','Microsoft.WinUI.dll','Microsoft.WindowsAppRuntime.dll','Assets\Luma.ico';" ^
 "    if(-not [IO.File]::Exists((Join-Path $dir 'LumaPlayer.pri'))){$required+='resources.pri'};" ^
 "    $missing=$required | Where-Object {-not [IO.File]::Exists((Join-Path $dir $_))};" ^
 "    if($missing){Note ('Missing: '+($missing -join ', ')); Note 'Extract the full WinUI ZIP to a new folder, or use LumaPlayer-Compat.exe.';return};" ^
 "    foreach($part in 'LumaPlayer.dll','Luma.Core.dll','LumaPlayer-Compat.exe'){" ^
 "      $file=Join-Path $dir $part; if([IO.File]::Exists($file) -and (Get-Item -LiteralPath $file).VersionInfo.FileVersion -ne $version){" ^
 "        Note ('Damaged or mismatched file: '+$part+'. Extract to a new empty folder.');return" ^
 "      }" ^
 "    }; Note 'Core WinUI and .NET files present.';" ^
 "  }" ^
 "  if($name -eq 'LumaPlayer-Compat.exe'){[void][IO.Directory]::CreateDirectory($log);$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $log 'bundle-debug'};" ^
 "  $start=Get-Date; $proc=Start-Process -FilePath $exe -WorkingDirectory $dir -PassThru; $handle=$proc.Handle;" ^
 "  if($proc.WaitForExit(9000)){" ^
 "    $code='0x{0:X8}' -f $proc.ExitCode; Note ('Exit code: '+$code);" ^
 "    switch($code){" ^
 "      '0x00000000' {Note 'Closed normally or returned without opening a window.'}" ^
 "      '0xC0000135' {Note 'A required DLL was not found. Extract all files to a new folder.'}" ^
 "      '0xC000007B' {Note 'Invalid binary or mixed architectures. Use a fresh x64 package.'}" ^
 "      '0xC000027B' {Note 'Windows UI runtime exception. Try the compatibility build.'}" ^
 "      '0xE0434352' {Note '.NET exception. Check the exception type below.'}" ^
 "      default {Note 'Startup failed. Try the compatibility build in a clean local folder.'}" ^
 "    }; Start-Sleep -Milliseconds 1000; CheckEvent $start $proc $name;" ^
 "  }else{" ^
 "    $proc.Refresh(); if($proc.MainWindowHandle -eq 0){Note 'Still running without a visible window after 9 s. Try the compatibility build.'}" ^
 "    else{Note ('Window detected. Responding: '+$proc.Responding+'. Check for a dialog.')}" ^
 "  }; CheckError $start;" ^
 "}catch{" ^
 "  $e=$_.Exception.GetBaseException(); Note ('Launch or inspection error: {0} 0x{1:X8}' -f $e.GetType().Name,$e.HResult);" ^
 "  if($e -is [ComponentModel.Win32Exception]){Note ('Win32 error: '+$e.NativeErrorCode)};" ^
 "  Note 'Check file permissions and Windows Security protection history. Keep security settings enabled.';" ^
 "}finally{" ^
 "  try{[void][IO.Directory]::CreateDirectory($log); [IO.File]::WriteAllText((Join-Path $log 'diagnostics.txt'),$report.ToString(),[Text.Encoding]::UTF8)}" ^
 "  catch{Write-Host 'Cannot save diagnostics.txt. Check local profile permissions.';exit 1}" ^
 "}"
if errorlevel 1 (
  echo Check Windows PowerShell availability or permissions.
) else (
  echo Saved locally to %%LOCALAPPDATA%%\LumaPlayer\diagnostics.txt
)
pause
