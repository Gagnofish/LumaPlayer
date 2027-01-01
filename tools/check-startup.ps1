# Smoke-test both application entry points in a clean, extracted release.
param([Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference = 'Stop'
$target = Join-Path ([IO.Path]::GetTempPath()) ("Luma test " + [guid]::NewGuid().ToString('N'))
Expand-Archive -LiteralPath $Archive -DestinationPath $target
$log = Join-Path $env:LOCALAPPDATA 'LumaPlayer/startup.txt'
$previous = $env:LUMAPLAYER_DIAGNOSTICS
try {
    $env:LUMAPLAYER_DIAGNOSTICS = '1'
    foreach ($app in 'LumaPlayer-Compat.exe','LumaPlayer.exe') {
        $since = Get-Date
        $proc = Start-Process -PassThru -FilePath (Join-Path $target $app) -WorkingDirectory $target
        try {
            $loaded = $false
            for ($i = 0; $i -lt 80; $i++) {
                Start-Sleep -Milliseconds 500
                $proc.Refresh()
                if ($proc.HasExited) { throw ('{0} quit early, exit code 0x{1:X8}' -f $app, $proc.ExitCode) }
                if ((Test-Path $log) -and (Get-Item $log).LastWriteTime -ge $since -and
                    (Get-Content $log -Encoding UTF8 -Raw).Contains('窗口已加载') -and
                    $proc.MainWindowHandle -ne 0 -and $proc.Responding) {
                    $loaded = $true
                    break
                }
            }
            if (!$loaded) { throw "$app did not show a responsive main window" }
            Start-Sleep 2
            if (!$proc.CloseMainWindow() -or !$proc.WaitForExit(10000) -or $proc.ExitCode -ne 0) {
                throw "$app failed clean shutdown"
            }
            Write-Host "PASS $app startup, main window and shutdown"
        } catch {
            if (Test-Path $log) { Get-Content $log -Encoding UTF8 }
            throw
        } finally {
            if (!$proc.HasExited) { $proc.Kill() }
            $proc.Dispose()
        }
    }
} finally {
    $env:LUMAPLAYER_DIAGNOSTICS = $previous
    Remove-Item -LiteralPath $target -Recurse -Force
}
