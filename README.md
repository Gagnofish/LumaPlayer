# Luma 播放器

Windows 11 x64 影音播放器。WinUI 3 主版本和独立 WPF 兼容版共用 libmpv 播放内核、媒体库、播放列表、主题和播放记录。LumaPlayer 是独立项目，不会替换系统自带的媒体播放器。

**[下载 Windows 11 x64 安装程序](https://github.com/Gagnofish/LumaPlayer/releases/latest/download/LumaPlayer-Setup-x64.exe)**　·　[版本记录](https://github.com/Gagnofish/LumaPlayer/releases)　·　[播放内核与许可](docs/libmpv.md)

由 [Gagnofish](https://github.com/Gagnofish) 发起和维护。Gagnofish 负责产品设计、交互需求和 Windows 实机反馈，Codex 协助开发与测试。

## 安装与升级

运行 `LumaPlayer-Setup-x64.exe` 后，即可从桌面或开始菜单打开 **Luma Player**。安装程序同时安装主版、兼容版、运行库、诊断工具和 24 秒试播片。安装在当前用户的 `%LOCALAPPDATA%\Programs\LumaPlayer`，无需管理员权限。卸载时在 Windows「设置 → 应用 → 已安装的应用」中选择 Luma Player。

**0.2.8** 开始只提供 Windows 安装程序。使用 0.2.7 或更早版本的用户请先运行一次上面的安装程序。原有播放记录、设置以及已缓存的官方内核可以继续使用。安装不会删除其他目录下的旧文件，也不会更改默认播放器。

**首次播放**若缺少内核，程序会询问是否下载并验证约 54 MB 的官方 libmpv。安装完成后即可离线播放本地媒体。当前安装程序未进行代码签名，Windows 可能提示未知发布者。可用 PowerShell 的 `Get-FileHash` 将安装程序的 SHA-256 与同一版本的 `SHA256SUMS.txt` 对照。

## 更新

两个版本都在「设置 → 版本与更新」中提供「检查更新」。启动后默认每 24 小时最多自动检查一次，自动检查可以关闭。每次分别查询 [Luma Player](https://github.com/Gagnofish/LumaPlayer/releases/latest) 和 [mpv 官方仓库](https://github.com/mpv-player/mpv/releases/latest) 的正式发布。检查不发送媒体路径或播放记录，一边暂时无法连接时仍可检查另一边。

- **更新播放器**会先校验新版安装程序。在前台的更新页等待会直接打开安装程序。切到别处后可以返回此页，选择「启动安装程序」。请按提示完成安装。
- **更新内核**只接受官方 Windows x64 LGPL 版 libmpv，校验后安装到独立目录。重启播放器即可使用，原内核保留。程序目录中手动放置的 DLL 由用户自行管理。
- 两者都有新版时选择「全部更新」。只有在确认后才会下载。发布附件缺失或缺少可验证的校验值时不会执行更新。

## 播放功能

**0.2.7** 修复视频区残留加载圈或缩放箭头的问题。播放时，鼠标停在视频区，指针会随播放栏一起隐藏。移动鼠标或暂停即可恢复。底部字幕会随播放栏上移，收起后回落。调整字幕位置不会改变视频的宽高比。

右键视频，展开“播放选项”即可使用下列功能。

- **字幕同步**（按 S 也可进入）可以按 0.1 秒调整字幕时间。拖动“字幕上移”滑块可在自动避让的基础上再上移 0–30%。普通文本、底部 ASS 对白和常见底部图片字幕可以调整。画面内烧录的字幕、ASS 指定绝对位置的特效和部分特殊排版无法单独移动。
- **音画同步**（按 A 也可进入）每次调整 0.05 秒。声音比画面早时点加号，比画面晚时点减号。切换文件会重置音画延迟、字幕延迟和手动上移量。
- **章节**仅在文件带章节时显示。选中标记指示当前章节，右侧显示开始时间。暂停时选章会保持暂停。

0.2.6 调整了二级和三级菜单、播放列表导航、随机播放图标与页面切换动画。右键视频，在“播放选项”中可直接展开音频设备或更多速度，字幕同步和画面缩放使用浮层。按 A 或 S 也能调出对应菜单。音轨和字幕的编码信息可在悬停提示中查看。

在 WinUI 版音乐库或视频库中，右键媒体并选择“选择”，可以多选后播放或添加到播放列表。在侧栏展开“播放列表”，右键列表可以重命名。按 Esc 可退出多选。

0.2.5 调整了音量弹窗和播放栏图标。音量数字、滑块和静音键垂直居中。弹窗与底栏同步显示当前音量状态。静音保留数值，音量调为零后可以用静音键恢复上一次的音量。已移除外部视频编辑入口。

0.2.4 修复了视频播放栏自动隐藏时画面瞬间变大的问题。标题栏和播放栏按同一进度滑动和淡入淡出，视频保持原来的位置和尺寸。

WinUI 版的播放菜单参照 Windows 11 媒体播放器 11.2610.16.0 中文界面，在 150% 显示缩放下核对。选择“…”可打开“速度”或“视频设置”子菜单。视频增强功能默认显示亮度和对比度，选中“显示高级选项”后可以调节饱和度和色调。使用“语言和字幕”可以选择音轨或外部字幕，展开“字幕样式”可选五种文本样式。位图字幕和带内嵌样式的字幕不一定受这些设置影响。

两张图是布局设计稿，使用自绘插画和示例影片。实际效果受显示缩放、Windows 主题、显卡及系统动画设置影响。

![主页设计稿](docs/home.png)

![视频播放页设计稿](docs/playing.png)

## 只用 mpv 播放特定文件

保留 Windows 自带的媒体播放器作为默认程序。在资源管理器里右键单个文件，选择“打开方式”中的“选择其他应用”，在安装目录找到 `LumaPlayer.exe` 或 `LumaPlayer-Compat.exe`，选择“仅一次”。也可以把文件拖到可执行程序图标上。

这会直接进入独立的 mpv 播放窗口。播放时不会先显示第二个主页，也不会自动扫描系统媒体目录。只有返回浏览界面时才会加载媒体库。续播记录仍会保存在本地。不会修改原版应用、注入代码或改动系统默认关联。

如需在系统播放器内播放，某些编码可以通过 Windows 可选编解码器扩展补充。请参阅[微软的格式支持表](https://learn.microsoft.com/windows/apps/develop/media-authoring-processing/supported-codecs)。这与把系统播放器的播放内核换为 mpv 是两件事。

## 打开和浏览

- 在主页选择“打开文件”，右侧箭头提供打开文件夹和 HTTP 或 HTTPS 媒体直链。直接在文件管理器中拖入音视频文件也能播放。
- 第一次进入媒体库或主页时，程序在后台索引系统“音乐”和“视频”文件夹。音乐库可以按歌曲、专辑、艺术家或流派查看。文件标记和封面取决于 Windows 支持的格式。在“设置”中可以添加或移除文件夹，并选择浅色、深色、跟随系统或 Windows 强调色。
- “播放队列”显示本次播放的内容，也提供“最近播放”入口。侧栏的“播放列表”保存命名列表。可在媒体行的“…”中添加文件、调整队列顺序或查看本地文件属性。受支持的标签可通过 Windows 属性中的“详细信息”编辑。
- 播放时点击返回箭头可以继续浏览媒体库，点击底部当前文件名回到播放页。播放栏中间依次为随机、上一项、后退 10 秒、播放或暂停、快进 30 秒、下一项和循环。音量、全屏、迷你播放器和“…”位于右侧。小窗口会精简控件。

## 打不开窗口时

1. 在开始菜单的 Luma Player 文件夹中选择「Luma Player (Compat)」，它的窗口启动不依赖 Windows App SDK。首次运行可能需要几秒钟释放运行库。
2. 如要定位 WinUI 版故障，请在安装目录中双击 `Diagnose.cmd`。它会启动同目录的 `LumaPlayer.exe` 并检查退出码、缺失文件和本次启动日志。无需管理员权限，不上传信息。
3. 查看 `%LOCALAPPDATA%\LumaPlayer\diagnostics.txt`。可把其中的错误码及故障模块名用于反馈。该目录在程序第一次完成日志初始化前可能不存在，旧版也可能没有生成日志。

## 试一试音轨、字幕和章节

测试片长 24 秒，画面是静态湖景，底部有一条向前移动的进度线。请先调低音量。测试音为短促的低音量单频信号。

- 按 **A** 在 FLAC 立体声和 AC-3 5.1 之间切换，或选择音频输出设备。第一条音轨每两秒在左右声道间轮换，第二条音轨依次测试左前、右前、中置、低频、左环绕、右环绕。普通双声道设备可能会把多声道信号混合输出，低频声道可能听不到。
- 按 **S** 切换中文和英文声道提示，可关闭字幕、添加本地字幕，或以 0.1 秒为步长调整字幕延迟。提示同时列出两条音轨各自的当前声道。
- 切到 5.1 音轨后，右键打开“播放选项”中的“章节”。试播片每 4 秒一章，前 3 章分别测试左前与右前、中置与低频、左环绕与右环绕。第 4 章开始复测。
- 右键视频，在“播放选项”中选择“媒体信息”查看视频尺寸、编码、当前解码方式、音频采样率和片源色彩信息。PQ 或 HLG 描述片源，实际 HDR 输出还取决于 Windows 设置、显卡和显示器。
- 播放到第 10 秒时右键视频，选择“停止”。从“播放队列”页面的“最近播放”重新打开试播片，可以试用断点续播。

## WinUI 版操作

| 操作 | 按键 |
| --- | --- |
| 打开一个或多个文件 | Ctrl + O |
| 播放、暂停、播完重播 | 空格 |
| 后退或前进 10 秒 | ← 或 → |
| 调节音量 | ↑ 或 ↓ |
| 静音或取消静音 | Ctrl + 0 或 M |
| 音轨、输出设备和音画同步 | A |
| 字幕选择、添加、同步及上移 | S |
| 语言和字幕 | Ctrl + L |
| 主页 | Ctrl + Shift + F |
| 音乐库、视频库 | Ctrl + R、Ctrl + D |
| 播放队列、播放列表、设置 | Ctrl + Q、Ctrl + Y、Ctrl + G |
| 上一个或下一个 | Ctrl + B 或 Ctrl + F |
| 后退 10 秒或快进 30 秒 | Ctrl + ← 或 Ctrl + → |
| 0.25、0.5、1、1.5、2 倍速 | Ctrl + Shift + G、H、J、K、L |
| 旋转视频、缩放填充、视频增强功能 | Ctrl + Shift + R、Z、V |
| 均衡器 | Ctrl + Shift + E |
| 最小播放器 | Ctrl + M |
| 属性 | Ctrl + I |
| 进入或退出全屏 | F11 或 F |
| 收起侧栏或退出全屏 | Esc |

点击底部“…”可调整播放速度、均衡器和视频画面。播放视频时，移开控制栏并静置鼠标约 3 秒可收起控件。若视频区域无法接收拖放，可拖到标题栏下方的控制区或按 Ctrl + O。

## 本机数据

最近播放在本机保存最多 40 个文件路径、时间、片长和进度。开头 5 秒内、片长未知或接近片尾的文件会从头播放。可以逐条移除记录，也可清空最近播放。清除操作保留媒体库和原媒体文件。网络媒体直链不会写入播放历史或媒体库。

- 媒体库路径、播放列表和外观偏好存储在 `%LOCALAPPDATA%\LumaPlayer\library.json`。移除库项目不会删除原文件。刷新会重新扫描所选位置，可能重新发现仍在文件夹里的项目。
- 播放记录位于 `%LOCALAPPDATA%\LumaPlayer\history.json`。
- 若发生可捕获的未处理异常，程序会尝试写入 `%LOCALAPPDATA%\LumaPlayer\last-error.txt`。分享日志前可检查其中的本机路径。

## 实现与验证范围

- 视频使用独立子窗口嵌入 D3D11 输出。播放菜单浮在画面上方。播放栏滑动时，程序只调整视频窗口的可见范围，保持解码画面的宽高不变。硬解使用自动选择，具体格式可回退到软件解码。
- WinUI 版接入系统媒体控制。兼容版使用 WPF 自绘标题栏、导航和置顶小窗，键盘控制、主题、弹出菜单和动画细节与 WinUI 版存在差别。
- 参照微软发布的[媒体播放器介绍](https://blogs.windows.com/windows-insider/2021/11/16/new-media-player-for-windows-11-begins-rolling-out-to-windows-insiders/)、[页面切换](https://learn.microsoft.com/windows/apps/develop/motion/page-transitions)和[动画时序](https://learn.microsoft.com/windows/apps/design/motion/timing-and-easing)。播放菜单、媒体库和均衡器布局也参考 [Windows Central 操作图](https://www.windowscentral.com/how-get-started-media-player-app-windows-11-preview) 和 [All Things How 快捷键及菜单示例](https://allthings.how/how-to-use-media-player-app-in-windows-11/)。参考实机进度条的位置和明暗变化估算动画时长与缓动曲线。系统动画关闭时会直接切换。并未逐项复刻微软播放器的所有界面与功能。例如 [CD 播放和抓轨](https://blogs.windows.com/windows-insider/2022/07/13/camera-app-refresh-and-media-player-update-for-windows-insiders/)、在线艺术家背景图、应用内完整标签编辑仍未提供。
- 本地可在 Linux 交叉编译和执行无界面测试。仓库中的 GitHub Actions 工作流配置了 Windows 上的启动与退出检查。在托管运行器支持捕获窗口时，另保存两个首页截图供比较。HDR、硬件解码、实际音响输出及缩放仍需在目标设备上实测。
- 视频控制栏覆盖画面边缘。静置约 3 秒后会露出完整画面。投放入口调用 Windows 无线显示器选择器。均衡器曲线与字幕样式由本应用通过 mpv 设置。字幕设置入口可打开 Windows 设置，系统自定义样式不会自动导入 mpv。
- [播放内核来源与许可](docs/libmpv.md)列出了所用二进制的校验值和源码链接。安装目录中附有同名说明及相应许可文件。对外发布前需核对第三方分发条款。

- 播放控件复用 [Microsoft Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) 1.1.348 的六个 SVG 路径，采用 MIT 许可证。菜单优先使用系统界面字体，再回退到按 SIL OFL 1.1 分发的 Noto Sans CJK SC 界面字符子集。用户自定义轨道名如包含罕见字符，仍取决于系统安装的字体。完整许可分别位于 `licenses/fluent`、`licenses/fonts`，源码中位于 `tools/licenses`，兼容版可在设置中查看。
- 在有可用 libmpv 和内置试播片的完整程序目录中，同时设置环境变量 `LUMAPLAYER_DIAGNOSTICS`、`LUMAPLAYER_CHECK_PLAYBACK`、`LUMAPLAYER_CHECK_VOLUME` 和 `LUMAPLAYER_CHECK_MENUS` 为 `1`，再运行主程序，可执行静音控件检查。程序通过自身的 WinUI 自动化接口展开菜单，检查选中状态、均衡器和视频增强功能，并在控制栏的收放过程中读取视频子窗口尺寸。检查结果保存在 `%LOCALAPPDATA%\LumaPlayer\startup.txt`。请在专用测试桌面使用。
- Windows 启动检查会在兼容版真实字幕菜单中检查中文、数字和拉丁字母对应的字形。它只在诊断检查时触发。正常播放不会打开测试菜单。
- 在名称以 `LumaCursorTest` 开头的专用 Windows 测试桌面上，静音控件检查可额外设置 `LUMAPLAYER_CHECK_CURSOR=1`。主版会向自己的视频输入窗口发送光标消息，比较测试片有无字幕时的 mpv 渲染帧，检查 SRT、ASS 和 PGS 的可见范围。兼容版会检查真实播放时的章节、字幕位置和同步面板。两者的测试日志都保存在 `%TEMP%\LumaCursorCheck-进程号`。此模式不移动物理鼠标，也不截取桌面。

## 从源码构建

在 Windows 11 x64 上安装 .NET 10 SDK，然后从源码根目录运行 PowerShell 命令。可用 Visual Studio 2026 打开 `LumaPlayer.slnx`。源代码包不包含第三方 DLL，准备依赖时需要联网或提供本地压缩包。

```powershell
.\tools\Get-Mpv.ps1
dotnet build LumaPlayer.slnx -c Release
dotnet publish src/LumaPlayer -c Release --no-build -o artifacts/winui
dotnet publish src/Luma.Compat -c Release --no-build -o artifacts/compat
```

在 Linux x64 上构建同一 Windows 目标时，使用 PowerShell 7 执行 `tools/Get-Mpv.ps1`，再用 .NET 10 SDK 执行上述 publish 命令。需要 Python 3 以及可执行的 `tools/merge-manifests.py`。界面在 C# 中构建，跨平台编译时会合并 WinRT 注册清单，并从匹配的微软框架包提取已编译的资源索引。Windows 构建使用原生 SDK 工具。

## 自动化测试

历史记录测试只需 .NET 10。内核测试还需要 PATH 中有带 libx265 的 FFmpeg，以及 Linux 的 `libmpv.so.2` 或已通过脚本准备好的 Windows x64 播放内核。测试生成临时媒体，不读取用户的媒体库。Python 脚本可以使用带 libx264 的 FFmpeg 重建试播片。

```shell
dotnet run -c Release --project tests/Luma.VideoLayoutTests
dotnet run -c Release --project tests/Luma.HistoryTests
dotnet run -c Release --project tests/Luma.LibraryTests
dotnet run -c Release --project tests/Luma.UpdateTests
dotnet run -c Release --project tests/Luma.DistributionTests
python tools/make-sample.py
dotnet run -c Release --project tests/Luma.EngineTests -- --require-sample
```

在已配置 libmpv 的 Windows 11 桌面中，可用 Windows PowerShell 运行 `.\tools\check-playback.ps1 -Folder "$env:LOCALAPPDATA\Programs\LumaPlayer"`。脚本使用随包附带的测试片，静音验证暂停、恢复、片尾重播按钮及退出。此模式不向媒体库和最近播放中写入测试片。另可分别追加参数 `-CheckChrome Windowed` 与 `-CheckChrome FullScreen`，在窗口和全屏下测量 mpv 视频窗口的位置及大小、底栏隐藏和暂停后重新出现时的中间帧和稳定后的范围。等待时将鼠标停在画面中间。

用 `.\tools\check-volume.ps1 -Folder "$env:LOCALAPPDATA\Programs\LumaPlayer"` 检查音量弹层、静音、图标对齐和播放菜单。加 `-Home` 可仅检查主页，无需 libmpv。这些脚本默认会打开测试窗口。自动化测试环境也可同时设置 `LUMAPLAYER_DIAGNOSTICS=1` 和 `LUMAPLAYER_CHECK_VOLUME=1` 启用应用内自检。自检结果会写入启动日志，然后关闭测试程序。

## 发布维护

每次推送到 `main` 或提出合并请求，工作流都会在 Windows 上构建，检查程序包，并实际启动两个入口。主分支成功时会保留可下载的测试包。正式发布时，先修改 `Directory.Build.props` 中的版本号并合入主分支。再为测试通过的提交创建同版本的轻量标签，如 `v0.2.8`，将标签推送到远端。工作流只在版本号匹配、全部测试及启动检查通过时创建 GitHub Release。

在 Windows 上安装 Python 3.11 或更高版本与 Inno Setup 6.7.1，发布两个程序并生成试播片后运行 `python tools/package.py`。安装程序和校验文件生成在 `artifacts/installer`。CI 在独立的 Windows 环境中运行 `pwsh -File tools/check-installer.ps1`，测试安装、双入口启动、覆盖升级及卸载。
