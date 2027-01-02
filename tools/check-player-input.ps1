# Use UI Automation only to locate controls and observe the outcome. Invoking
# the automation peer would bypass the window hit testing we need to exercise.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:GITHUB_RUN_ID -notmatch '^\d+$') {
    throw 'Input testing requires a disposable GitHub-hosted Windows runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;
public static class PlayerInput {
    [StructLayout(LayoutKind.Sequential)] struct Point { public int x,y; }
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr handle, out uint owner);
    [DllImport("user32")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

    static void CheckForeground(IntPtr window, uint processId) {
        uint owner;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out owner) == 0 ||
            owner != processId || GetForegroundWindow() != window)
            throw new InvalidOperationException("Test player lost foreground.");
    }

    public static void Click(IntPtr window, uint processId, int x, int y) {
        CheckForeground(window, processId);
        var target = WindowFromPoint(new Point { x=x, y=y });
        uint owner;
        if ((target != window && !IsChild(window, target)) ||
            GetWindowThreadProcessId(target, out owner) == 0 || owner != processId)
            throw new InvalidOperationException("Target is outside the test player.");
        if (!SetCursorPos(x,y)) throw new InvalidOperationException("Cannot position the cursor.");
        Thread.Sleep(120);
        CheckForeground(window, processId);
        Point point;
        if (!GetCursorPos(out point) || point.x != x || point.y != y || WindowFromPoint(point) != target)
            throw new InvalidOperationException("Target moved before click.");
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        try { Thread.Sleep(50); }
        finally { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
    }

    public static void Space(IntPtr window, uint processId) {
        CheckForeground(window, processId);
        keybd_event(32, 0, 0, IntPtr.Zero);
        try { Thread.Sleep(50); }
        finally { keybd_event(32, 0, 2, IntPtr.Zero); }
    }
}
'@

function Find-PlayerControl([string]$Name) {
    $app.Refresh()
    if ($app.HasExited) { throw "Player exited with code $($app.ExitCode)" }
    if ($app.MainWindowHandle -eq [IntPtr]::Zero) { return }
    $root = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    if (!$root -or $root.Current.ProcessId -ne $app.Id) { return }
    $property = [Windows.Automation.AutomationElement]::NameProperty
    if ($Name.StartsWith('#')) {
        $property = [Windows.Automation.AutomationElement]::AutomationIdProperty
        $Name = $Name.Substring(1)
    }
    $condition = [Windows.Automation.PropertyCondition]::new($property, $Name)
    $item = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($item -and $item.Current.IsEnabled -and !$item.Current.BoundingRectangle.IsEmpty) { return $item }
}

function Wait-PlayerControl([string]$Name, [bool]$Visible = $true) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        $item = Find-PlayerControl $Name
        if ([bool]$item -eq $Visible) { return $item }
    } while ($timer.Elapsed.TotalSeconds -lt 8)
    throw "After $script:action, expected $Name visible=$Visible"
}

function Click-PlayerControl([string]$Name) {
    $rect = (Wait-PlayerControl $Name).Current.BoundingRectangle
    $script:action = "clicking $Name"
    [PlayerInput]::Click($app.MainWindowHandle, $app.Id, ($rect.X + $rect.Width/2), ($rect.Y + $rect.Height/2))
}

function Test-PlayerSpace([string]$Expected) {
    $script:action = 'pressing Space'
    [PlayerInput]::Space($app.MainWindowHandle, $app.Id)
    $null = Wait-PlayerControl $Expected
}

$exe = Join-Path $Folder 'LumaPlayer.exe'
$env:LUMAPLAYER_DIAGNOSTICS = '1'
$env:LUMAPLAYER_TEST_LANGUAGE = 'en-US'
$env:LUMAPLAYER_CHECK_PLAYBACK = '1'
$app = Start-Process -FilePath $exe -WorkingDirectory $Folder -PassThru
try {
    $script:action = 'opening the test clip'
    $null = Wait-PlayerControl 'Pause  Space'
    Start-Sleep -Milliseconds 450
    Test-PlayerSpace 'Play  Space'
    Click-PlayerControl 'Play  Space'
    $null = Wait-PlayerControl 'Pause  Space'
    Click-PlayerControl 'Pause  Space'
    $null = Wait-PlayerControl 'Play  Space'
    # A file launch uses the Home glyph here. Verify the visible title button.
    Click-PlayerControl '#WindowBack'
    $null = Wait-PlayerControl 'Open file'
    Start-Sleep -Milliseconds 450
    Click-PlayerControl 'Music library'
    $null = Wait-PlayerControl 'Add folder'
    Click-PlayerControl 'Home'
    $null = Wait-PlayerControl 'Open file'
    Click-PlayerControl '#TransportNowPlaying'
    $null = Wait-PlayerControl 'Open file' $false
    Start-Sleep -Milliseconds 450
    Test-PlayerSpace 'Pause  Space'
    Click-PlayerControl 'Pause  Space'
    $null = Wait-PlayerControl 'Play  Space'
    Click-PlayerControl '#TransportNowPlaying'
    $null = Wait-PlayerControl 'Open file'
    Write-Host 'PASS mouse clicks on Play, Pause, title bar Home, Music library, Home and Now playing, Space before and after navigation'
} finally {
    if (!$app.HasExited -and (!$app.CloseMainWindow() -or !$app.WaitForExit(7000))) { $app.Kill() }
    $app.Dispose()
}
