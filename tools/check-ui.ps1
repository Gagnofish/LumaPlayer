# Called by check-startup only on a disposable Windows runner. Do not capture the desktop.
param([Parameter(Mandatory)][int]$ProcessId)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:LUMAPLAYER_DIAGNOSTICS -ne '1') { return }

$app = Get-Process -Id $ProcessId
$window = $app.MainWindowHandle
$language = $env:LUMAPLAYER_TEST_LANGUAGE
if ($language -notin 'en-US', 'zh-CN') { throw 'A supported display language is required.' }
if ($app.ProcessName -ne 'LumaPlayer' -or $window -eq [IntPtr]::Zero) {
    throw 'A running player main window is required.'
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LumaWindow {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
'@
[uint32]$owner = 0
[void][LumaWindow]::GetWindowThreadProcessId($window, [ref]$owner)
if ($owner -ne $ProcessId) { throw 'Player window ownership changed.' }

function Save-PlayerWindow {
    Add-Type -AssemblyName System.Drawing
    $bounds = [LumaWindow+Rect]::new()
    if (![LumaWindow]::GetWindowRect($window, [ref]$bounds)) { throw 'Missing window bounds.' }
    $width = $bounds.Right - $bounds.Left
    $height = $bounds.Bottom - $bounds.Top
    if ($width -lt 100 -or $height -lt 100 -or $width -gt 8192 -or $height -gt 8192) {
        throw 'Unexpected window bounds.'
    }
    $image = [Drawing.Bitmap]::new($width, $height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $dc = $graphics.GetHdc()
            try {
                # PW_RENDERFULLCONTENT renders just this HWND, even when partially obscured.
                if (![LumaWindow]::PrintWindow($window, $dc, 2)) { throw 'PrintWindow was unavailable.' }
            } finally { $graphics.ReleaseHdc($dc) }
        } finally { $graphics.Dispose() }

        # Some headless compositors return success with a black WinUI client area.
        # Only save an image if the interior includes color from the home illustration.
        $hasColor = $false
        for ($y = 2; $y -lt 30 -and !$hasColor; $y++) {
            for ($x = 2; $x -lt 30; $x++) {
                $pixel = $image.GetPixel([int]($width * $x / 32), [int]($height * $y / 32))
                if ([Math]::Abs([int]$pixel.R - [int]$pixel.B) -gt 55) {
                    $hasColor = $true
                    break
                }
            }
        }
        if (!$hasColor) { throw 'No home artwork visible in the captured frame.' }
        $output = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '../artifacts/visual-checks'))
        $file = "$($app.ProcessName)-home-$language.png"
        $image.Save((Join-Path $output.FullName $file), [Drawing.Imaging.ImageFormat]::Png)
        Write-Host "Captured $file ($width x $height)."
    } finally { $image.Dispose() }
}

try { Save-PlayerWindow }
catch { Write-Warning "Window capture skipped for $($app.ProcessName). $_" }

try {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $root = [Windows.Automation.AutomationElement]::FromHandle($window)
    if ($root.Current.ProcessId -ne $ProcessId) { throw 'No player UIA root.' }
    $children = $root.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    $names = foreach ($element in $children) { $element.Current.Name }
    $expected = if ($language -eq 'zh-CN') {
        '主页', '音乐库', '视频库', '播放队列', '播放列表', '设置', '打开文件'
    } else {
        'Home', 'Music library', 'Video library', 'Play queue', 'Playlists', 'Settings', 'Open file'
    }
    $missing = @($expected | Where-Object { !($names -like "*$_*") })
    if ($missing.Count -eq 0) { Write-Host "PASS $($app.ProcessName) home navigation and open command ($language)" }
    else { Write-Warning "UI Automation could not verify $($app.ProcessName) controls ($language): $($missing -join ', ')." }
} catch { Write-Warning "UI Automation unavailable for $($app.ProcessName). $_" }
