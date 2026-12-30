"""Offline regression tests for the release discovery and extraction helpers."""
import copy
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("refs", ROOT / "scripts/fetch-powertoys-refs.py")
refs = importlib.util.module_from_spec(spec)
spec.loader.exec_module(refs)


FIXTURE_VERSION = "999.999.999"


def release(version=FIXTURE_VERSION):
    name = f"PowerToysSetup-{version}.0-x64.exe"
    return {"tag_name": "v" + version, "draft": False, "prerelease": False, "assets": [
        {"name": name, "digest": "sha256:" + "a" * 64,
         "browser_download_url": f"{refs.GITHUB}v{version}/{name}"},
        {"name": f"PowerToysUserSetup-{version}.0-x64.exe"},
    ]}


def fake_cab(size):
    return refs.CAB_HEADER.pack(b"MSCF", 0, size, 0, 36, 0, 3, 1, 1, 1, 0, 0, 0) + bytes(size - 36)


class ReferencesTests(unittest.TestCase):
    def setUp(self):
        self.lock = refs.read_lock(ROOT / "powertoys.lock.json")

    def test_pinned_metadata(self):
        self.assertEqual(refs.installer_url(self.lock),
                         f"{refs.GITHUB}v{self.lock['powertoys_version']}/{self.lock['installer']['filename']}")
        self.assertEqual(sorted(self.lock["references"]), sorted(
            name for group in self.lock["verified_layout"]["cabinet_members"].values()
            for name in group))

    def test_latest_only_stable_machine_wide_x64(self):
        candidate = refs.latest_candidate(release(), self.lock)
        self.assertEqual(candidate["powertoys_version"], FIXTURE_VERSION)
        self.assertEqual(candidate["installer"]["sha256"], "a" * 64)
        self.assertNotIn("verified_layout", candidate)
        self.assertIn("verified_layout", self.lock)
        self.assertIsNone(refs.latest_candidate(release(self.lock["powertoys_version"]), self.lock))

    def test_reject_bad_metadata(self):
        for change in ("prerelease", "draft", "digest", "asset", "url", "tag", "ambiguous"):
            r = release()
            if change in ("prerelease", "draft"):
                r[change] = True
            elif change == "digest":
                r["assets"][0]["digest"] = None
            elif change == "asset":
                r["assets"].pop(0)
            elif change == "url":
                r["assets"][0]["browser_download_url"] = "https://example.com/setup.exe"
            elif change == "tag":
                r["tag_name"] = "not-a-version"
            else:
                r["assets"].append(copy.deepcopy(r["assets"][0]))
            with self.subTest(change=change), self.assertRaises(ValueError):
                refs.latest_candidate(r, self.lock)

    def test_url_validation(self):
        refs.validate_url("https://release-assets.githubusercontent.com/example")
        for url in ("http://github.com/file", "https://example.com/file",
                    "https://github.com.example.com/file", "https://github.com:444/file",
                    "https://username@github.com/file", "file:///a"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                refs.validate_url(url)

    def test_cabinet_scan_and_copy(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)
            installer = p / "installer.exe"
            data = b"MZabcMSCFwrong" + fake_cab(80) + b"padding" + fake_cab(200) + fake_cab(100)[:40]
            installer.write_bytes(data)
            offsets = refs.find_cabinets(installer)
            self.assertEqual(len(offsets), 2)
            self.assertEqual([size for _, size in offsets], [200, 80])
            offset, size = offsets[0]
            refs.copy_cabinet(installer, offset, size, p / "copy.cab")
            self.assertEqual((p / "copy.cab").read_bytes(), fake_cab(200))
            with self.assertRaises(ValueError):
                refs.copy_cabinet(installer, offset, size + 1, p / "copy.cab")

    def test_checksums(self):
        import hashlib
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "installer.exe"
            path.write_bytes(b"fake")
            lock = copy.deepcopy(self.lock)
            lock["installer"]["sha256"] = hashlib.sha256(b"fake").hexdigest()
            refs.verify_installer(path, lock)
            path.write_bytes(b"tampered")
            with self.assertRaises(ValueError):
                refs.verify_installer(path, lock)

    def test_matching_members(self):
        self.assertEqual(refs.matching_members(["Prefix_Wox.Plugin.dll", "Other.dll"], ["Wox.Plugin.dll"]),
                         {"Wox.Plugin.dll": "Prefix_Wox.Plugin.dll"})
        self.assertEqual(refs.matching_members(["Wox.Plugin.dll"], ["Wox.Plugin.dll"]),
                         {"Wox.Plugin.dll": "Wox.Plugin.dll"})
        with self.assertRaises(ValueError):
            refs.matching_members(["One_Wox.Plugin.dll", "Two_Wox.Plugin.dll"], ["Wox.Plugin.dll"])
        with self.assertRaises(ValueError):
            refs.matching_members(["../Prefix_Wox.Plugin.dll"], ["Wox.Plugin.dll"])

    def test_matching_members_prefers_unique_base_application(self):
        target = "PowerToys.ManagedCommon.dll"
        base = "BaseApplicationsFiles_File_" + target
        candidates = ["WinUI3ApplicationsFiles_File_" + target, base,
                      "LightSwitchFiles_File_" + target]
        for paths in (candidates, list(reversed(candidates))):
            with self.subTest(paths=paths):
                self.assertEqual(refs.matching_members(paths, [target]), {target: base})
        self.assertEqual(refs.matching_members([target, base.upper()], [target]),
                         {target: base.upper()})
        for paths in ([base, base.upper()],
                      [base, "../Other_" + target],
                      ["Other_BaseApplicationsFiles_File_" + target, "WinUI3_" + target]):
            with self.subTest(paths=paths), self.assertRaises(ValueError):
                refs.matching_members(paths, [target])

    def test_discover_msi_resolves_duplicates_across_cabinets(self):
        target = "PowerToys.ManagedCommon.dll"
        base = "BaseApplicationsFiles_File_" + target
        other = "WinUI3ApplicationsFiles_File_" + target
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)
            msi = p / "a2"
            stage = p / "stage"
            stage.mkdir()
            entries = {"a2": ["cab6.cab", "cab9.cab"],
                       "cab6.cab": [other], "cab9.cab": [base]}

            def listing(_seven, archive):
                return entries[archive.name]

            def extraction(_seven, archive, output, *members):
                output.mkdir(parents=True, exist_ok=True)
                for member in members:
                    (output / member).write_bytes(member.encode())

            with patch.object(refs, "seven_zip_list", side_effect=listing), \
                    patch.object(refs, "extract", side_effect=extraction):
                layout = refs.discover_msi("7z", msi, [target], p, stage)
                self.assertEqual(layout, {"cab9.cab": {target: base}})
                self.assertEqual((stage / target).read_bytes(), base.encode())
                for duplicate in (base, "LightSwitchFiles_File_" + target):
                    entries["cab9.cab"] = [duplicate]
                    entries["cab6.cab"] = [base if duplicate == base else other]
                    (stage / target).unlink(missing_ok=True)
                    with self.subTest(duplicate=duplicate), self.assertRaisesRegex(
                            ValueError, "Ambiguous reference file"):
                        refs.discover_msi("7z", msi, [target], p, stage)
                    self.assertFalse((stage / target).exists())

    def test_discover_new_cabinet_numbers_and_msi_entry(self):
        # Simulate a bundle with relocated CABs and renamed MSI entry; no
        # real installer, 7-Zip, or network is needed for the decision logic.
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)
            installer = p / "installer.exe"
            installer.write_bytes(b"MZ" + fake_cab(200))
            stage = p / "stage"
            stage.mkdir()
            lock = {"references": ["Wox.Plugin.dll", "PowerToys.ManagedCommon.dll"]}

            def listing(_seven, archive):
                return {"bundle.cab": ["a7"], "a7": ["cab6.cab", "cab9.cab"],
                        "cab6.cab": ["NewPrefix_Wox.Plugin.dll"],
                        "cab9.cab": ["PowerToys.ManagedCommon.dll"]}[archive.name]

            def extraction(_seven, archive, output, *members):
                output.mkdir(parents=True, exist_ok=True)
                for member in members:
                    (output / member).write_bytes(refs.OLE_MAGIC if member == "a7" else member.encode())

            with patch.object(refs, "seven_zip_list", side_effect=listing), \
                    patch.object(refs, "extract", side_effect=extraction):
                layout = refs.extract_discovered("7z", installer, lock, p, stage)
            self.assertEqual(layout["msi_entry"], "a7")
            self.assertEqual(layout["cab_offset"], 2)
            self.assertEqual(layout["cabinet_members"]["cab6.cab"],
                             {"Wox.Plugin.dll": "NewPrefix_Wox.Plugin.dll"})
            self.assertEqual(sorted(f.name for f in stage.iterdir()), sorted(lock["references"]))

    def test_pinned_layout_is_extracted_from_lock(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)
            installer = p / "installer.exe"
            installer.write_bytes(b"MZ" + fake_cab(200))
            stage = p / "stage"
            stage.mkdir()
            lock = {"references": ["Wox.Plugin.dll"],
                    "verified_layout": {"cab_offset": 2, "cab_size": 200, "msi_entry": "a9",
                                        "cabinet_members": {"cab8.cab": {"Wox.Plugin.dll": "X_Wox.Plugin.dll"}}}}

            def extraction(_seven, archive, output, *members):
                output.mkdir(parents=True, exist_ok=True)
                for member in members:
                    (output / member).write_bytes(member.encode())

            with patch.object(refs, "extract", side_effect=extraction):
                refs.extract_pinned("7z", installer, lock, p, stage)
            self.assertEqual((stage / "Wox.Plugin.dll").read_bytes(), b"X_Wox.Plugin.dll")

    def test_runtime_validation(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder)
            def write(tfm, version):
                (p / "PowerToys.PowerLauncher.runtimeconfig.json").write_text(json.dumps({
                    "runtimeOptions": {"tfm": tfm, "includedFrameworks": [
                        {"name": "Microsoft.NETCore.App", "version": version},
                        {"name": "Microsoft.WindowsDesktop.App", "version": version}]} }))
            lock = copy.deepcopy(self.lock)
            tfm = lock["runtime"]["tfm"]
            version = lock["runtime"]["framework_version"]
            alternate = version + ".1"
            write(tfm, version)
            refs.verify_runtime(p, lock)
            write(tfm, alternate)
            with self.assertRaises(ValueError):
                refs.verify_runtime(p, lock)
            refs.verify_runtime(p, lock, candidate=True)
            self.assertEqual(lock["runtime"]["framework_version"], alternate)
            write("net999.0", "999.0.0")
            with self.assertRaises(ValueError):
                refs.verify_runtime(p, lock, candidate=True)


if __name__ == "__main__":
    unittest.main()
