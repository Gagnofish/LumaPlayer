# Luma 播放器 0.1

面向 Windows 11 x64 的本地播放器。界面使用 C#、WinUI 3 和系统云母背景，播放内核使用官方 libmpv 0.42.0 的 x64 LGPL 构建。项目仍处于原型阶段。

## 打开播放器

1. 将 Windows 试用包完整解压到一个新文件夹。保留原有目录结构。
2. 双击 `LumaPlayer.exe`。试用包已经包含 .NET、Windows App SDK 和 libmpv。无需单独安装解码包。
3. 把 `Luma-test.mkv` 或自己的视频拖入窗口，也可以按 **Ctrl + O** 多选文件，按顺序播放。还可通过 Windows 的「打开方式」选择该程序，或把文件拖到 EXE 上。

此版本未进行代码签名，Windows 可能显示未知发布者提示。只运行来源可信且完整的文件。应用不会修改默认文件关联。卸载时关闭程序并删除解压目录即可。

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
- 试用包由 Linux 交叉编译。真实 libmpv 的解码及播放控制已做无界面测试。WinUI 窗口、缩放、拖放、硬件解码、HDR 及实际音响输出仍待 Windows 11 实机验证。
- [播放内核来源与许可](docs/libmpv.md)列出了所用二进制的校验值和源码链接。试用包附有同名说明及相应许可文件。对外发布前需核对第三方分发条款。

## 从源码构建

在 Windows 11 x64 上安装 .NET 10 SDK，然后从源码根目录运行 PowerShell 命令。可用 Visual Studio 2026 打开 `LumaPlayer.slnx`。源代码包不包含第三方 DLL，准备依赖时需要联网或提供本地压缩包。

```powershell
.\tools\Get-Mpv.ps1
dotnet publish .\src\LumaPlayer\LumaPlayer.csproj -c Release -o .\artifacts\LumaPlayer
.\artifacts\LumaPlayer\LumaPlayer.exe
```

在 Linux x64 上构建同一 Windows 目标时，使用 PowerShell 7 执行 `tools/Get-Mpv.ps1`，再用 .NET 10 SDK 执行上述 publish 命令。需要 Python 3 以及可执行的 `tools/merge-manifests.py`。界面在 C# 中构建，跨平台编译时会合并 WinRT 注册清单，并从匹配的微软框架包提取已编译的资源索引。Windows 构建使用原生 SDK 工具。

## 自动化测试

历史记录测试只需 .NET 10。内核测试还需要 PATH 中有带 libx265 的 FFmpeg，以及 Linux 的 `libmpv.so.2` 或已通过脚本准备好的 Windows x64 播放内核。测试生成临时媒体，不读取用户的媒体库。Python 脚本可以使用带 libx264 的 FFmpeg 重建试播片。

```shell
dotnet run -c Release --project tests/Luma.HistoryTests
dotnet run -c Release --project tests/Luma.EngineTests
python tools/make-sample.py
```
