# Windows PowerShell, interactive desktop. Use -Home to skip libmpv and the test clip.
param([Parameter(Mandatory)][string]$Folder, [Alias('Home')][switch]$HomeOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$folder = (Resolve-Path -LiteralPath $Folder).Path
$app = Join-Path $folder 'LumaPlayer.exe'
if (!(Test-Path -LiteralPath $app -PathType Leaf)) { throw 'Missing LumaPlayer.exe' }
if (!$HomeOnly -and !(Test-Path -LiteralPath (Join-Path $folder 'Luma-test.mkv') -PathType Leaf)) {
    throw 'Missing Luma-test.mkv'
}

$scope = [Windows.Automation.TreeScope]::Descendants
$element = [Windows.Automation.AutomationElement]
function Find-PlayerControl([string[]]$values, $property = $element::AutomationIdProperty, $seconds = 5) {
    $conditions = foreach ($name in $values) {
        [Windows.Automation.PropertyCondition]::new($property, $name)
    }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) {
        Start-Sleep -Milliseconds 80
        $player.Refresh()
        if ($player.HasExited) { throw "Player quit with code $($player.ExitCode)" }
        if ($player.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        $window = $element::FromHandle($player.MainWindowHandle)
        if (!$window -or $window.Current.ProcessId -ne $player.Id) { continue }
        foreach ($condition in $conditions) {
            $control = $window.FindFirst($scope, $condition)
            if ($control -and !$control.Current.BoundingRectangle.IsEmpty) { return $control }
        }
    }
    throw "Timed out waiting for $values"
}

function Invoke-PlayerButton($button) {
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Get-Center($control) {
    $bounds = $control.Current.BoundingRectangle
    if ($bounds.IsEmpty -or $bounds.Width -le 0 -or $bounds.Height -le 0) {
        throw "Invalid bounds for $($control.Current.AutomationId)"
    }
    [pscustomobject]@{ X = $bounds.X + $bounds.Width / 2; Y = $bounds.Y + $bounds.Height / 2 }
}

function Confirm-Volume([int]$level, [string[]]$actions) {
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 100
        if ($range.Current.Value -eq $level -and $value.Current.Name -eq "$level" -and $mute.Current.Name -in $actions) {
            Write-Host "PASS volume $level, button $($mute.Current.Name)"
            return
        }
    }
    throw "Unexpected volume: slider $($range.Current.Value), label $($value.Current.Name), button $($mute.Current.Name)"
}

$diagnostics = $env:LUMAPLAYER_DIAGNOSTICS
$playback = $env:LUMAPLAYER_CHECK_PLAYBACK
$player = $null
try {
    $env:LUMAPLAYER_DIAGNOSTICS = '1'
    $env:LUMAPLAYER_CHECK_PLAYBACK = if ($HomeOnly) { '0' } else { '1' }
    $player = Start-Process -FilePath $app -WorkingDirectory $folder -PassThru
    if (!$HomeOnly) {
        Invoke-PlayerButton (Find-PlayerControl @('Pause  Space','暂停  空格') $element::NameProperty 20)
        $null = Find-PlayerControl @('Play  Space','播放  空格') $element::NameProperty
    }
    $volume = Find-PlayerControl 'TransportVolume' -seconds 20
    $more = Find-PlayerControl 'TransportMore'
    $anchor = Get-Center $volume
    $buttons = @('TransportVolume', 'TransportFullscreen', 'TransportMini', 'TransportMore')
    if (!$HomeOnly) { $buttons = @('TransportCaptions') + $buttons }
    $previous = $null
    foreach ($id in $buttons) {
        $point = Get-Center (Find-PlayerControl $id)
        Write-Host "$id center ($($point.X), $($point.Y))"
        if ([Math]::Abs($point.Y - $anchor.Y) -gt 1) { throw "$id is off the transport centerline" }
        if ($previous -and $point.X -le $previous.X) { throw "Unexpected button order at $id" }
        $previous = $point
    }

    Invoke-PlayerButton $volume
    $slider = Find-PlayerControl 'VolumeSlider'
    $mute = Find-PlayerControl 'VolumeMute'
    Start-Sleep -Milliseconds 350
    $button = Get-Center $mute
    $track = Get-Center $slider
    # WinUI may expose the actual thumb in the raw UI Automation tree.
    $thumb = $slider.FindFirst($scope, [Windows.Automation.PropertyCondition]::new(
        $element::ControlTypeProperty, [Windows.Automation.ControlType]::Thumb))
    if ($thumb -and !$thumb.Current.BoundingRectangle.IsEmpty) { $track = Get-Center $thumb }
    Write-Host "Mute ($($button.X), $($button.Y)), slider ($($track.X), $($track.Y))"
    if ($button.X -ge $track.X -or $button.Y -ge $anchor.Y -or [Math]::Abs($track.Y - $button.Y) -gt 1) {
        throw 'Volume popup controls are misplaced or vertically misaligned'
    }
    Write-Host 'PASS volume popup and transport alignment'

    $value = Find-PlayerControl 'VolumeValue'
    $range = $slider.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
    $muteLabels = 'Mute', '静音'
    Confirm-Volume 100 $muteLabels
    $range.SetValue(30)
    Confirm-Volume 30 $muteLabels
    Invoke-PlayerButton $mute
    Confirm-Volume 30 @('Unmute', '取消静音')
    Invoke-PlayerButton $mute
    Confirm-Volume 30 $muteLabels
    Invoke-PlayerButton $more
    $menu = Find-PlayerControl 'MenuFlyout' $element::ClassNameProperty
    $labels = foreach ($item in $menu.FindAll($scope, [Windows.Automation.Condition]::TrueCondition)) {
        if ($item.Current.ClassName -in 'MenuFlyoutItem','MenuFlyoutSubItem') { $item.Current.Name }
    }
    $expected = if ($HomeOnly) { 'Open file', '打开文件' } else { 'Video settings', '视频设置' }
    if (!($labels | Where-Object { $_ -in $expected }) -or $labels -match 'Clipchamp|进行编辑') {
        throw "Unexpected overflow menu: $labels"
    }
    Write-Host "PASS overflow menu: $labels"
    if (!$player.CloseMainWindow() -or !$player.WaitForExit(10000) -or $player.ExitCode -ne 0) {
        throw 'Player did not shut down cleanly'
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
