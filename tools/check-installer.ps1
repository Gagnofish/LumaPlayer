# Uses the disposable Windows runner's actual user profile and registry.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This install/upgrade/uninstall test must run on a disposable GitHub-hosted Windows runner.'
}
$setup = (Get-Item "$PSScriptRoot/../artifacts/installer/LumaPlayer-Setup-x64.exe").FullName
$target = Join-Path $env:LOCALAPPDATA 'Programs/LumaPlayer'
$exe = Join-Path $target 'LumaPlayer.exe'
$uninstall = Join-Path $target 'unins000.exe'
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Gagnofish.LumaPlayer_is1'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Luma Player.lnk'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Luma Player'
$shortcuts = @{
    $desktop = $exe
    (Join-Path $menu 'Luma Player.lnk') = $exe
    (Join-Path $menu 'Luma Player (Compat).lnk') = (Join-Path $target 'LumaPlayer-Compat.exe')
}
foreach ($path in $target, $registry, $desktop, $menu) {
    if (Test-Path -LiteralPath $path) { throw "Pre-existing installation or shortcut: $path" }
}

function Invoke-Setup([string]$File, [string]$Phase) {
    $log = Join-Path $env:RUNNER_TEMP "Luma-$Phase.log"
    $process = Start-Process -FilePath $File -ArgumentList @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', ('/LOG="' + $log + '"')
    ) -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Get-Content -LiteralPath $log -Tail 35
        throw "$Phase failed with exit code $($process.ExitCode)"
    }
}

$shell = New-Object -ComObject WScript.Shell
$previous = $shell.CreateShortcut($desktop)
$previous.TargetPath = "$env:RUNNER_TEMP\LumaPlayer-portable\LumaPlayer.exe"
$previous.Save()

Invoke-Setup $setup 'install'
$marker = Join-Path $target 'user-owned.txt'
[IO.File]::WriteAllText($marker, 'preserve')
Invoke-Setup $setup 'upgrade'
# The .NET FileVersion includes an extra revision component.
$expected = ([version](Get-Item $exe).VersionInfo.FileVersion).ToString(3)
if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -ne $expected) {
    throw "Wrong installed version. Expected $expected."
}
foreach ($entry in $shortcuts.GetEnumerator()) {
    if (!(Test-Path -LiteralPath $entry.Key) -or $shell.CreateShortcut($entry.Key).TargetPath -ne $entry.Value) {
        throw "Shortcut does not target the installed program: $($entry.Key)"
    }
}
foreach ($file in 'Diagnose.cmd','Luma-test.mkv','licenses/DotNet.LICENSE.TXT','licenses/WindowsDesktop.LICENSE.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $target $file))) { throw "Missing installed file: $file" }
}
if (Get-Process -Name LumaPlayer,LumaPlayer-Compat -ErrorAction SilentlyContinue) {
    throw 'Silent setup started a player.'
}
python "$PSScriptRoot/check-publish.py" $target
if ($LASTEXITCODE) { throw 'Installed WinUI verification failed' }
python "$PSScriptRoot/check-compat.py" (Join-Path $target 'LumaPlayer-Compat.exe')
if ($LASTEXITCODE) { throw 'Installed WPF verification failed' }
Write-Host 'PASS per-user install, upgrade, registration, desktop and Start menu shortcuts'
& "$PSScriptRoot/check-startup.ps1" -Folder $target

Invoke-Setup $uninstall 'uninstall'
foreach ($path in @($registry, $exe, (Join-Path $target 'LumaPlayer-Compat.exe')) + @($shortcuts.Keys)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path behind" }
}
if ([IO.File]::ReadAllText($marker) -ne 'preserve') { throw 'User-owned files were modified' }
Remove-Item -LiteralPath $marker
Write-Host 'PASS uninstall removed registered files and kept user-owned files'
