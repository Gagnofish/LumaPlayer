# 播放内核与许可

Luma Player 动态加载 libmpv。默认使用 [mpv 官方发布的 Windows x64 LGPL 构建](https://github.com/mpv-player/mpv/releases/tag/v0.42.0)。根据上游发布说明，此构建及其使用受 **GNU LGPL 第 3 版**约束，内含 FFmpeg 编解码库。版权归 mpv、FFmpeg 及各自的贡献者所有。

## 首次播放

Luma Player 安装程序不含 `libmpv-2.dll`。播放器优先加载 `LumaPlayer.exe` 同目录下的 `libmpv-2.dll`，其次查找本机已下载的内核。

如果没有找到内核，首次播放时会询问是否下载。确认后，播放器从 mpv 项目在 GitHub 的官方发布页下载压缩包，用 SHA-256 校验文件，并将内核保存到 `%LOCALAPPDATA%\LumaPlayer\Engines\0.42.0\`。安装完成后，播放本地文件无需联网，也无需安装独立的 mpv、FFmpeg 或解码包。

## 内核更新

“检查更新”从 `mpv-player/mpv` 的 GitHub Releases 查询正式版。更新只使用与版本号对应的 Windows x64 LGPL 版 libmpv。程序按 GitHub 的大小和 SHA-256 摘要验证下载文件，并检查 x64 DLL、客户端接口主版本 2 及许可文件。0.42.0 继续使用下表中的固定校验值。

校验通过后，程序会将 DLL 和许可文件保存在 `%LOCALAPPDATA%\LumaPlayer\Engines\版本号`，再切换版本记录。新内核在下次启动时使用，旧版保留供加载失败时回退。已手动放在程序旁的 DLL 优先，更新不会替换它。下列离线步骤和校验值仅对应基础版本 0.42.0。

## 离线安装与替换

1. 在可联网的电脑上下载[官方 libmpv 0.42.0 x64 LGPL 压缩包](https://github.com/mpv-player/mpv/releases/download/v0.42.0/libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip)，约 54 MB。
2. 用 PowerShell 命令 `Get-FileHash -Algorithm SHA256 -LiteralPath '文件路径'` 检查压缩包和解出的 DLL。核对下表中的校验值。
3. 关闭播放器，把 `libmpv-2.dll` 放到 `LumaPlayer.exe` 旁，再启动播放器。请保留原压缩包内的许可文本。

你也可以替换为自己编译或信任的兼容 Windows x64 DLL。Luma Player 允许修改库、替换库以及为调试这些修改而进行逆向工程。官方版本的客户端 API 为 2.6。硬件解码、音频输出和 HDR 效果取决于驱动及设备。

| 官方文件 | SHA-256 |
| --- | --- |
| ZIP | `8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce` |
| libmpv-2.dll | `94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4` |
| LICENSE.LGPL | `72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9` |

## 从源码准备本地测试依赖

在项目根目录打开 PowerShell 5.1 或更高版本，按需选择一条命令。脚本会校验官方压缩包、DLL 和所附许可文本，将后两者放到 `native\win-x64`。指定 `-Destination` 可更改目标目录。脚本遇到已有的不同文件会停止，以便保留本机的自定义版本。

```powershell
# 联网下载
.\tools\Get-Mpv.ps1

# 使用预先下载的原始 ZIP
.\tools\Get-Mpv.ps1 -ArchivePath 'D:\Downloads\libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip'
```

## 许可文本、源码与构建信息

公开发行包的 `licenses/libmpv/` 和源码仓库的 `tools/licenses/libmpv/` 包含 GNU LGPL 第 3 版及其引用的 GNU GPL 第 3 版全文。

- mpv 的[源码](https://github.com/mpv-player/mpv/tree/v0.42.0)、[版权说明](https://github.com/mpv-player/mpv/blob/v0.42.0/Copyright)和[Windows 构建脚本](https://github.com/mpv-player/mpv/blob/v0.42.0/ci/build-mingw64-full.sh)。官方 ZIP 中的 `LICENSE.LGPL` 是 LGPL 2.1 文本。上游对包含 FFmpeg 的这份 Windows 构建明确标注 LGPLv3。
- FFmpeg 的[对应源码版本](https://github.com/FFmpeg/FFmpeg/tree/baa68e68b34e2de912eb7e94342cebd2545f05ed)、[许可说明](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/LICENSE.md)、[LGPL 3 全文](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.LGPLv3)和[GPL 3 全文](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.GPLv3)。该构建的 libavcodec 声明适用 LGPL 第 3 版或更新版本。

如需自行打包并对外分发 DLL，还应核对所有静态链接依赖的实际源码版本和许可，按要求提供对应源码、构建材料和版权声明。以上链接只涵盖部分组件。
