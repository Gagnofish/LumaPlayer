# Run in Windows PowerShell on an interactive desktop with libmpv already installed.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$folder = (Resolve-Path -LiteralPath $Folder).Path
foreach ($name in 'LumaPlayer.exe','Luma-test.mkv') {
    if (!(Test-Path -LiteralPath (Join-Path $folder $name))) { throw "Missing $name" }
}
$diagnostics = $env:LUMAPLAYER_DIAGNOSTICS
$playback = $env:LUMAPLAYER_CHECK_PLAYBACK
$player = $null
function Find-Transport([string]$Label, [int]$TimeoutSeconds) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::NameProperty, "$Label  空格")
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        Start-Sleep -Milliseconds 100
        $player.Refresh()
        if ($player.HasExited) { throw "Player closed with code $($player.ExitCode)" }
        if ($player.MainWindowTitle -eq 'Luma 播放器') { throw 'Player reported an error. See last-error.txt.' }
        if (!$player.MainWindowHandle) { continue }
        $root = [Windows.Automation.AutomationElement]::FromHandle($player.MainWindowHandle)
        if (!$root -or $root.Current.ProcessId -ne $player.Id) { continue }
        $button = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($button -and $button.Current.IsEnabled) { return $button }
    }
    throw "Timed out waiting for $Label"
}
try {
    $env:LUMAPLAYER_DIAGNOSTICS = '1'
    $env:LUMAPLAYER_CHECK_PLAYBACK = '1'
    $player = Start-Process -FilePath (Join-Path $folder 'LumaPlayer.exe') -WorkingDirectory $folder -PassThru
    $pause = Find-Transport '暂停' 20
    $pause.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $play = Find-Transport '播放' 5
    $play.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Find-Transport '暂停' 5
    Write-Host 'PASS mpv sample playback, pause and resume'
    $null = Find-Transport '重新播放' 35
    Write-Host 'PASS end-of-file icon and command'
    if (!$player.CloseMainWindow() -or !$player.WaitForExit(10000) -or $player.ExitCode -ne 0) {
        throw 'Player did not shut down cleanly.'
    }
    Write-Host 'PASS player shutdown'
} finally {
    $env:LUMAPLAYER_DIAGNOSTICS = $diagnostics
    $env:LUMAPLAYER_CHECK_PLAYBACK = $playback
    if ($null -ne $player) {
        if (!$player.HasExited) { [void]$player.CloseMainWindow() }
        $player.Dispose()
    }
}
