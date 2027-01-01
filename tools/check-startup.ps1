# Verify that both supported display languages start and close the installed WinUI app.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$target = (Get-Item -LiteralPath $Folder).FullName
$log = Join-Path $env:LOCALAPPDATA 'LumaPlayer/startup.txt'
$previous = $env:LUMAPLAYER_DIAGNOSTICS
$previousLanguage = $env:LUMAPLAYER_TEST_LANGUAGE
$app = 'LumaPlayer.exe'

function Save-HomePreview([int]$ProcessId) {
    if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
        $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { return }

    # Use Windows PowerShell for the full-framework UI Automation assemblies.
    # Bound the lifetime of PrintWindow and UIA if a desktop provider hangs.
    $helper = $null
    try {
        $shell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        $script = Join-Path $PSScriptRoot 'check-ui.ps1'
        $helper = Start-Process -PassThru -NoNewWindow -FilePath $shell -ArgumentList @(
            '-NoProfile', '-NonInteractive', '-File', ('"{0}"' -f $script), '-ProcessId', $ProcessId
        )
        if (!$helper.WaitForExit(20000)) {
            $helper.Kill()
            Write-Warning 'Timed out waiting for the hosted desktop to return a home preview.'
        } elseif ($helper.ExitCode -ne 0) {
            Write-Warning 'The hosted desktop could not provide a complete UI preview.'
        }
    } catch {
        Write-Warning "Home preview unavailable. $_"
    } finally {
        if ($null -ne $helper) { $helper.Dispose() }
    }
}

try {
    $env:LUMAPLAYER_DIAGNOSTICS = '1'
    foreach ($language in 'en-US', 'zh-CN') {
        $env:LUMAPLAYER_TEST_LANGUAGE = $language
        $since = Get-Date
        $proc = Start-Process -PassThru -FilePath (Join-Path $target $app) -WorkingDirectory $target
        try {
            $loaded = $false
            for ($i = 0; $i -lt 80; $i++) {
                Start-Sleep -Milliseconds 500
                $proc.Refresh()
                if ($proc.HasExited) { throw ('{0} quit early, exit code 0x{1:X8}' -f $app, $proc.ExitCode) }
                if (!(Test-Path $log) -or (Get-Item $log).LastWriteTime -lt $since) { continue }
                $stages = Get-Content $log -Encoding UTF8 -Raw
                if ($stages -and $stages.Contains('WinUI 窗口已加载') -and
                    $proc.MainWindowHandle -ne 0 -and $proc.Responding) {
                    $loaded = $true
                    break
                }
            }
            if (!$loaded) { throw "$app ($language) did not show a responsive main window" }
            if (!$stages.Contains("Display language: $language")) {
                throw "Expected $app to use $language."
            }
            if ($stages -notmatch '(?s)WinUI 应用已创建.*正在加载 WinUI 控件资源.*正在创建 WinUI 窗口.*WinUI 窗口已加载') {
                throw 'WinUI did not complete the expected application, resources and window startup sequence.'
            }
            Write-Host "PASS WinUI startup order and initial layout ($language)"
            Start-Sleep 2
            Save-HomePreview -ProcessId $proc.Id
            if (!$proc.CloseMainWindow() -or !$proc.WaitForExit(10000) -or $proc.ExitCode -ne 0) {
                throw "$app ($language) failed clean shutdown"
            }
            Write-Host "PASS $app startup, main window and shutdown ($language)"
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
    $env:LUMAPLAYER_TEST_LANGUAGE = $previousLanguage
}
