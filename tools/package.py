"""Create a private test ZIP from a checked, self-contained publish directory."""
import json
from pathlib import Path
from subprocess import run
import sys
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
artifacts = root / "artifacts"
app = artifacts / "LumaPlayer"
sample = artifacts / "Luma-test.mkv"
run([sys.executable, root / "tools/check-publish.py", app], check=True)
assets = json.loads((root / "src/LumaPlayer/obj/project.assets.json").read_text(encoding="utf-8-sig"))
config = json.loads((app / "LumaPlayer.runtimeconfig.json").read_text(encoding="utf-8-sig"))
frameworks = config["runtimeOptions"]["includedFrameworks"]
version = next(f["version"] for f in frameworks if f["name"] == "Microsoft.NETCore.App")
runtime = Path("microsoft.netcore.app.runtime.win-x64") / version
runtime_path = next(p for base in assets["packageFolders"] if (p := Path(base) / runtime).exists())
archive = artifacts / "LumaPlayer-0.1-win-x64.zip"
with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=6) as z:
    for path in sorted(app.rglob("*")):
        if not path.is_file() or path.suffix.lower() == ".pdb":
            continue
        z.write(path, path.relative_to(app))
    for name in ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]:
        z.write(runtime_path / name, "licenses/DotNet." + name)
    z.write(sample, sample.name)
with ZipFile(archive) as z:
    assert len({p.casefold() for p in z.namelist()}) == len(z.namelist())
    assert z.testzip() is None
    print(f"PASS {archive.name}: {len(z.namelist())} entries, {archive.stat().st_size:,} bytes")
