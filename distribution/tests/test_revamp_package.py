"""Kiểm chứng bản phân phối và giải nén, không kiểm hành vi mô hình."""
from pathlib import Path
import hashlib
import runpy
import tempfile
import unittest
import zipfile

import yaml

DIST = Path(__file__).resolve().parents[1]
BUILD = runpy.run_path(str(DIST / "build_revamp_package.py"))
PACK = BUILD["PACK"]
FILES = set(BUILD["FILES"]) | {"README.md"}


class RevampPackageTests(unittest.TestCase):
    def test_published_snapshot(self):
        path = DIST / "Revamp_Project_System_v3.1.1.zip"
        self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),
                         "cae8ebda123802a0296aa9d00d9fefce829773a8f09bea37a3242879417350c9")
        with zipfile.ZipFile(path) as archive:
            self.assertEqual(set(archive.namelist()), {f"{PACK}/{name}" for name in FILES})
            for name in FILES:
                self.assertEqual(archive.read(f"{PACK}/{name}"), (DIST / PACK / name).read_bytes())

    def test_rejects_release_directory(self):
        with self.assertRaisesRegex(ValueError, "--output"):
            BUILD["build"](DIST)

    def test_generated_directory_archive_and_reproducibility(self):
        with tempfile.TemporaryDirectory() as first, tempfile.TemporaryDirectory() as second:
            one = BUILD["build"](first)
            two = BUILD["build"](second)
            self.assertEqual(one.read_bytes(), two.read_bytes())
            generated = FILES | {"LICENSE"}
            self.assertEqual((Path(first) / PACK / "LICENSE").read_bytes(),
                             (DIST.parent / "LICENSES/MIT.txt").read_bytes())
            self.assertIn("[giấy phép MIT](LICENSE)",
                          (Path(first) / PACK / "README.md").read_text(encoding="utf-8"))
            for base in (Path(first), Path(second)):
                package = base / PACK
                actual = {p.relative_to(package).as_posix() for p in package.rglob("*") if p.is_file()}
                self.assertEqual(actual, generated)
                self.assertFalse(any(p.is_symlink() for p in package.rglob("*")))
                for name in BUILD["FILES"]:
                    self.assertEqual((package / name).read_bytes(),
                                     (DIST.parent / "Project CI" / name).read_bytes())
            with zipfile.ZipFile(one) as archive:
                expected = {f"{PACK}/{name}" for name in generated}
                self.assertEqual(set(archive.namelist()), expected)
                self.assertEqual(len(archive.namelist()), len(expected))
                self.assertIsNone(archive.testzip())
                destination = Path(second) / "extracted"
                archive.extractall(destination)
                for name in generated:
                    self.assertEqual((destination / PACK / name).read_bytes(),
                                     (Path(first) / PACK / name).read_bytes())
                system = destination / PACK / BUILD["SYSTEM"]
                router = yaml.safe_load((system / "TASK_ROUTER.yaml").read_text(encoding="utf-8"))
                refs = [router["task_paths"]["ID2"]["owner"],
                        router["architecture_preflight"]["file"],
                        router["historical_reference"]["file"]]
                refs += [entry["file"] for entry in router["handoffs"].values()]
                refs += ["HANDOFF_TEMPLATE.md", "PROJECT_VERIFICATION_PHILOSOPHY.md"]
                for reference in refs:
                    self.assertTrue((system / reference).is_file(), reference)
                ci = (destination / PACK / BUILD["CI"]).read_text(encoding="utf-8")
                self.assertIn(f'"{BUILD["SYSTEM"]}/TASK_ROUTER.yaml"', ci)
                self.assertTrue((destination / PACK / BUILD["SYSTEM"] / "TASK_ROUTER.yaml").is_file())
            before = hashlib.sha256(one.read_bytes()).digest()
            self.assertEqual(before, hashlib.sha256(BUILD["build"](first).read_bytes()).digest())

    def test_package_and_component_versions_are_independent(self):
        package = DIST / PACK
        self.assertEqual(BUILD["PACKAGE_VERSION"], "3.1.1")
        self.assertEqual(BUILD["CI"], "Revamp_Project_System_CI_v3.1.md")
        ci = (package / BUILD["CI"]).read_text(encoding="utf-8")
        self.assertEqual(ci.splitlines()[0], "Revamp Project System CI v3.1")
        router = yaml.safe_load((package / BUILD["SYSTEM"] / "TASK_ROUTER.yaml").read_text(encoding="utf-8"))
        self.assertEqual(router["version"], "2.2")
        self.assertIn("VERSION: 1.2", (package / BUILD["SYSTEM"] / "AT_R.md").read_text(encoding="utf-8"))
        readme = (package / "README.md").read_text(encoding="utf-8")
        self.assertIn("bản phân phối v3.1.1", readme)
        self.assertIn("CI v3.1; Router v2.2 và AT_R v1.2", readme)
        active = (DIST.parent / "Project CI/CHANGELOG.md").read_text(encoding="utf-8").split("## Trạng thái hiện hành", 1)[1].split("\n## ", 1)[0]
        self.assertIn("Revamp Project System v3.1.1", active)

    def test_predecessor_archive_is_byte_exact_and_inactive(self):
        archive = DIST / "source_archive"
        old_zip = archive / "Revamp_Project_System_v3.1.zip"
        self.assertFalse((DIST / old_zip.name).exists())
        self.assertEqual(hashlib.sha256(old_zip.read_bytes()).hexdigest(),
                         "4997cb7a5c8cdd1912a86a87b305cffc20338ae1bb5654395eb93173564962ee")
        old_package = archive / "revamp-project-system-v3.1"
        with zipfile.ZipFile(old_zip) as package:
            self.assertEqual({p.relative_to(old_package).as_posix() for p in old_package.rglob("*") if p.is_file()}, FILES)
            for name in FILES:
                self.assertEqual((old_package / name).read_bytes(), package.read(f"{PACK}/{name}"))
        old_router = DIST.parent / "Project CI/Source_Archive/TASK_ROUTER_v2.1.yaml"
        self.assertEqual(hashlib.sha256(old_router.read_bytes()).hexdigest(),
                         "f9913d41f59ad7943929333d0e15127fdbc5451e63f317e46f2bb2e2afac789c")

    def test_refuses_unrelated_output_file(self):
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
