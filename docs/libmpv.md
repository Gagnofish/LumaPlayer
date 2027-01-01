# Playback engine and licensing

Luma Player loads **libmpv** at runtime. The Windows installer leaves the playback engine out of the package. On first playback, the app looks for an existing engine before offering to download the [official mpv 0.42.0 Windows x64 LGPL build](https://github.com/mpv-player/mpv/releases/tag/v0.42.0). This build includes FFmpeg. You can play local files offline once the engine is installed.

## How Luma Player selects an engine

1. **Local DLL.** If you place `libmpv-2.dll` beside `LumaPlayer.exe`, the app uses that copy first. You manage its source, integrity, and updates. To return to automatic engine management, close the app and move the DLL out of the installation folder.
2. **Managed cache.** Luma Player checks the selected engine under `%LOCALAPPDATA%\LumaPlayer\Engines\<version>\`. If validation or loading fails, it tries the previous managed version and then the baseline version, when available.
3. **First download.** If no usable cached engine is available, Luma Player asks before downloading the baseline archive from GitHub. It checks the archive, DLL, and license against the SHA-256 values below.

For engine updates, open **Settings → Version and updates → Check for updates**. Luma Player reads stable releases from [mpv-player/mpv](https://github.com/mpv-player/mpv/releases/latest) and accepts the Windows x64 LGPL libmpv archive for that release. It checks the archive's size and SHA-256 digest against GitHub's metadata, verifies the DLL architecture, and checks for a license file and client API major version 2 in the supplied header.

The app saves a verified update in a separate version folder before switching the active version. Restart Luma Player to use the new engine. The running process keeps its loaded DLL, and the previous version remains on disk.

## Install offline

1. On a connected computer, download the [official libmpv 0.42.0 Windows x64 LGPL archive](https://github.com/mpv-player/mpv/releases/download/v0.42.0/libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip) (about 54 MB).
2. Transfer the ZIP to the target computer. In PowerShell, open the folder containing the ZIP and run the commands below. Check each hash against the table.
3. Close Luma Player. Copy the verified `libmpv-2.dll` from the extracted folder to `%LOCALAPPDATA%\Programs\LumaPlayer\`, alongside `LumaPlayer.exe`. Keep the archive and its license text.
4. Start Luma Player and open a local file.

```powershell
$zip = '.\libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip'
Get-FileHash -Algorithm SHA256 -LiteralPath $zip

# After verifying the ZIP, extract it to a new folder.
Expand-Archive -LiteralPath $zip -DestinationPath .\libmpv-0.42.0
Get-FileHash -Algorithm SHA256 -LiteralPath .\libmpv-0.42.0\libmpv-2.dll, .\libmpv-0.42.0\LICENSE.LGPL
```

| Baseline file (0.42.0 only) | SHA-256 |
| --- | --- |
| ZIP archive | `8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce` |
| `libmpv-2.dll` | `94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4` |
| `LICENSE.LGPL` | `72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9` |

You may use your own build or another trusted Windows x64 DLL that implements the required libmpv client API. The baseline build exposes API 2.6. Luma Player permits modifying and replacing the library and reverse engineering to debug those modifications. Hardware decoding, audio output, and HDR support depend on the build, drivers, and device.

## Prepare a local test dependency

From the repository root, run either command in PowerShell 5.1 or later. The script verifies the official archive, DLL, and license text. It stages the DLL and license in `native\win-x64` unless you specify `-Destination`. If a different file already exists there, the script stops to preserve it.

```powershell
# Download from the official release.
.\tools\Get-Mpv.ps1

# Or use a previously downloaded copy of the original ZIP.
.\tools\Get-Mpv.ps1 -ArchivePath 'D:\Downloads\libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip'
```

## Licenses and corresponding sources

The mpv project identifies this Windows build with FFmpeg as **GNU LGPL version 3**. The file named `LICENSE.LGPL` in the upstream 0.42.0 ZIP contains LGPL 2.1 text. Luma Player includes the full LGPLv3 and GPLv3 texts in `licenses\libmpv` in the installed app and [tools/licenses/libmpv](../tools/licenses/libmpv) in the source tree.

- **mpv 0.42.0** · [Source](https://github.com/mpv-player/mpv/tree/v0.42.0) · [Copyright notices](https://github.com/mpv-player/mpv/blob/v0.42.0/Copyright) · [Windows build script](https://github.com/mpv-player/mpv/blob/v0.42.0/ci/build-mingw64-full.sh)
- **FFmpeg** · [Source revision](https://github.com/FFmpeg/FFmpeg/tree/baa68e68b34e2de912eb7e94342cebd2545f05ed) · [Licensing](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/LICENSE.md) · [LGPLv3](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.LGPLv3) · [GPLv3](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.GPLv3)

The libavcodec component in this build reports LGPL version 3 or later. Copyright remains with the mpv and FFmpeg contributors and the respective dependency authors. The links above cover only part of the dependency tree. Before redistributing the DLL, check the exact source revisions and licenses of all linked components and provide the corresponding source, build materials, and notices as required.
