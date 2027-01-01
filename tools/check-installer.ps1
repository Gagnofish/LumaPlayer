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
$programs = [Environment]::GetFolderPath('Programs')
$menu = Join-Path $programs 'Luma Player.lnk'
$oldGroup = Join-Path $programs 'Luma Player'
$oldExe = Join-Path $target 'LumaPlayer-Compat.exe'
$oldLinks = @{
    (Join-Path $oldGroup 'Luma Player.lnk') = $exe
    (Join-Path $oldGroup 'Luma Player (Compat).lnk') = $oldExe
}
$cacheMarker = Join-Path $env:LOCALAPPDATA 'LumaPlayer/Engines/installer-test.txt'
foreach ($path in $target, $registry, $desktop, $menu, $oldGroup, $cacheMarker) {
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
    if (Get-Process -Name LumaPlayer,LumaPlayer-Compat -ErrorAction SilentlyContinue) {
        throw "Silent $Phase started a player."
    }
}

$shell = New-Object -ComObject WScript.Shell
function Assert-Launchers {
    foreach ($link in $desktop, $menu) {
        if (!(Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne $exe) {
            throw "Shortcut does not target the installed program: $link"
        }
    }
    foreach ($path in @($oldExe) + @($oldLinks.Keys)) {
        if (Test-Path -LiteralPath $path) { throw "Unexpected legacy launcher: $path" }
    }
}

# Reproduce the 0.2.8 layout without downloading or executing an old release.
function New-LegacyLaunchers {
    [void][IO.Directory]::CreateDirectory($oldGroup)
    Copy-Item -LiteralPath $exe -Destination $oldExe
    foreach ($entry in $oldLinks.GetEnumerator()) {
        $link = $shell.CreateShortcut($entry.Key)
        $link.TargetPath = $entry.Value
        $link.Save()
    }
}

$previous = $shell.CreateShortcut($desktop)
$previous.TargetPath = "$env:RUNNER_TEMP\LumaPlayer-portable\LumaPlayer.exe"
$previous.Save()

Invoke-Setup $setup 'install'
Assert-Launchers
if (Test-Path -LiteralPath $oldGroup) { throw 'Clean install created a Start menu group' }
$marker = Join-Path $target 'user-owned.txt'
[void][IO.Directory]::CreateDirectory((Split-Path -Parent $cacheMarker))
[IO.File]::WriteAllText($cacheMarker, 'preserve')
[IO.File]::WriteAllText($marker, 'preserve')
New-LegacyLaunchers
Invoke-Setup $setup 'upgrade'
Assert-Launchers
if (Test-Path -LiteralPath $oldGroup) { throw 'Upgrade left an empty Start menu group' }

New-LegacyLaunchers
$groupMarker = Join-Path $oldGroup 'user-owned.txt'
[IO.File]::WriteAllText($groupMarker, 'preserve')
Invoke-Setup $setup 'upgrade-with-user-files'
Assert-Launchers
& "$PSScriptRoot/check-associations.ps1" -Folder $target
# The .NET FileVersion includes an extra revision component.
$expected = ([version](Get-Item $exe).VersionInfo.FileVersion).ToString(3)
if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -ne $expected) {
    throw "Wrong installed version. Expected $expected."
}
foreach ($file in 'Diagnose.cmd','Luma-test.mkv','licenses/DotNet.LICENSE.TXT') {
    if (!(Test-Path -LiteralPath (Join-Path $target $file))) { throw "Missing installed file: $file" }
}
python "$PSScriptRoot/check-publish.py" $target
if ($LASTEXITCODE) { throw 'Installed WinUI verification failed' }
Write-Host 'PASS single WinUI install, legacy launcher migration, desktop and Start menu shortcuts'
& "$PSScriptRoot/check-startup.ps1" -Folder $target

Invoke-Setup $uninstall 'uninstall'
& "$PSScriptRoot/check-associations.ps1" -Folder $target -Uninstalled
foreach ($path in @($registry, $exe, $oldExe, $desktop, $menu) + @($oldLinks.Keys)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path behind" }
}
foreach ($path in $marker, $cacheMarker, $groupMarker) {
    if ([IO.File]::ReadAllText($path) -ne 'preserve') { throw "User file was modified: $path" }
    Remove-Item -LiteralPath $path
}
Write-Host 'PASS uninstall removed registered files and preserved user files and the mpv cache'
