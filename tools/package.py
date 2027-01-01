"""Package Windows builds from clean publish directories, without redistributing mpv."""
import json
import hashlib
import os
from pathlib import Path
import shutil
from subprocess import run
import sys
from xml.etree import ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
artifacts = root / "artifacts"
app = artifacts / "winui"
compat = artifacts / "compat/LumaPlayer-Compat.exe"
sample = artifacts / "Luma-test.mkv"
dest = artifacts / "release"
dest.mkdir(exist_ok=True)
version = ET.parse(root / "Directory.Build.props").findtext("PropertyGroup/Version")
if os.getenv("GITHUB_REF_TYPE") == "tag" and os.getenv("GITHUB_REF_NAME") != "v" + version:
    sys.exit("Release tag must match Directory.Build.props")
run([sys.executable, root / "tools/check-publish.py", app], check=True)
run([sys.executable, root / "tools/check-compat.py", compat], check=True)

assets = json.loads((root / "src/Luma.Compat/obj/project.assets.json").read_text(encoding="utf-8-sig"))
config = json.loads((app / "LumaPlayer.runtimeconfig.json").read_text(encoding="utf-8-sig"))
runtime_version = next(f["version"] for f in config["runtimeOptions"]["includedFrameworks"]
                       if f["name"] == "Microsoft.NETCore.App")


def pack(name):
    relative = Path(f"microsoft.{name}.app.runtime.win-x64") / runtime_version
    return next(folder for base in assets["packageFolders"] if (folder := Path(base) / relative).exists())


archive = dest / "LumaPlayer-win-x64.zip"
with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=5) as z:
    for path in sorted(app.rglob("*")):
        if not path.is_file() or path.suffix.lower() == ".pdb":
            continue
        if path.name.lower() == "libmpv-2.dll":
            sys.exit("Native player binaries must be installed separately")
        z.write(path, path.relative_to(app))
    for name in ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]:
        z.write(pack("netcore") / name, "licenses/DotNet." + name)
    z.write(pack("windowsdesktop") / "LICENSE", "licenses/WindowsDesktop.LICENSE.txt")
    z.write(compat, compat.name)
    z.write(root / "tools/Diagnose.cmd", "Diagnose.cmd")
    z.write(sample, sample.name)
with ZipFile(archive) as z:
    assert len({p.casefold() for p in z.namelist()}) == len(z.namelist())
    assert z.testzip() is None
    print(f"PASS {archive.name}: {len(z.namelist())} entries, {archive.stat().st_size:,} bytes")

shutil.copyfile(compat, dest / compat.name)
source = dest / "LumaPlayer-Source.zip"
run(["git", "archive", "--format=zip", "--prefix=LumaPlayer/", "-o", source, "HEAD"], cwd=root, check=True)
with ZipFile(source) as z:
    assert z.testzip() is None and "LumaPlayer/LumaPlayer.slnx" in z.namelist()
with (dest / "SHA256SUMS.txt").open("w", encoding="ascii", newline="\n") as sums:
    for path in [archive, dest / compat.name, source]:
        with path.open("rb") as f:
            sums.write(f"{hashlib.file_digest(f, 'sha256').hexdigest()}  {path.name}\n")
