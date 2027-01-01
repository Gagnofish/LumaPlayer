"""Compile the per-user Windows installer from the two self-contained publishes."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
from subprocess import run
import sys
from tempfile import TemporaryDirectory
from urllib.request import urlopen
from xml.etree import ElementTree as ET

root = Path(__file__).resolve().parents[1]
artifacts = root / "artifacts"
app = artifacts / "winui"
compat = artifacts / "compat/LumaPlayer-Compat.exe"
sample = artifacts / "Luma-test.mkv"
dest = artifacts / "installer"
version = ET.parse(root / "Directory.Build.props").findtext("PropertyGroup/Version")
if not version or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
    sys.exit("Expected a numeric Player version with three components")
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


def stage(folder):
    # Never copy local playback engines or user caches to the installer.
    for path in sorted(app.rglob("*")):
        if not path.is_file() or path.suffix.lower() == ".pdb":
            continue
        if path.name.casefold() == "libmpv-2.dll":
            sys.exit("Native player binaries must be installed separately")
        target = folder / path.relative_to(app)
        target.parent.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(path, target)
    for name in ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]:
        shutil.copyfile(pack("netcore") / name, folder / ("licenses/DotNet." + name))
    shutil.copyfile(pack("windowsdesktop") / "LICENSE", folder / "licenses/WindowsDesktop.LICENSE.txt")
    for path in [compat, root / "tools/Diagnose.cmd", sample]:
        shutil.copyfile(path, folder / path.name)


def compiler_path():
    # GitHub's windows-2025 image includes Inno Setup 6.
    path = shutil.which("ISCC.exe")
    if path:
        return Path(path)
    for key in ["ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA"]:
        if key in os.environ:
            base = Path(os.environ[key])
            if key == "LOCALAPPDATA":
                base /= "Programs"
            compiler = base / "Inno Setup 6/ISCC.exe"
            if compiler.is_file():
                return compiler
    sys.exit("Install Inno Setup 6.7.1 or put ISCC.exe on PATH")


def chinese_messages(compiler, workspace):
    # The translation became bundled after Inno Setup 6.7.1.
    bundled = compiler.parent / "Languages/ChineseSimplified.isl"
    if bundled.is_file():
        return bundled
    source = ("https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_1/"
              "Files/Languages/Unofficial/ChineseSimplified.isl")
    with urlopen(source, timeout=30) as response:
        data = response.read(256 * 1024)
    if hashlib.sha256(data).hexdigest() != "7d544b9bb1d142cfa11f2e5d3cc8abe2e55f8e066c5124e3772675aa236e1278":
        sys.exit("Inno Setup Chinese translation integrity check failed")
    messages = workspace / "ChineseSimplified.isl"
    messages.write_bytes(data)
    return messages


compiler = compiler_path()
with TemporaryDirectory(dir=artifacts, prefix="setup-") as temporary:
    workspace = Path(temporary)
    payload = workspace / "payload"
    stage(payload)
    messages = chinese_messages(compiler, workspace)
    run([compiler, "/Qp", f"/DPlayerVersion={version}", f"/DPayload={payload}",
         f"/DChineseMessages={messages}", f"/O{workspace}", root / "tools/LumaPlayer.iss"], check=True)
    setup = workspace / "LumaPlayer-Setup-x64.exe"
    with setup.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    dest.mkdir(exist_ok=True)
    setup.replace(dest / setup.name)
    (dest / "SHA256SUMS.txt").write_text(f"{digest}  {setup.name}\n", encoding="ascii", newline="\n")
    print(f"PASS {setup.name}: {digest}")
