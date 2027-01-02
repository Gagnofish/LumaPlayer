# Run in Windows PowerShell on an interactive desktop with libmpv already installed.
# Optional: run once with -CheckChrome Windowed and once with -CheckChrome FullScreen.
# Leave the player in front and the pointer still, away from the transport.
param(
    [Parameter(Mandatory)][string]$Folder,
    [ValidateSet('Windowed','FullScreen')][string]$CheckChrome
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$folder = (Resolve-Path -LiteralPath $Folder).Path
foreach ($name in 'LumaPlayer.exe','Luma-test.mkv') {
    if (!(Test-Path -LiteralPath (Join-Path $folder $name))) { throw "Missing $name" }
}
$diagnostics = $env:LUMAPLAYER_DIAGNOSTICS
$playback = $env:LUMAPLAYER_CHECK_PLAYBACK
$player = $null
$transportLabels = @{
    Pause = 'Pause  Space', '暂停  空格'
    Play = 'Play  Space', '播放  空格'
    Replay = 'Replay  Space', '重新播放  空格'
    FullScreen = 'Full screen  F11', '全屏  F11'
    ExitFullScreen = 'Exit full screen  Esc', '退出全屏  Esc'
}
function Find-Transport([string]$Action, [int]$TimeoutSeconds) {
    $conditions = foreach ($name in $transportLabels[$Action]) {
        [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::NameProperty, $name)
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        Start-Sleep -Milliseconds 100
        $player.Refresh()
        if ($player.HasExited) { throw "Player closed with code $($player.ExitCode)" }
        if ($player.MainWindowTitle -in 'Luma Player', 'Luma 播放器') { throw 'Player reported an error. See last-error.txt.' }
        $window = $player.MainWindowHandle
        if ($window -eq [IntPtr]::Zero) { continue }
        $root = [Windows.Automation.AutomationElement]::FromHandle($window)
        if (!$root -or $root.Current.ProcessId -ne $player.Id) { continue }
        foreach ($condition in $conditions) {
            $button = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
            if ($button -and $button.Current.IsEnabled) { return $button }
        }
    }
    throw "Timed out waiting for $Action"
}

# Observe the actual mpv host without capturing the screen or injecting input.
if ($CheckChrome -and !('LumaVideoFrame' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public sealed class LumaVideoFrame {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd, out Rect bounds);
    [DllImport("user32")] static extern int GetWindowRgnBox(IntPtr hwnd, out Rect clip);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    public string Geometry;
    public int Bottom;
    public bool HasClip;
    public int Inset;
    public static LumaVideoFrame Read(IntPtr parent, uint processId) {
        if (parent == IntPtr.Zero) throw new InvalidOperationException("Missing test window.");
        uint owner;
        var host = FindWindowEx(parent, IntPtr.Zero, "STATIC", null);
        if (host == IntPtr.Zero || GetWindowThreadProcessId(host, out owner) == 0 ||
            owner != processId || !IsWindowVisible(host))
            throw new InvalidOperationException("No visible mpv host in the test window.");

        // UI Automation and the window region both use physical pixels.
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous == IntPtr.Zero) throw new InvalidOperationException("Cannot read physical coordinates.");
        try {
            Rect bounds, clip, client;
            if (!GetWindowRect(host, out bounds)) throw new InvalidOperationException("Cannot read mpv bounds.");
            int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
            int region = GetWindowRgnBox(host, out clip);
            if (width <= 0 || height <= 0 || region == 1)
                throw new InvalidOperationException("Empty mpv host or clip.");
            if (!GetClientRect(parent, out client) || Math.Abs(width - client.Right) > 1 ||
                Math.Abs(height - client.Bottom) > 1)
                throw new InvalidOperationException("The mpv host does not fill the player client.");
            return new LumaVideoFrame {
                Geometry = String.Format("HWND {0} ({1},{2}) {3}x{4}", host, bounds.Left, bounds.Top, width, height),
                Bottom = bounds.Bottom, HasClip = region != 0,
                Inset = region == 0 ? 0 : height - clip.Bottom
            };
        } finally { SetThreadDpiAwarenessContext(previous); }
    }
}
'@
}

