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
    def test_generated_directory_archive_and_reproducibility(self):
        with tempfile.TemporaryDirectory() as first, tempfile.TemporaryDirectory() as second:
            one = BUILD["build"](first)
            two = BUILD["build"](second)
            self.assertEqual(one.read_bytes(), two.read_bytes())
            self.assertEqual(one.read_bytes(), (DIST / one.name).read_bytes())
            for base in (Path(first), DIST):
                package = base / PACK
                actual = {p.relative_to(package).as_posix() for p in package.rglob("*") if p.is_file()}
                self.assertEqual(actual, FILES)
                self.assertFalse(any(p.is_symlink() for p in package.rglob("*")))
                for name in BUILD["FILES"]:
                    self.assertEqual((package / name).read_bytes(),
                                     (DIST.parent / "Project CI" / name).read_bytes())
            with zipfile.ZipFile(one) as archive:
                expected = {f"{PACK}/{name}" for name in FILES}
                self.assertEqual(set(archive.namelist()), expected)
                self.assertEqual(len(archive.namelist()), len(expected))
                self.assertIsNone(archive.testzip())
                destination = Path(second) / "extracted"
                archive.extractall(destination)
                for name in FILES:
                    self.assertEqual((destination / PACK / name).read_bytes(),
                                     (DIST / PACK / name).read_bytes())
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
