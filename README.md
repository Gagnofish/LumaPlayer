# Luma 播放器

为 Windows 11 x64 设计的本地影音播放器，提供 WinUI 3 原生界面和独立 WPF 兼容版。两个版本共用 libmpv 内核、播放记录和更新设置。

[最新版本](https://github.com/Gagnofish/LumaPlayer/releases/latest) · [查看所有版本](https://github.com/Gagnofish/LumaPlayer/releases) · [播放内核与许可](docs/libmpv.md)

![WinUI 版首页设计稿](docs/home.png)

## 选择版本

| 文件 | 用途 |
| --- | --- |
| `LumaPlayer-win-x64.zip` | 完整程序包，含两个版本、中文说明、诊断工具和 24 秒多音轨测试片。请完整解压到新文件夹。 |
| `LumaPlayer.exe` | 完整包内的 WinUI 3 版本。需保留同目录的 Windows App SDK 和 .NET 文件。 |
| `LumaPlayer-Compat.exe` | 独立的 WPF 单文件版。若 WinUI 版无响应，请先运行它。内置 .NET 桌面运行库，可单独下载。 |
| `LumaPlayer-Source.zip` | 项目源码，供开发者构建和检查。 |
| `SHA256SUMS.txt` | 用于核对上述下载文件的 SHA-256 校验值。 |

**首次播放**时，程序会询问是否从 mpv 官方 GitHub 下载并验证约 54 MB 的内核。确认后内核缓存在本机，后续可离线播放。旧版本用户可以直接把兼容版放在原来解压的目录里，复用已有的 `libmpv-2.dll`。如需完全离线安装，请参阅[内核安装说明](docs/libmpv.md)。

使用 **Ctrl + O** 多选文件，或把文件拖入窗口。也可以通过 Windows「打开方式」选择播放器。程序不会修改默认文件关联。当前版本未进行代码签名，Windows 可能提示未知发布者。只运行来源可信且完整的文件。

## 打不开窗口时

1. 先双击 `LumaPlayer-Compat.exe`，它的窗口启动不依赖 Windows App SDK。首次运行可能需要几秒钟释放运行库。
2. 如要定位 WinUI 版故障，请在解压目录中双击 `Diagnose.cmd`。它会启动同目录的 `LumaPlayer.exe` 并检查退出码、缺失文件和本次启动日志。若目录只有 `LumaPlayer-Compat.exe`，则检查兼容版。无需管理员权限，不上传信息。
3. 查看 `%LOCALAPPDATA%\LumaPlayer\diagnostics.txt`。可把其中的错误码及故障模块名用于反馈。该目录在程序第一次完成日志初始化前可能不存在，旧版也可能没有生成日志。

## 更新

启动后默认每天最多向 GitHub 查询一次最新正式版。点击右上角 ⓘ 可以关闭自动检查或手动检查。发现新版本会显示下载入口，由你决定何时更新。程序不会静默替换可执行文件。检查请求不包含播放记录或媒体文件。更新时关闭程序并将新包解压至新文件夹，最近播放和缓存的内核会保留。

## 试一试音轨和字幕

测试片长 24 秒，画面是静态湖景，底部有一条向前移动的进度线。请先调低音量。测试音为短促的低音量单频信号。

- 按 **A** 在 FLAC 立体声和 AC-3 5.1 之间切换，或选择音频输出设备。第一条音轨每两秒在左右声道间轮换，第二条音轨依次测试左前、右前、中置、低频、左环绕、右环绕。普通双声道设备可能会把多声道信号混合输出，低频声道可能听不到。
- 按 **S** 切换中文和英文声道提示，可关闭字幕、添加本地字幕，或以 0.1 秒为步长调整字幕延迟。提示同时列出两条音轨各自的当前声道。
- 点击右上角的 ⓘ 查看视频尺寸、编码、当前解码方式、音频采样率和片源色彩信息。PQ 或 HLG 描述片源，实际 HDR 输出还取决于 Windows 设置、显卡和显示器。
- 播放到第 10 秒时点击左上角的返回按钮，再从首页打开这条记录，可以试用断点续播。

## 操作

| 操作 | 按键 |
| --- | --- |
| 打开一个或多个文件 | Ctrl + O |
| 播放、暂停、播完重播 | 空格 |
| 后退或前进 10 秒 | ← 或 → |
| 调节音量 | ↑ 或 ↓ |
| 静音或取消静音 | M |
| 音轨和输出设备 | A |
| 字幕选择、添加及同步 | S |
| 播放队列 | Ctrl + L |
| 进入或退出全屏 | F11 或 F |
| 收起侧栏或退出全屏 | Esc |

点击底部的倍速数字，可以选择 0.5 到 3 倍速。全屏播放视频时，移开控制栏并静置鼠标约 3 秒可收起控件。若视频区域无法接收拖放，可拖到标题栏下方的控制区或按 Ctrl + O。

## 本机数据

最近播放在本机保存最多 40 个文件路径、时间、片长和进度。开头 5 秒内、片长未知或接近片尾的文件会从头播放。可以逐条移除记录，也可在首页清空。清除操作保留原媒体文件。

- 播放记录位于 `%LOCALAPPDATA%\LumaPlayer\history.json`。
- 若发生可捕获的未处理异常，程序会尝试写入 `%LOCALAPPDATA%\LumaPlayer\last-error.txt`。分享日志前可检查其中的本机路径。

## 实现与验证范围

- 视频使用独立子窗口嵌入 D3D11 输出。选项侧栏与控制栏为视频窗口预留空间。硬解使用自动选择，具体格式可回退到软件解码。
- 当前提供播放队列和本地历史。尚未实现完整媒体库、影院功放源码直通设置或自定义 mpv 脚本加载。
- 本地可在 Linux 交叉编译和执行无界面测试。GitHub Actions 另在 Windows 运行器上验证解压后两个程序的窗口启动和退出。HDR、硬件解码、实际音响输出及缩放仍需在目标设备上实测。
- [播放内核来源与许可](docs/libmpv.md)列出了所用二进制的校验值和源码链接。完整包附有同名说明及相应许可文件。对外发布前需核对第三方分发条款。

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
dotnet run -c Release --project tests/Luma.HistoryTests
dotnet run -c Release --project tests/Luma.UpdateTests
dotnet run -c Release --project tests/Luma.DistributionTests
python tools/make-sample.py
dotnet run -c Release --project tests/Luma.EngineTests -- --require-sample
```

## 发布维护

每次推送到 `main` 或提出合并请求，工作流都会在 Windows 上构建，检查程序包，并实际启动两个入口。主分支成功时会保留可下载的测试包。正式发布时，先修改 `Directory.Build.props` 中的版本号并合入主分支。再为测试通过的提交创建同版本的轻量标签，如 `v0.1.1`，将标签推送到远端。工作流只在版本号匹配、全部测试及启动检查通过时创建 GitHub Release。

本地打包使用 Python 3.11 或更新版本，先按上面的步骤发布两个程序并生成测试片，再运行 `python tools/package.py`。源码压缩包取自 Git 的 HEAD 提交。输出位于 `artifacts/release`。在 Windows 上可用 `pwsh -File tools/check-startup.ps1 -Archive artifacts/release/LumaPlayer-win-x64.zip` 检查刚解压的包。
