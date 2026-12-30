#!/usr/bin/env python3
"""Fetch verified PowerToys reference files without installing PowerToys."""
import argparse
import hashlib
import json
import mmap
import ntpath
import os
import re
import shutil
import struct
import subprocess
import tempfile
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_LOCK = ROOT / "powertoys.lock.json"
GITHUB = "https://github.com/microsoft/PowerToys/releases/download/"
LATEST = "https://api.github.com/repos/microsoft/PowerToys/releases/latest"
CAB_HEADER = struct.Struct("<4sIIIII BB HHHHH")
OLE_MAGIC = bytes.fromhex("d0cf11e0a1b11ae1")
SAFE_MEMBER = re.compile(r"[A-Za-z0-9_.-]+")
WINDOWS_DEVICE = re.compile(r"CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]", re.IGNORECASE)
VERSION = re.compile(r"\d+\.\d+\.\d+(?:\.\d+)?")
SHA256 = re.compile(r"[0-9a-f]{64}")
# GitHub's official release assets may be redirected to these HTTPS hosts.
DOWNLOAD_HOSTS = {"github.com", "api.github.com", "release-assets.githubusercontent.com",
                  "objects.githubusercontent.com"}


def validate_url(url):
    parsed = urllib.parse.urlsplit(url)
    if (parsed.scheme != "https" or parsed.hostname not in DOWNLOAD_HOSTS
            or parsed.username or parsed.password or parsed.port not in (None, 443)):
        raise ValueError("Download is not on an approved GitHub HTTPS host")


class GitHubRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        validate_url(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def open_github(url):
    validate_url(url)
    request = urllib.request.Request(url, headers={"User-Agent": "PathSwitch-PowerToysRun"})
    return urllib.request.build_opener(GitHubRedirect()).open(request, timeout=120)


def validate_member(name):
    if (not SAFE_MEMBER.fullmatch(name) or name.startswith("-") or name.endswith(".")
            or WINDOWS_DEVICE.fullmatch(name.split(".", 1)[0])):
        raise ValueError(f"Unsupported archive entry: {name!r}")
    return name


def installer_url(lock):
    version = lock["powertoys_version"]
    filename = lock["installer"]["filename"]
    digest = lock["installer"]["sha256"]
    if not VERSION.fullmatch(version):
        raise ValueError("Invalid PowerToys version")
    if filename not in {f"PowerToysSetup-{version}-x64.exe",
                        f"PowerToysSetup-{version}.0-x64.exe"}:
        raise ValueError("Expected the official machine-wide x64 installer")
    if not SHA256.fullmatch(digest):
        raise ValueError("Invalid installer SHA-256")
    return f"{GITHUB}v{version}/{filename}"


def read_lock(path):
    lock = json.loads(path.read_text(encoding="utf-8"))
    installer_url(lock)
    refs = lock["references"]
    if not refs or len(set(refs)) != len(refs):
        raise ValueError("Invalid reference file list")
    for name in refs:
        validate_member(name)
    return lock


def latest_candidate(release, baseline):
    if release.get("draft") or release.get("prerelease"):
        raise ValueError("Expected a published stable PowerToys release")
    tag = release.get("tag_name", "")
    if not tag.startswith("v") or not VERSION.fullmatch(tag[1:]):
        raise ValueError(f"Unexpected release tag: {tag!r}")
    version = tag[1:]
    # Avoid large downloads when the production target is already current.
    if version == baseline["powertoys_version"]:
        return None
    allowed = {f"PowerToysSetup-{version}-x64.exe", f"PowerToysSetup-{version}.0-x64.exe"}
    assets = [a for a in release.get("assets", []) if a.get("name") in allowed]
    if len(assets) != 1:
        raise ValueError("Cannot uniquely identify the official machine-wide x64 asset")
    asset = assets[0]
    digest = asset.get("digest") or ""
    if not digest.startswith("sha256:") or not SHA256.fullmatch(digest[7:]):
        raise ValueError("No valid SHA-256 in release metadata; review and pin manually")
    candidate = {
        "powertoys_version": version,
        "installer": {"filename": asset["name"], "sha256": digest[7:]},
        "runtime": dict(baseline["runtime"]),
        "references": list(baseline["references"]),
    }
    if asset.get("browser_download_url") != installer_url(candidate):
        raise ValueError("Unexpected release asset URL")
    return candidate


def download(lock, destination):
    with open_github(installer_url(lock)) as source, destination.open("wb") as target:
        shutil.copyfileobj(source, target)


def verify_installer(path, lock):
    with path.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    if digest != lock["installer"]["sha256"]:
        raise ValueError(f"Installer SHA-256 mismatch: {digest}")


def cabinet_header(data, offset):
    if offset < 0 or offset + CAB_HEADER.size > len(data):
        return None
    magic, r1, size, r2, files_offset, r3, minor, major, folders, files, *_ = (
        CAB_HEADER.unpack_from(data, offset))
    if (magic != b"MSCF" or r1 or r2 or r3 or major != 1 or minor != 3
            or not folders or not files or not CAB_HEADER.size <= files_offset < size
            or offset + size > len(data)):
        return None
    return size


def find_cabinets(installer):
    """Discover structurally valid embedded CABs, biggest first."""
    with installer.open("rb") as source, mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as data:
        pos = 0
        found = []
        while (offset := data.find(b"MSCF", pos)) >= 0:
            size = cabinet_header(data, offset)
            if size:
                found.append((offset, size))
            pos = offset + 4
    return sorted(found, key=lambda item: (-item[1], item[0]))


def copy_cabinet(installer, offset, size, destination):
    # Validate the fixed boundaries before copying a pinned layout as well.
    with installer.open("rb") as source, mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as data:
        if cabinet_header(data, offset) != size:
            raise ValueError("Unexpected or truncated installer CAB")
        source.seek(offset)
        with destination.open("wb") as target:
            remaining = size
            while remaining:
                chunk = source.read(min(remaining, 1024 * 1024))
                if not chunk:
                    raise ValueError("Truncated installer CAB")
                target.write(chunk)
                remaining -= len(chunk)


def seven_zip_list(seven_zip, archive):
    result = subprocess.run([seven_zip, "l", "-slt", "-ba", "-sccUTF-8", "--", str(archive)],
                            check=True, capture_output=True, encoding="utf-8", errors="strict")
    return [line.removeprefix("Path = ") for line in result.stdout.splitlines()
            if line.startswith("Path = ")]


def extract(seven_zip, archive, output, *members):
    output.mkdir(parents=True, exist_ok=True)
    for name in members:
        validate_member(name)
    subprocess.run([seven_zip, "e", f"-o{output}", "-y", "-bd", "-bso0", "-bsp0",
                    "--", str(archive), *members], check=True)
    for name in members:
        if not (output / name).is_file():
            raise ValueError(f"Archive entry not extracted: {name}")


def extract_pinned(seven_zip, installer, lock, work, stage):
    layout = lock["verified_layout"]
    bundle = work / "bundle.cab"
    copy_cabinet(installer, layout["cab_offset"], layout["cab_size"], bundle)
    extract(seven_zip, bundle, work / "bundle", layout["msi_entry"])
    msi = work / "bundle" / layout["msi_entry"]
    entries = layout["cabinet_members"]
    pairs = [(target, source) for members in entries.values() for target, source in members.items()]
    if sorted(target for target, _ in pairs) != sorted(lock["references"]):
        raise ValueError("Pinned layout does not match reference list")
    for cab, members in entries.items():
        extract(seven_zip, msi, work / "msi", cab)
        dest = work / "members" / cab
        extract(seven_zip, work / "msi" / cab, dest, *members.values())
        for target, source in members.items():
            shutil.copy2(dest / source, stage / validate_member(target))
    return layout


def matches_reference(path, target):
    """Match a plain or WiX-prefixed filename, using case-folded inputs."""
    # Match the final component even of malformed UNC-like paths. Callers
    # validate the original entry, not this basename, before extraction.
    name = ntpath.basename(path) or path.replace("\\", "/").rsplit("/", 1)[-1]
    # Include Windows trailing-dot/space aliases in discovery so that their
    # invalid archive names are rejected rather than silently ignored.
    name = name.rstrip(" .")
    return name == target or name.endswith("_" + target)


def matching_members(paths, refs):
    """Prefer the unique base application file among duplicate WiX names."""
    found = {}
    for target in refs:
        name = target.casefold()
        matches = [validate_member(p) for p in paths
                   if matches_reference(p.casefold(), name)]
        if len(matches) > 1:
            # PowerToys includes copies of shared assemblies in other
            # components (e.g. WinUI3 and LightSwitch). The previously
            # verified Run references come from the base applications.
            base = [p for p in matches
                    if p.casefold() == "baseapplicationsfiles_file_" + name]
            if len(base) != 1:
                raise ValueError(f"Ambiguous reference file: {target}: {matches!r}")
            matches = base
        if matches:
            found[target] = matches[0]
    return found


def discover_msi(seven_zip, msi, refs, work, stage):
    # Inspect all embedded .cab entries, including nonstandard names. Do not
    # silently skip a CAB merely because its name is unsafe to extract.
    cabs = [validate_member(p) for p in seven_zip_list(seven_zip, msi)
            if p.casefold().rstrip(" .").endswith(".cab")]
    if len(cabs) != len({cab.casefold() for cab in cabs}):
        raise ValueError("Duplicate MSI cabinet names")
    cabdir = work / "cabinets"
    targets = [target.casefold() for target in refs]
    locations = {}
    for cab in cabs:
        archive = cabdir / cab
        extract(seven_zip, msi, cabdir, cab)
        try:
            for path in seven_zip_list(seven_zip, archive):
                name = path.casefold()
                if any(matches_reference(name, target) for target in targets):
                    locations.setdefault(validate_member(path), []).append(cab)
        finally:
            archive.unlink()
    # Keep only matching names and their locations, preserving repeated
    # occurrences even when the exact same name appears in multiple CABs.
    found = matching_members([p for p, cabinets in locations.items() for _ in cabinets], refs)
    if set(found) != set(refs):
        raise ValueError(f"MSI lacks required references: {sorted(set(refs) - set(found))}")
    selected = {}
    for target, source in found.items():
        # A selected name is guaranteed to have exactly one location.
        cab, = locations[source]
        selected.setdefault(cab, {})[target] = source

    # Re-extract only the selected CABs, one at a time, after resolving all
    # references. This bounds temporary CAB storage to the largest single CAB.
    layout = {}
    for cab in cabs:
        if cab not in selected:
            continue
        matches = selected[cab]
        archive = cabdir / cab
        extract(seven_zip, msi, cabdir, cab)
        try:
            members = work / "members" / cab
            extract(seven_zip, archive, members, *matches.values())
            for target, source in matches.items():
                shutil.copy2(members / source, stage / target)
            layout[cab] = matches
        finally:
            archive.unlink()
    return layout


def extract_discovered(seven_zip, installer, lock, work, stage):
    failures = []
    for number, (offset, size) in enumerate(find_cabinets(installer)):
        with tempfile.TemporaryDirectory(prefix=f"cab-{number}-", dir=work) as tmp:
            tmp = Path(tmp)
            bundle = tmp / "bundle.cab"
            try:
                copy_cabinet(installer, offset, size, bundle)
                entries = [p for p in seven_zip_list(seven_zip, bundle)
                           if re.fullmatch(r"a[0-9]+|[A-Za-z0-9_.-]+\.msi", p, re.IGNORECASE)]
                entries.sort(key=lambda p: (p != "a2", p))
                for entry in entries:
                    with tempfile.TemporaryDirectory(prefix="msi-", dir=tmp) as folder:
                        folder = Path(folder)
                        try:
                            extract(seven_zip, bundle, folder, entry)
                            msi = folder / entry
                            with msi.open("rb") as stream:
                                if stream.read(8) != OLE_MAGIC:
                                    continue
                            staged = folder / "refs"
                            staged.mkdir()
                            layout = discover_msi(seven_zip, msi, lock["references"], folder, staged)
                            for ref in lock["references"]:
                                shutil.copy2(staged / ref, stage / ref)
                            return {"cab_offset": offset, "cab_size": size, "msi_entry": entry,
                                    "cabinet_members": layout}
                        except (ValueError, OSError, subprocess.CalledProcessError) as exc:
                            failures.append(f"{entry}: {exc}")
            except (ValueError, OSError, subprocess.CalledProcessError) as exc:
                failures.append(f"CAB at {offset}: {exc}")
    raise ValueError("Could not discover a complete PowerToys MSI layout. "
                     "Review the installer structure. " + "; ".join(failures[-4:]))


def runtime_info(refs):
    path = refs / "PowerToys.PowerLauncher.runtimeconfig.json"
    runtime = json.loads(path.read_text(encoding="utf-8-sig"))["runtimeOptions"]
    frameworks = [*runtime.get("includedFrameworks", []), *runtime.get("frameworks", [])]
    if runtime.get("framework"):
        frameworks.append(runtime["framework"])
    versions = {f["name"]: f["version"] for f in frameworks}
    core = versions.get("Microsoft.NETCore.App")
    desktop = versions.get("Microsoft.WindowsDesktop.App")
    if not core or not desktop or core != desktop:
        raise ValueError("Unexpected PowerToys .NET framework versions")
    return runtime["tfm"], desktop


def verify_runtime(refs, lock, *, candidate=False):
    tfm, version = runtime_info(refs)
    expected = lock["runtime"]
    print(f"PowerToys runtime: {tfm} ({version})")
    if tfm != expected["tfm"]:
        raise ValueError(f"Runtime changed from {expected['tfm']} to {tfm}; review the SDK and target")
    if candidate:
        expected["framework_version"] = version
    elif version != expected["framework_version"]:
        raise ValueError("PowerToys runtime version differs from lock")


def verify_existing(output, lock):
    expected = f"{lock['powertoys_version']}\n{lock['installer']['sha256']}\n"
    if (output / "version.txt").read_text(encoding="utf-8") != expected:
        raise ValueError("Reference directory version/hash does not match the lock")
    for name in lock["references"]:
        if not (output / name).is_file():
            raise ValueError(f"Missing file: {name}")
    verify_runtime(output, lock)


def github_output(name, value):
    if path := os.environ.get("GITHUB_OUTPUT"):
        with open(path, "a", encoding="utf-8") as stream:
            stream.write(f"{name}={value}\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--lock", type=Path, default=DEFAULT_LOCK)
    parser.add_argument("--installer", type=Path, help="Existing official machine-wide x64 installer")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--seven-zip", help="Path to 7zz or 7z executable")
    parser.add_argument("--latest", action="store_true", help="Probe latest stable release without updating the lock")
    parser.add_argument("--candidate-lock", type=Path, help="Write reviewed-input candidate lock after successful extraction")
    parser.add_argument("--verify-existing", action="store_true", help="Check existing reference directory against pinned metadata")
    args = parser.parse_args()
    if args.verify_existing and args.latest:
        parser.error("--verify-existing cannot be combined with --latest")
    if args.candidate_lock and not args.latest:
        parser.error("--candidate-lock requires --latest")
    lock = read_lock(args.lock)
    output = args.output or ROOT / ".deps" / ("powertoys-candidate" if args.latest else "powertoys")
    if args.verify_existing:
        verify_existing(output, lock)
        return
    if args.latest:
        with open_github(LATEST) as response:
            release = json.load(response)
        candidate = latest_candidate(release, lock)
        if candidate is None:
            print(f"Latest stable release is already pinned ({lock['powertoys_version']}).")
            github_output("changed", "false")
            return
        lock = candidate
        github_output("changed", "true")
        github_output("version", lock["powertoys_version"])
        print(f"New PowerToys candidate: {lock['powertoys_version']}", flush=True)
    seven_zip = args.seven_zip or shutil.which("7zz") or shutil.which("7z")
    if not seven_zip:
        parser.error("7-Zip is required; supply --seven-zip.")
    with tempfile.TemporaryDirectory(prefix="pathswitch-refs-") as folder:
        work = Path(folder)
        installer = args.installer or work / lock["installer"]["filename"]
        if not args.installer:
            print(f"Downloading official PowerToys {lock['powertoys_version']} installer...", flush=True)
            download(lock, installer)
        verify_installer(installer, lock)
        stage = work / "refs"
        stage.mkdir()
        if "verified_layout" in lock:
            extract_pinned(seven_zip, installer, lock, work, stage)
        else:
            lock["verified_layout"] = extract_discovered(seven_zip, installer, lock, work, stage)
        verify_runtime(stage, lock, candidate=args.latest)
        output.mkdir(parents=True, exist_ok=True)
        for name in lock["references"]:
            shutil.copy2(stage / name, output / name)
        (output / "version.txt").write_text(
            f"{lock['powertoys_version']}\n{lock['installer']['sha256']}\n", encoding="utf-8")
        if args.candidate_lock:
            args.candidate_lock.parent.mkdir(parents=True, exist_ok=True)
            args.candidate_lock.write_text(json.dumps(lock, indent=2) + "\n", encoding="utf-8")
        print(f"References ready in {output}")


if __name__ == "__main__":
    try:
        main()
    except (KeyError, ValueError, OSError, subprocess.CalledProcessError) as exc:
        raise SystemExit(f"PowerToys reference preparation failed: {exc}") from None
