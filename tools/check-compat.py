"""Read the .NET single-file bundle and verify all embedded file payloads."""
from pathlib import Path
import io
import json
import struct
import sys
import zlib

exe = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("artifacts/compat/LumaPlayer-Compat.exe")
data = exe.read_bytes()
pe = struct.unpack_from("<I", data, 60)[0]
assert data[pe:pe+6] == b"PE\0\0\x64\x86"
signature = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
start = struct.unpack_from("<q", data, data.index(signature) - 8)[0]
stream = io.BytesIO(data[start:])


def string():
    length = shift = 0
    while True:
        b = stream.read(1)[0]
        length |= (b & 127) << shift
        if b < 128:
            return stream.read(length).decode()
        shift += 7


version, minor, total = struct.unpack("<III", stream.read(12))
assert version == 6
string()
stream.read(40)
files = set()
for _ in range(total):
    offset, size, compressed, kind = struct.unpack("<qqqB", stream.read(25))
    name = string()
    assert name not in files
    files.add(name)
    block = data[offset:offset+(compressed or size)]
    if compressed:
        block = zlib.decompress(block, -15)
    assert len(block) == size, name
    if name == "LumaPlayer-Compat.dll":
        for notice in ("Notices.DotNet.txt", "Notices.COPYING.LGPLv3", "Notices.libmpv.md",
                       "Notices.FluentSystemIcons.txt", "Notices.LumaFallback.txt"):
            assert notice.encode() in block, notice
        for marker in ("playershell.baml", "assets/welcome.png", "assets/mark.png", "fonts/lumafallback.otf"):
            assert marker.encode("utf-16le") in block, marker
    if name == "LumaPlayer-Compat.runtimeconfig.json":
        frameworks = json.loads(block)["runtimeOptions"]["includedFrameworks"]
        assert any(f["name"] == "Microsoft.WindowsDesktop.App" for f in frameworks)
for item in ("LumaPlayer-Compat.dll", "Luma.Core.dll", "PresentationFramework.dll", "PresentationCore.dll",
             "LumaPlayer-Compat.runtimeconfig.json", "LumaPlayer-Compat.deps.json", "wpfgfx_cor3.dll"):
    assert item in files, item
assert not files.intersection({"Microsoft.WinUI.dll", "libmpv-2.dll", "Microsoft.WindowsAppRuntime.dll"})
print(f"PASS x64 WPF bundle, including UI, runtime and {total} verified files")
