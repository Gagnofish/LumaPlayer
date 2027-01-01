"""Check the unpackaged x64 payload without loading Windows libraries on the build host."""
import hashlib
import json
from pathlib import Path
import struct
import sys
import xml.etree.ElementTree as ET

root = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("artifacts/LumaPlayer")
files = {f.name.casefold() for f in root.iterdir() if f.is_file()}
for filename in ["LumaPlayer.exe", "libmpv-2.dll", "Microsoft.ui.xaml.dll", "hostfxr.dll"]:
    data = (root / filename).read_bytes()
    pe_offset, = struct.unpack_from("<I", data, 60)
    assert data[pe_offset:pe_offset + 6] == b"PE\0\0\x64\x86", filename

mpv = (root / "libmpv-2.dll").read_bytes()
assert hashlib.sha256(mpv).hexdigest() == "94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4"
for name in ["mpv_initialize", "mpv_command_async", "mpv_wait_event", "mpv_terminate_destroy"]:
    assert name.encode() + b"\0" in mpv
print("PASS x64 native libraries and libmpv distribution digest")

exe = (root / "LumaPlayer.exe").read_bytes()
start = exe.index(b"<assembly ")
end = exe.index(b"</assembly>", start) + len(b"</assembly>")
manifest = ET.fromstring(exe[start:end])
registered = [node.attrib["name"] for node in manifest.findall("{*}file")]
for name in registered:
    assert name.casefold() in files, name
classes = [item.attrib["name"] for item in manifest.iter() if item.tag.endswith("}activatableClass")]
assert "Microsoft.UI.Xaml.Controls.XamlControlsResources" in classes
assert len(classes) == len(set(classes))
assert b"PerMonitorV2" in exe[start:end]
print(f"PASS manifest, {len(classes)} WinRT classes in {len(registered)} servers")

deps = json.loads((root / "LumaPlayer.deps.json").read_bytes())
graph = deps["targets"][deps["runtimeTarget"]["name"]]
for library in graph.values():
    for key in ["native", "runtime"]:
        for name in library.get(key, {}):
            assert Path(name).name.casefold() in files, name
for name in ["Assets/Lake.png", "Assets/Mark.png", "Assets/Luma.ico", "Microsoft.UI.Xaml.Controls.pri",
             "Microsoft.UI.pri", "Microsoft.WindowsAppRuntime.pri", "LICENSE.LGPL"]:
    assert (root / name).stat().st_size > 0
assert any((root / f).is_file() for f in ("resources.pri", "LumaPlayer.pri"))
print("PASS managed and native dependency list, assets and WinUI resources")
