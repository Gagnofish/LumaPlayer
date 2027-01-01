"""Write per-user capabilities for Windows Default Apps without choosing defaults."""
import json
from pathlib import Path
import re


def write_associations(output):
    source = Path(__file__).resolve().parents[1] / "src/Luma.Core/MediaFormats.json"
    formats = json.loads(source.read_text(encoding="utf-8"))
    if set(formats) != {"Video", "Music", "Pictures"}:
        raise ValueError("Each media category needs a matching Settings button")
    lines = ["[Registry]"]
    seen = set()

    def value(path, key, data, flags=""):
        escaped = data.replace('"', '""')
        row = (f'Root: HKCU; Subkey: "{path}"; ValueType: string; '
               f'ValueName: "{key}"; ValueData: "{escaped}"')
        lines.append(row + (f"; Flags: {flags}" if flags else ""))

    # Each capability advertises just one group. Do not write the default
    # value under an extension or touch the user's Explorer selections.
    command = r'"{app}\LumaPlayer.exe" "%1"'
    icon = r'"{app}\LumaPlayer.exe",0'
    for group, extensions in formats.items():
        name = f"Luma Player - {group}"
        caps = rf"Software\Gagnofish\LumaPlayer\Capabilities\{group}"
        prog_id = f"LumaPlayer.{group}"
        handler = rf"Software\Classes\{prog_id}"
        value(r"Software\RegisteredApplications", name, caps, "uninsdeletevalue")
        value(caps, "ApplicationName", name, "uninsdeletekey")
        value(caps, "ApplicationDescription", f"Open {group.lower()} files in Luma Player.")
        value(caps, "ApplicationIcon", icon)
        value(handler, "", name, "uninsdeletekey")
        value(handler + r"\DefaultIcon", "", icon)
        value(handler + r"\shell\open\command", "", command)
        value(handler + r"\Application", "ApplicationName", "Luma Player")
        value(handler + r"\Application", "ApplicationIcon", icon)
        for ext in extensions:
            if not re.fullmatch(r"\.[a-z0-9]{1,8}", ext) or ext in seen:
                raise ValueError(f"Invalid or duplicate extension: {ext}")
            seen.add(ext)
            value(caps + r"\FileAssociations", ext, prog_id)
            value(rf"Software\Classes\{ext}\OpenWithProgids", prog_id, "",
                  "uninsdeletevalue uninsdeletekeyifempty")
    output.write_text("\n".join(lines) + "\n", encoding="utf-8-sig")
