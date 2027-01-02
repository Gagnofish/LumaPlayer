# Luma Player

Luma Player is a Windows 11 x64 media player with a WinUI 3 interface and [mpv](https://github.com/mpv-player/mpv) playback. Browse your music and videos, switch audio tracks, and adjust subtitles without leaving the player. It runs alongside Windows Media Player. Installing or updating Luma Player leaves your existing default apps in place.

**[Download the Windows 11 x64 installer](https://github.com/Gagnofish/LumaPlayer/releases/latest/download/LumaPlayer-Setup-x64.exe)** · [Release notes and checksums](https://github.com/Gagnofish/LumaPlayer/releases) · [Offline playback setup](docs/libmpv.md)

| Home | Video playback |
| --- | --- |
| ![Home with the library sidebar and Open file button](docs/home.png) | ![Video playing with the timeline and playback controls visible](docs/playing.png) |

*Design previews in dark mode. The layout adapts to your window size, theme, and display scaling.*

## Get started

1. Run `LumaPlayer-Setup-x64.exe`. It installs the app for your Windows account in `%LOCALAPPDATA%\Programs\LumaPlayer`. You don't need administrator rights.
2. Open **Luma Player** from the desktop or Start menu. Choose **Open file** on **Home**, drag a file into the window, or use the arrow beside **Open file** to open a folder or a direct HTTP or HTTPS media URL.
3. On first playback, Luma Player asks to download and verify the official libmpv engine (about 54 MB) if it can't find a local copy. Once installed, you can play local files offline.

**Language** follows your Windows display language. Chinese uses Simplified Chinese. All other display languages use English. Restart Luma Player after changing the Windows display language.

**Upgrading?** Setup removes obsolete shortcuts automatically and leaves one **Luma Player** entry in Start and one on the desktop. If you use 0.2.7 or earlier, run the installer once to move from the portable edition. Your settings, recent files, playlists, and cached engine carry over. The old portable folder stays in place.

The installer is unsigned, so Windows may show an unknown publisher warning. To verify your download, run the following command in PowerShell from your download folder and compare the result with `SHA256SUMS.txt` from the same release.

```powershell
Get-FileHash -Algorithm SHA256 .\LumaPlayer-Setup-x64.exe
```

## Default apps

1. In Luma Player, open **Settings → Default apps**. Each count shows how many types already open with Luma Player. Checking the counts runs in the background and leaves your defaults unchanged.
2. Choose **Video**, **Music**, or **Pictures**. Expand **File types to change** to see the exact list. Choose **Apply in Settings** to start the batch, or **Cancel** to keep your current apps.
3. Keep Windows Settings in front while Luma Player selects and confirms each file type. Windows will show its app chooser as it works. The other two categories stay unchanged.

| Group | Registered file types |
| --- | --- |
| Video | 34 |
| Music | 33 |
| Pictures | 18 |

When the category is complete, Luma Player shows the verified count. It minimizes the Settings window it opened for you. If you already had Settings open, it stays open. Switching windows during the process stops it and keeps completed changes. Select the same category again to retry only the remaining types. A category that already uses Luma Player for every type needs no confirmation.

Windows 11 [requires system UI to change existing defaults](https://learn.microsoft.com/windows/apps/develop/windows-integration/default-apps-platform). The batch action uses Windows UI Automation and checks the effective handler with the Windows Shell. A different Settings layout or an organization policy may prevent some changes. If that happens, Luma Player lists the outstanding types. Use **Open Windows Settings** to review them. Luma Player never writes the protected default selections directly.

See the [full list of registered file extensions](src/Luma.Core/MediaFormats.json). Actual playback depends on the codecs in the file and the installed mpv build. Still pictures stay open until you move on. Luma Player keeps pictures out of the music and video libraries.

## Browse and play

- **Music library** and **Video library** index your Windows Music and Videos folders in the background. Add or remove folders in **Settings**. Browse music by song, album, artist, or genre. Windows provides the available tags and cover art.
- **Play queue** shows the current session and gives you access to recently played files. Use **Playlists** to save a selection for later. Right-click a library item and choose **Select** to work with multiple files. Press `Esc` to leave selection mode.
- In **Play queue** or an open playlist, click anywhere on **Add files**, including the arrow, and choose **Files**, **Folder**, or **URL**. Use the Windows picker to select multiple files or one folder. Folder imports include audio and video in subfolders without adding a library source. For **URL**, paste direct HTTP or HTTPS media links, one per line.
- **Sort by** offers A–Z by default, Z–A, date added, and folder. Sorting the queue keeps the current file playing. **Play next**, **Move up**, and **Move down** switch to custom order until you choose another sort.
- If a file in a multi-item queue fails to open, the queue stays intact. Choose another item or retry the file.
- Click the **Now playing** title or thumbnail at the bottom left to return to the page you were browsing. The live video moves to the thumbnail. Press Play or drag the timeline to see it update. Click the thumbnail to return to the large picture at the same position. Music shows the album cover, and narrow windows show the title alone.
- Playback starts at 80% volume. Leave the pointer over the picture for about three seconds to hide the pointer and controls. Move it or pause to bring them back.
- Open **Settings → About** to view keyboard shortcuts or check for updates in a dialog. Close it to return to the same place in Settings.
- To play one file from File Explorer, choose **Open with → Choose another app**, locate `LumaPlayer.exe`, and select **Just once**. This opens playback directly and defers library indexing until you browse.

### Find a frame or repeat a section

Select **… → Seek and repeat** on the playback bar or right-click the video and choose **Seek and repeat**. These controls appear for seekable media with a known duration. Dragging the timeline on a local video previews nearby keyframes silently. Release the slider to seek to the chosen time. A paused video stays paused.

| Action | Shortcut | What to expect |
| --- | --- | --- |
| Go to time | `G` | Enter seconds, minutes and seconds, or hours, minutes and seconds. Press Enter to jump. For example, `90.5` and `1:30.500` both jump to 90.5 seconds. |
| Previous or next frame | `,` or `.` | Tap several times to step through video while paused. Reversing direction cancels queued steps. Play or seek to leave frame inspection. Accuracy depends on the file and decoder. Clear an active A–B loop before stepping. |
| Repeat a section | `L` | Press once at the start (A), again at least half a second later (B), and once more to clear. If paused, press Space to play the section. |

When a section is marked, the repeat button shows **A** or **A–B**. Click it to clear the marks. Seeking outside an active loop or loading another file also clears it. Your queue repeat mode stays the same.

### Audio, subtitles, and chapters

Select **Languages and captions** beside the volume button. In a narrow window, choose **… → Languages and captions**. Pick a track or open a subtitle file directly. Use **Caption settings** for timing, position, and styles, or **Audio settings** for sync and output devices. It prepares the track list during playback and refreshes it when the available tracks or your selection change.

| Task | How it works |
| --- | --- |
| Fix audio sync | Choose **Audio settings → Audio sync**. Click **+** if the sound comes too early or **−** if it comes too late. Each click adjusts the sound by 0.05 seconds. |
| Fix subtitle timing | Choose **Caption settings → Subtitle sync and position**. Click **+** to delay the text or **−** to show it earlier, in 0.1-second steps. |
| Keep subtitles visible | Bottom captions move above the playback bar as it appears. In **Subtitle sync and position**, drag **Raise subtitles** to lift them another 0–30%. Burned-in text and explicitly positioned ASS effects cannot move independently of the picture. |
| Jump to a chapter | Select **… → Chapters** or right-click the video and choose **Chapters**. This option appears for files with chapters. Choosing a chapter while paused keeps playback paused. |

Audio delay, subtitle delay, and extra subtitle height reset when you open another file. In the **…** menu, **Speed** lists all nine rates, **Video settings** includes zoom, and **Properties** shows codec and decoding details. Hardware decoding is automatic, with software fallback. HDR output depends on your graphics driver, Windows settings, and display.

### Try the included sample

Open `Luma-test.mkv` in the installation folder. Turn the volume down before playing the 24-second test clip.

- Under **Languages and captions → Audio**, switch between stereo FLAC and AC-3 5.1. The stereo track alternates left and right every two seconds. The surround track tests the front, center, low-frequency, and surround channels. Stereo devices may mix these channels together.
- Under **Captions** in the same menu, switch between English and Chinese channel labels or turn subtitles off.
- Use **… → Chapters** to jump between six four-second sections. The second half repeats the first set of channel tests.

<details>
<summary>Keyboard shortcuts</summary>

| Action | Keys |
| --- | --- |
| Open files, a folder, or a media URL | `Ctrl+O`, `Ctrl+Shift+O`, `Ctrl+U` |
| Play, pause, or replay | `Space` or `Ctrl+P` |
| Switch between Now playing and the previous page | `Ctrl+N` |
| Seek 10 seconds backward or forward | `←` or `→` |
| Go to a specific time | `G` |
| Previous or next video frame | `,` or `.` |
| Set A, set B, clear repeat | `L` |
| Skip back 10 seconds or ahead 30 seconds | `Ctrl+←` or `Ctrl+→` |
| Previous or next item | `Ctrl+B` or `Ctrl+F` |
| Adjust volume | `↑` or `↓` |
| Mute or unmute | `M` or `Ctrl+0` |
| Languages and captions | `Ctrl+L`, `S`, or `A` |
| Hide or restore subtitles | `V` |
| Shuffle or cycle repeat modes | `Ctrl+H` or `Ctrl+T` |
| Set speed to 0.25×, 0.5×, 1×, 1.5×, or 2× | Hold `Ctrl+Shift` and press `G`, `H`, `J`, `K`, or `L` |
| Rotate, zoom to fill, or adjust video | `Ctrl+Shift+R`, `Ctrl+Shift+Z`, `Ctrl+Shift+V` |
| Equalizer | `Ctrl+Shift+E` |
| Mini player or file properties | `Ctrl+M` or `Ctrl+I` |
| Toggle full screen | `F11` or `F` |
| Home, Music library, or Video library | `Ctrl+Shift+F`, `Ctrl+R`, `Ctrl+D` |
| Play queue, Playlists, or Settings | `Ctrl+Q`, `Ctrl+Y`, `Ctrl+G` |
| Go back | `Alt+←` |
| Close a dialog or leave full screen, mini player, or selection mode | `Esc` |

</details>

## Updates

Go to **Settings → About → Version and updates → Check for updates**. The app checks stable releases of [Luma Player](https://github.com/Gagnofish/LumaPlayer/releases/latest) and [mpv](https://github.com/mpv-player/mpv/releases/latest) independently. Checks send no file paths or playback history.

The player checks automatically about three seconds after startup if at least 24 hours have passed since the last attempt. This includes manual checks and offline attempts. Keeping the player open does not trigger another check. You can always check manually.

On **Home**, the update notice appears above the playback controls. When you open a video, picture, or song, it appears at the top of the player. It hides and returns with the controls. Closing the notice dismisses it for the current session. It returns on every launch, even offline, and on manual checks until you install the update. Reminders never expire. Select **View updates** to review the versions. Downloads require your confirmation.

- **Player updates** download and verify the Windows installer. Stay on the update page with playback paused to open it automatically. If you switch away, return to that page to launch it when you're ready.
- **Engine updates** install a verified Windows x64 LGPL build of libmpv in a separate folder. Restart Luma Player to use it. The previous engine stays available for fallback. A custom DLL beside the executable takes priority and remains under your control.
- If both have updates, you can install them together. Missing assets or unverifiable checksums prevent installation of the affected component.

## Troubleshooting and local data

If the window won't open, run `Diagnose.cmd` in the installation folder. It checks the executable, dependencies, exit code, and startup log locally. Look for `diagnostics.txt` under `%LOCALAPPDATA%\LumaPlayer`. The folder may be missing if startup failed before logging began. Review local paths before sharing logs in a [bug report](https://github.com/Gagnofish/LumaPlayer/issues).

| Under `%LOCALAPPDATA%\LumaPlayer` | Contents |
| --- | --- |
| `library.json` | Library folders, playlists, and appearance settings |
| `history.json` | Up to 40 local file paths with timestamps, duration, and playback position |
| `update-check` and `pending-updates.json` | Last check time and pending version numbers for the Home notice |
| `Engines\` | Verified libmpv versions and their license files |
| `startup.txt` and `last-error.txt` | Startup steps and any captured exception details |

Clearing recent items leaves your files and library intact. Direct media URLs stay out of the history and library index. When you add a URL to a saved playlist, the full address, including any access token in its query, is stored locally in `library.json`. Use the play queue for temporary links. Playback starts from the beginning if you stopped within the first five seconds, near the end, or in a file of unknown duration.

To uninstall, open **Windows Settings → Apps → Installed apps**, find **Luma Player**, and choose **Uninstall**.

## Build and test

Use Windows 11 x64, the .NET 10 SDK, Python 3.11 or later, and FFmpeg with libx264 and libx265 on your `PATH`. For the installer, install Inno Setup 6.7.1. From the repository root in PowerShell, run the following commands.

```powershell
.\tools\Get-Mpv.ps1
dotnet build LumaPlayer.slnx -c Release
python tools/make-sample.py
dotnet publish src/LumaPlayer -c Release --no-build -o artifacts/winui
python tools/package.py
```

The packaging script writes `LumaPlayer-Setup-x64.exe` and `SHA256SUMS.txt` to `artifacts/installer`. The local libmpv copy is for testing and stays out of the installer.

<details>
<summary>Tests, diagnostics, and release workflow</summary>

```powershell
dotnet run -c Release --project tests/Luma.VideoLayoutTests
dotnet run -c Release --project tests/Luma.HistoryTests
dotnet run -c Release --project tests/Luma.LibraryTests
dotnet run -c Release --project tests/Luma.UpdateTests
dotnet run -c Release --project tests/Luma.DistributionTests
dotnet run -c Release --project tests/Luma.EngineTests -- --require-sample
```

The engine tests generate temporary media. On Linux x64 they use `libmpv.so.2`. For a longer test, generate the sample and run `dotnet run -c Release --project tests/Luma.EngineTests -- --soak-minutes 30`. This repeatedly loads the clip, switches tracks, seeks, steps frames, loops a section and resumes after the end using one mpv instance with silent output.

You can also cross-compile the Windows app with the .NET 10 SDK, Python 3, and the executable `tools/merge-manifests.py`. Run the installer and desktop checks on Windows.

On a dedicated Windows desktop with libmpv installed, run these commands in Windows PowerShell. They open test windows and use the bundled clip with audio muted.

```powershell
$folder = "$env:LOCALAPPDATA\Programs\LumaPlayer"
.\tools\check-playback.ps1 -Folder $folder
.\tools\check-volume.ps1 -Folder $folder
```

Add `-CheckChrome Windowed` or `-CheckChrome FullScreen` to the playback check to measure the video window as the controls slide in and out. Leave the pointer still over the picture. Add `-Home` to the volume check for a test without libmpv.

For the in-app checks, set `LUMAPLAYER_DIAGNOSTICS`, `LUMAPLAYER_CHECK_PLAYBACK`, `LUMAPLAYER_CHECK_VOLUME`, and `LUMAPLAYER_CHECK_MENUS` to `1` before launching the main executable. See `startup.txt` for results. On an isolated Windows desktop whose name begins with `LumaCursorTest`, also set `LUMAPLAYER_CHECK_CURSOR=1` to test cursor behavior and subtitle placement using rendered mpv frames. Logs go to `%TEMP%\LumaCursorCheck-<process-id>`.

The [release workflow](.github/workflows/release.yml) tests installation, startup, upgrade, file associations and removal. It also runs the installed English and Chinese interfaces with the test clip and silent mpv output. On the hosted Windows desktop it sends mouse clicks to the installed player and checks that playback and navigation change. It also checks Space before and after returning to the video. The version tag must match `Directory.Build.props` with a leading `v`. The workflow publishes the installer and checksums after the Windows job passes.

</details>

## Third-party software

See [libmpv setup and licensing](docs/libmpv.md) for engine sources, checksums, and replacement instructions. Playback controls use six SVG paths from [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) 1.1.348 under the MIT license. The default app picker uses [Interop.UIAutomationClient](https://github.com/Roemer/UIAutomation-Interop) 10.19041.0 under the MIT license. The fallback font is a subset of Noto Sans CJK SC distributed under the SIL Open Font License 1.1. License texts are in [tools/licenses](tools/licenses) and the installed `licenses` folder.
