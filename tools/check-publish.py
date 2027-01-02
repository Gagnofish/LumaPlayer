"""Check the unpackaged x64 payload without loading Windows libraries on the build host."""
import re
import json
from pathlib import Path
import struct
import sys
import xml.etree.ElementTree as ET

root = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("artifacts/winui")
files = {f.name.casefold() for f in root.iterdir() if f.is_file()}
for filename in ["LumaPlayer.exe", "Microsoft.ui.xaml.dll", "hostfxr.dll"]:
    data = (root / filename).read_bytes()
    pe_offset, = struct.unpack_from("<I", data, 60)
    assert data[pe_offset:pe_offset + 6] == b"PE\0\0\x64\x86", filename

assert "libmpv-2.dll" not in files, "Start from a clean distribution directory"
print("PASS x64 native libraries, no bundled mpv")

exe = (root / "LumaPlayer.exe").read_bytes()
xml = re.search(rb"<(?:\w+:)?assembly\s.+?</(?:\w+:)?assembly>", exe, re.S)
assert xml, "No embedded WinRT manifest"
manifest = ET.fromstring(xml.group())
registered = [node.attrib["name"] for node in manifest.findall("{*}file")]
for name in registered:
    assert name.casefold() in files, name
classes = [item.attrib["name"] for item in manifest.iter() if item.tag.endswith("}activatableClass")]
assert "Microsoft.UI.Xaml.Controls.XamlControlsResources" in classes
assert len(classes) == len(set(classes))
assert b"PerMonitorV2" in xml.group()
print(f"PASS manifest, {len(classes)} WinRT classes in {len(registered)} servers")

deps = json.loads((root / "LumaPlayer.deps.json").read_bytes())
graph = deps["targets"][deps["runtimeTarget"]["name"]]
for library in graph.values():
    for key in ["native", "runtime"]:
        for name in library.get(key, {}):
            assert Path(name).name.casefold() in files, name
for name in ["Interop.UIAutomationClient.dll", "licenses/UIAutomationClient.LICENSE.txt",
             "Assets/LumaFallback.otf", "licenses/fonts/LumaFallback.txt", "licenses/fluent/FluentSystemIcons.txt",
             "Assets/Welcome.png", "Assets/Mark.png", "Assets/Luma.ico", "Microsoft.UI.Xaml.Controls.pri",
             "Microsoft.UI.pri", "Microsoft.WindowsAppRuntime.pri", "licenses/libmpv/COPYING.LGPLv3"]:
    assert (root / name).stat().st_size > 0
assert any((root / f).is_file() for f in ("resources.pri", "LumaPlayer.pri"))
print("PASS managed and native dependency list, assets and WinUI resources")
