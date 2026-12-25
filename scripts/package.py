#!/usr/bin/env python3
"""Package only the plugin's own files, without PowerToys dependency DLLs."""
import argparse
import hashlib
import json
import re
import struct
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED, ZipInfo

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path)
    parser.add_argument("--output", type=Path, default=ROOT / "dist")
    parser.add_argument("--expected-tag")
    args = parser.parse_args()
    lock = json.loads((ROOT / "powertoys.lock.json").read_text(encoding="utf-8"))
    build = args.build or ROOT / "src/PathSwitch.Run/bin/Release" / lock["runtime"]["target_framework"]
    source = json.loads((ROOT / "src/PathSwitch.Run/plugin.json").read_text(encoding="utf-8"))
    manifest = json.loads((build / "plugin.json").read_text(encoding="utf-8"))
    if manifest != source:
        raise SystemExit("Build manifest differs from source; rebuild before packaging.")
    version = manifest["Version"]
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise SystemExit("Expected a three-component release version.")
    if args.expected_tag and args.expected_tag != f"v{version}":
        raise SystemExit("Release tag does not match plugin.json.")
    names = {"plugin.json", manifest["ExecuteFileName"], manifest["IcoPathDark"], manifest["IcoPathLight"]}
    for name in names:
        if not (build / name).is_file():
            raise SystemExit(f"Missing build output: {name}")
    dll = (build / manifest["ExecuteFileName"]).read_bytes()
    pe_offset = struct.unpack_from("<I", dll, 60)[0]
    if dll[:2] != b"MZ" or dll[pe_offset:pe_offset + 6] != b"PE\0\0\x64\x86":
        raise SystemExit("Expected a Windows x64 plugin DLL.")
    args.output.mkdir(parents=True, exist_ok=True)
    archive = args.output / f"PathSwitch-PowerToysRun-{version}-x64.zip"
    with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=9) as package:
        for name in sorted(names | {"LICENSE"}):
            info = ZipInfo(f"PathSwitch/{name}", date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = ZIP_DEFLATED
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            path = ROOT / "LICENSE" if name == "LICENSE" else build / name
            package.writestr(info, path.read_bytes(), compresslevel=9)
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    archive.with_suffix(".zip.sha256").write_text(
        f"{digest}  {archive.name}\n", encoding="utf-8", newline="\n")
    print(archive)


if __name__ == "__main__":
    main()
