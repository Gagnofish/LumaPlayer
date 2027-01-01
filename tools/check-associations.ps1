# Exercise registrations installed by Setup in a disposable CI user profile.
param([Parameter(Mandatory)][string]$Folder, [switch]$Uninstalled)
$ErrorActionPreference = 'Stop'
$formats = Get-Content "$PSScriptRoot/../src/Luma.Core/MediaFormats.json" -Raw | ConvertFrom-Json
$registered = [Microsoft.Win32.Registry]::CurrentUser
$exe = Join-Path $Folder 'LumaPlayer.exe'
$count = 0
function Read-Association($subkey, $name) {
    return [Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$subkey", $name, $null)
}
foreach ($type in 'Video', 'Music', 'Pictures') {
    $app = "Luma Player - $type"
    $key = "Software\Gagnofish\LumaPlayer\Capabilities\$type"
    $id = "LumaPlayer.$type"
    $handler = "Software\Classes\$id"
    $path = Read-Association 'Software\RegisteredApplications' $app
    if ($Uninstalled) {
        if ($null -ne $path -or $registered.OpenSubKey($key) -or $registered.OpenSubKey($handler)) {
            throw "Registration was not removed for $type"
        }
    } else {
        if ($path -ne $key -or (Read-Association $key 'ApplicationName') -ne $app) {
            throw "Default Apps cannot find $app"
        }
        if ((Read-Association "$handler\shell\open\command" '') -ne ('"{0}" "%1"' -f $exe)) {
            throw "Invalid shell open command for $type"
        }
        $map = $registered.OpenSubKey("$key\FileAssociations")
        if (!$map -or $map.ValueCount -ne $formats.$type.Count) { throw "Incorrect count for $type" }
        $map.Dispose()
    }
    foreach ($ext in $formats.$type) {
        $openWith = Read-Association "Software\Classes\$ext\OpenWithProgids" $id
        if ($Uninstalled) {
            if ($null -ne $openWith) { throw "Open With handler left behind for $ext" }
        } elseif ($null -eq $openWith -or (Read-Association "$key\FileAssociations" $ext) -ne $id) {
            throw "Missing or incorrect handler for $ext"
        }
        $count++
    }
}
Write-Host "PASS $count extension registrations in three independent categories (uninstalled=$Uninstalled)"
