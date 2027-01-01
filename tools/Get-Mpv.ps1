#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) 'native/win-x64'),
    [string]$ArchivePath
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$uri = 'https://github.com/mpv-player/mpv/releases/download/v0.42.0/libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip'
$expectedZipHash = '8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce'
$files = [ordered]@{
    'LICENSE.LGPL' = '72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9'
    'libmpv-2.dll' = '94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4'
}

function Assert-FileDigest([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "SHA-256 verification failed. Check this file and move it aside before retrying: $Path"
    }
}

# Keep the temporary directory on the same volume for atomic file moves.
$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
[void][IO.Directory]::CreateDirectory($Destination)
$missing = foreach ($name in $files.Keys) {
    $target = Join-Path $Destination $name
    if (Test-Path -LiteralPath $target) {
        Assert-FileDigest $target $files[$name]
    } else {
        $name
    }
}
if (!$missing) {
    Write-Host "Verified libmpv 0.42.0 x64 in $Destination"
    return
}

$temp = Join-Path $Destination ([IO.Path]::GetRandomFileName())
[void][IO.Directory]::CreateDirectory($temp)
try {
    if (!$ArchivePath) {
        $ArchivePath = Join-Path $temp 'libmpv.zip'
        Write-Host "Downloading libmpv from the official mpv release (about 54 MB)."
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            $originalProtocol = [Net.ServicePointManager]::SecurityProtocol
            [Net.ServicePointManager]::SecurityProtocol = $originalProtocol -bor [Net.SecurityProtocolType]::Tls12
        }
        try {
            Invoke-WebRequest -Uri $uri -OutFile $ArchivePath -UseBasicParsing -TimeoutSec 300
        } finally {
            if ($PSVersionTable.PSEdition -eq 'Desktop') {
                [Net.ServicePointManager]::SecurityProtocol = $originalProtocol
            }
        }
    }
    $archive = (Get-Item -LiteralPath $ArchivePath).FullName
    Assert-FileDigest $archive $expectedZipHash

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($name in $missing) {
            $path = Join-Path $temp $name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name), $path)
            Assert-FileDigest $path $files[$name]
        }
    } finally {
        $zip.Dispose()
    }

    foreach ($name in $missing) {
        [IO.File]::Move((Join-Path $temp $name), (Join-Path $Destination $name))
    }
    Write-Host "Installed and verified libmpv 0.42.0 x64 in $Destination"
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force
}
