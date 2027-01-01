# Windows 播放内核

Luma Player 通过客户端 API 动态加载 [mpv 项目的 libmpv 0.42.0](https://github.com/mpv-player/mpv/releases/tag/v0.42.0)。如果应用目录已有 `libmpv-2.dll`，可直接启动。无需另装 mpv、FFmpeg 或解码包。

## 从源码准备依赖

在项目根目录打开 PowerShell 5.1 或更高版本，运行以下命令。

```powershell
.\tools\Get-Mpv.ps1
```

脚本下载约 54 MB 的[官方 Windows x64 LGPL 压缩包](https://github.com/mpv-player/mpv/releases/download/v0.42.0/libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip)。它会先校验压缩包，再校验解压后的 `libmpv-2.dll` 和 `LICENSE.LGPL`，最后将两者移入 `native\win-x64`。重复运行会校验已有文件。若发现不同版本，脚本会停止，方便你先备份自己的文件。无需管理员权限。

如果当前机器无法访问 GitHub，可以预先下载同一份压缩包，再指定本地路径。可选参数 `-Destination` 可以把这两个文件放在指定目录。

```powershell
.\tools\Get-Mpv.ps1 -ArchivePath 'D:\Downloads\libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip'
```

## 文件核验

| 文件 | SHA-256 |
| --- | --- |
| 官方 ZIP | `8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce` |
| libmpv-2.dll | `94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4` |
| LICENSE.LGPL | `72b672113d642cbb8ef5dcc76938db801983c56e50b1400ab930f1a64d6dc8d9` |

该 DLL 是 x86-64 的 PE32+ 文件，客户端 API 版本为 2.6。其直接导入表中只有 Windows 系统组件。实际的硬件解码、音频输出和 HDR 表现仍取决于驱动及设备。当前安装脚本只提取普通文件播放所需的 DLL 及许可文本，未安装蓝光 BD-J 菜单所用的 Java 文件。

## 版权、源码和再分发

- libmpv 由 mpv 及相关项目贡献者开发。本项目使用官方 LGPL 构建，保留未经修改、可单独替换的 DLL。参阅 [mpv 源码](https://github.com/mpv-player/mpv/tree/v0.42.0)、[版权说明](https://github.com/mpv-player/mpv/blob/v0.42.0/Copyright)、[LGPL 2.1 许可文本](https://github.com/mpv-player/mpv/blob/v0.42.0/LICENSE.LGPL)及[构建脚本](https://github.com/mpv-player/mpv/blob/v0.42.0/ci/build-mingw64-full.sh)。
- 此 DLL 内含 FFmpeg 项目贡献者开发的编解码库，版本为 [baa68e6](https://github.com/FFmpeg/FFmpeg/tree/baa68e68b34e2de912eb7e94342cebd2545f05ed)。其中 libavcodec 声明适用 LGPL 3 或更新版本。请一并阅读 [FFmpeg 许可说明](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/LICENSE.md)、[LGPL 3](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.LGPLv3) 和 [GPL 3](https://github.com/FFmpeg/FFmpeg/blob/baa68e6/COPYING.GPLv3)。
- 若要对外发布，请先核对构建所含的全部第三方依赖及其条款，保留相应声明和许可文本，按各项许可提供对应源码、构建材料及替换库的方式。官方压缩包里的单份许可文本无法覆盖所有依赖。
