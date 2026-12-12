"""Kiểm danh sách, binding nguồn, byte và ZIP; không chạy ChatGPT Project."""
from pathlib import Path
import hashlib
import re
import runpy
import tempfile
import unittest
import zipfile

import yaml

DIST = Path(__file__).resolve().parents[1]
BUILD = runpy.run_path(str(DIST / "build_central_hub_project.py"))
PACK = "Central-Hub-ChatGPT-Project"
RUNTIME = {
    "HUB_CI_v2.1.md", "HUB_ROUTER_v2.1.yaml", "HUB_ARCHITECTURE_v2.2.md",
    "HUB_PACKAGE_CATALOG_v2.2.yaml", "tool_pipelines/AIS/AIS_PIPELINE_v2.0.md",
    "library_modules/Technical/HUB-TECH-ENTRY_v1.2.md",
    "library_modules/Authoring/HUB-AUTH-ENTRY_v1.1.md",
    "library_modules/Food/HUB-FOOD-ENTRY_v0.4.md",
    "library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md",
    "library_modules/Shopping/HUB-SHOP-SEARCH_v1.2.md",
    "library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md",
    "library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md",
    "library_modules/Media/HUB-MEDIA-MUSIC_v1.1.md",
}
EXPECTED = RUNTIME | {"README.md", "INSTALL.md", "USAGE.md"}


class CentralHubProjectTests(unittest.TestCase):
    def test_published_snapshot(self):
        path = DIST / "Central-Hub-ChatGPT-Project_v2.1.zip"
        self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),
                         "8cc4e129ee8019c6bbc63ad7d09c2de486638c7d22ad86edc4b538f6aa9a71e6")
        with zipfile.ZipFile(path) as archive:
            self.assertEqual(set(archive.namelist()), {f"{PACK}/{name}" for name in EXPECTED})
            for name in EXPECTED:
                self.assertEqual(archive.read(f"{PACK}/{name}"), (DIST / PACK / name).read_bytes())

    def test_rejects_release_directory(self):
        with self.assertRaisesRegex(ValueError, "--output"):
            BUILD["build"](DIST)

    def test_inventory_and_source_bytes(self):
        package = DIST / PACK
        self.assertEqual(set(BUILD["FILES"]), RUNTIME)
        self.assertEqual({p.relative_to(package).as_posix() for p in package.rglob("*") if p.is_file()}, EXPECTED)
        self.assertFalse(any(p.is_symlink() for p in package.rglob("*")))
        for name in RUNTIME:
            self.assertEqual((package / name).read_bytes(), (DIST.parent / "Central Hub" / name).read_bytes())
        self.assertEqual((package / "USAGE.md").read_bytes(),
                         (DIST.parent / "Central Hub/How to use.md").read_bytes())

    def test_pinned_references_and_active_identities(self):
        package = DIST / PACK
        router = yaml.safe_load((package / "HUB_ROUTER_v2.1.yaml").read_text(encoding="utf-8"))
        catalog = yaml.safe_load((package / router["contracts"]["root_catalog"]["file"]).read_text(encoding="utf-8"))
        for key in ("architecture", "root_catalog"):
            contract = router["contracts"][key]
            self.assertTrue((package / contract["file"]).is_file())
        self.assertEqual(router["contracts"]["ci"], "HUB_CI_v2.1.md")
        modules = {}
        for name in RUNTIME:
            text = (package / name).read_text(encoding="utf-8")
            if name.endswith(".yaml"):
                headers = yaml.safe_load(text)
                self.assertEqual(headers["status"], "ACTIVE")
            elif name != "HUB_CI_v2.1.md":
                headers = dict(re.findall(r"^(Module ID|Package ID|Runtime role|Status|Version): (.+)$", text, re.M))
                self.assertEqual(headers["Status"], "ACTIVE")
                modules[headers["Module ID"]] = (name, headers)
            for reference in re.findall(r"(?:library_modules|tool_pipelines)/[\w./-]+\.(?:md|yaml)|HUB_[A-Z_]+_v[\d.]+\.(?:md|yaml)", text):
                self.assertIn(reference, RUNTIME)
                self.assertTrue((package / reference).is_file())
        for row in catalog["packages"]:
            name, headers = modules[row["entrypoint_module_id"]]
            self.assertEqual(name, row["source"])
            for field, header in (("package_id", "Package ID"), ("runtime_role", "Runtime role"), ("version", "Version")):
                self.assertEqual(row[field], headers[header])
            self.assertEqual(row["requires"], [])

    def test_archive_topology_extraction_and_reproducibility(self):
        with tempfile.TemporaryDirectory() as first, tempfile.TemporaryDirectory() as second:
            one, two = BUILD["build"](first), BUILD["build"](second)
            self.assertEqual(one.read_bytes(), two.read_bytes())
            generated = EXPECTED | {"LICENSE"}
            self.assertEqual((Path(first) / PACK / "LICENSE").read_bytes(),
                             (DIST.parent / "LICENSES/MIT.txt").read_bytes())
            self.assertIn("[giấy phép MIT](LICENSE)",
                          (Path(first) / PACK / "README.md").read_text(encoding="utf-8"))
            self.assertEqual(one.read_bytes(), BUILD["build"](first).read_bytes())
            with zipfile.ZipFile(one) as archive:
                self.assertEqual(set(archive.namelist()), {f"{PACK}/{name}" for name in generated})
                self.assertEqual(len(archive.namelist()), len(generated))
                self.assertIsNone(archive.testzip())
                for info in archive.infolist():
                    self.assertNotIn("..", Path(info.filename).parts)
                    self.assertEqual(info.date_time, (1980, 1, 1, 0, 0, 0))
                    self.assertEqual(info.compress_type, zipfile.ZIP_STORED)
                    self.assertEqual(info.external_attr >> 16, 0o100644)
                extracted = Path(second) / "extracted"
                archive.extractall(extracted)
                for name in generated:
                    data = (extracted / PACK / name).read_bytes()
                    self.assertEqual(data, (Path(first) / PACK / name).read_bytes())
                    if name not in {"README.md", "LICENSE"}:
                        self.assertEqual(data, (DIST / PACK / name).read_bytes())

    def test_refuses_unrelated_output(self):
        with tempfile.TemporaryDirectory() as output:
            package = Path(output) / PACK
            package.mkdir()
            extra = package / "unrelated.txt"
            extra.write_bytes(b"preserve")
            with self.assertRaises(ValueError):
                BUILD["build"](output)
            self.assertEqual(extra.read_bytes(), b"preserve")


if __name__ == "__main__":
    unittest.main()