function Test-Chrome($button) {
    $window = $player.MainWindowHandle
    $first = [LumaVideoFrame]::Read($window, $player.Id)
    $composited = !$first.HasClip
    function Measure-TransportInset($frame) {
        if (!$composited) { return $frame.Inset }
        if ($frame.HasClip) { throw 'Unexpected mpv clip during composited playback.' }
        # Follow the same WinUI button as it changes from Pause to Play.
        # UIA can report an empty rectangle once the button leaves the window.
        $rect = $button.Current.BoundingRectangle
        if ($rect.IsEmpty -or $rect.Height -le 0) { return 0 }
        return [Math]::Max(0, [int][Math]::Round($frame.Bottom - $rect.Top))
    }
    $initial = Measure-TransportInset $first
    if ($initial -le 0) { throw 'Cannot establish a visible transport before auto-hide.' }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $insets = [Collections.Generic.List[int]]::new()
    $insets.Add($initial)
    $hiddenAt = $null
    do {
        Start-Sleep -Milliseconds 8
        $frame = [LumaVideoFrame]::Read($window, $player.Id)
        if ($frame.Geometry -ne $first.Geometry) {
            throw "mpv host moved, resized or changed during auto-hide. $($first.Geometry) -> $($frame.Geometry)"
        }
        $inset = Measure-TransportInset $frame
        if ($inset -lt 0 -or $inset -gt $insets[-1]) {
            throw "Unexpected transport reversal or desktop input. Insets (px): $insets $inset"
        }
        if ($inset -ne $insets[-1]) { $insets.Add($inset) }
        if ($inset -eq 0) {
            if ($null -eq $hiddenAt) { $hiddenAt = $clock.ElapsedMilliseconds }
            # Include delayed layout changes after the final animation tick.
            if ($clock.ElapsedMilliseconds - $hiddenAt -ge 400) { break }
        }
        if ($clock.ElapsedMilliseconds -gt 9000) {
            throw "Auto-hide did not settle. Keep the player active and pointer off the controls. Insets (px): $insets"
        }
    } while ($true)
    Write-Host "PASS $CheckChrome stable $($first.Geometry), transport insets (px): $insets"
    if (!$animationsEnabled) { Write-Warning 'SKIP animation check. Windows animations are disabled.' }
    elseif ($composited -and $insets.Count -lt 3) { Write-Warning 'UIA exposed only the auto-hide endpoints.' }
    elseif ($insets.Count -lt 3) { throw 'No intermediate clip observed between visible and hidden controls.' }
    else { Write-Host "PASS $CheckChrome auto-hide, $($insets.Count - 2) intermediate positions" }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $clock.Restart()
    $last = 0
    $stages = 0
    do {
        Start-Sleep -Milliseconds 8
        $frame = [LumaVideoFrame]::Read($window, $player.Id)
        $inset = Measure-TransportInset $frame
        if ($frame.Geometry -ne $first.Geometry -or $inset -lt $last -or $inset -gt $initial) {
            throw 'mpv bounds or transport position changed unexpectedly during reveal'
        }
        if ($inset -gt $last) { $stages++ }
        $last = $inset
        if ($clock.ElapsedMilliseconds -gt 3000) { throw 'Controls did not reappear on pause' }
    } while ($last -lt $initial)
    if ($animationsEnabled -and $stages -lt 2) {
        if (!$composited) { throw 'No intermediate reveal frames' }
        Write-Warning 'UIA exposed only the reveal endpoints.'
    }
    Write-Host "PASS $CheckChrome stable reveal on pause, $stages positions"
    $play = Find-Transport Play 5
    $play.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

try {
    if ($CheckChrome) {
        $settings = [Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]::new()
        $animationsEnabled = $settings.AnimationsEnabled
        if ($null -eq $animationsEnabled) { throw 'Cannot read the Windows animation preference.' }
    }
    $env:LUMAPLAYER_DIAGNOSTICS = '1'
    $env:LUMAPLAYER_CHECK_PLAYBACK = '1'
    $player = Start-Process -FilePath (Join-Path $folder 'LumaPlayer.exe') -WorkingDirectory $folder -PassThru
    $pause = Find-Transport Pause 20
    $pause.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $play = Find-Transport Play 5
    if ($CheckChrome -eq 'FullScreen') {
        $screen = Find-Transport FullScreen 5
        $screen.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Find-Transport ExitFullScreen 5
        $play = Find-Transport Play 5
    }
    $play.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $pause = Find-Transport Pause 5
    Write-Host 'PASS mpv sample playback, pause and resume'
    if ($CheckChrome) { Test-Chrome $pause }
    $null = Find-Transport Replay 35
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
