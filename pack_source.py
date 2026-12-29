# SPDX-License-Identifier: MIT
"""Create the source-only archive. No directory walks, model files or host binaries."""
import argparse
import hashlib
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parent
FILES = (
    "LICENSE", "README.md", ".gitignore", ".gitattributes",
    "build.ps1", "pack_source.py", "src/DesertActors.cs", "src/RoomPolicy.cs",
    "examples/LocalRoom.cs", "examples/Preview.cs", "tests/Check.cs",
    "official/Armory.txt",
    "official/Gear.cs",
    "official/Hall.cs",
    "official/Rules.txt",
    "official/RoomAdapter.py",
    "official/Assistant.cs",
    "official/Checks.cs",
    "official/Inspection.cs",
    "official/Installer.cs",
    "official/Lobby.cs",
    "official/OfficialClient.cs",
    "official/Start.cs",
    "official/build.ps1",
    "official/package.ps1",
    "official/README.md",
    "official/玩家说明.txt",
    "official/LICENSE",
    "local/Assistant.cs",
    "local/build.ps1",
    "local/Hall.cs",
    "local/Inspection.cs",
    "local/Lobby.cs",
    "local/RoomAdapter.py",
    "local/project_hall.py",
    "local/room.py",
    "local/RoomPins.cs",
    "local/Rules.txt",
    "local/Start.cs",
    "local/使用说明.txt",
    "local/玩家说明.txt",
    "local/README.md",
)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    output = parser.parse_args().output
    if output.suffix.lower() != ".zip":
        parser.error("Choose a new .zip file")
    entries = {}
    for rel in FILES:
        path = ROOT / rel
        if path.resolve(strict=True) != path or not path.is_file() or path.stat().st_size > 131072:
            raise ValueError(rel)
        raw = path.read_bytes()
        text = raw.decode("utf-8-sig")
        if "\x00" in text or (path.suffix in (".cs", ".py", ".ps1") and
                              "SPDX-License-Identifier: MIT" not in text.splitlines()[0]):
            raise ValueError(rel)
        entries["DesertInference/" + rel] = raw
    with zipfile.ZipFile(output, "x") as archive:
        for name, data in entries.items():
            info = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(output) as archive:
        if archive.namelist() != list(entries) or any(archive.read(n) != b for n, b in entries.items()):
            raise ValueError("Archive verification failed")
    print(hashlib.sha256(output.read_bytes()).hexdigest(), output)


if __name__ == "__main__":
    main()
