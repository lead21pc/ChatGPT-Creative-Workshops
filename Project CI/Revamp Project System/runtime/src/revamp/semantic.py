"""Load only pinned package resources, never discover a repository governor."""
from importlib import resources
import json
from pathlib import Path

from .common import RevampError, digest

REFERENCES = {
    "history": "references/HISTORY_AND_WHAT_NOT_TO_DO.md",
    "architecture": "references/ARCHITECTURE_PREFLIGHT.md",
    "verification": "references/PROJECT_VERIFICATION_PHILOSOPHY.md",
    "handoff": "assets/HANDOFF_TEMPLATE.md",
}


class SemanticPackage:
    def __init__(self, resource_root=None):
        self.root = resource_root or resources.files("revamp").joinpath("resources", "semantic")
        try:
            self.manifest = json.loads(self.root.joinpath("manifest.json").read_text(encoding="utf-8"))
            entries = self.manifest["files"]
            self.entries = {entry["packaged_resource_path"]: entry for entry in entries}
            if set(self.entries) != {"SKILL.md", *REFERENCES.values()} or len(entries) != 5:
                raise ValueError("manifest must name exactly five resources")
        except (OSError, ValueError, KeyError, TypeError) as exc:
            raise RevampError("SEMANTIC_CORE_INVALID", "Manifest semantic không hợp lệ") from exc

    def load(self, name="SKILL.md"):
        name = REFERENCES.get(name, name)
        if name not in self.entries:
            raise RevampError("SEMANTIC_REFERENCE_BLOCKED", "Reference không thuộc gói được ghim")
        try:
            data = self.root.joinpath(*name.split("/")).read_bytes()
            entry = self.entries[name]
            if len(data) != entry["byte_size"] or digest(data) != entry["sha256"]:
                raise ValueError("resource hash mismatch")
            return data.decode("utf-8"), {"path": name, "size": len(data), "sha256": digest(data)}
        except (OSError, ValueError, KeyError, UnicodeError) as exc:
            code = "SEMANTIC_CORE_INVALID" if name == "SKILL.md" else "SEMANTIC_REFERENCE_BLOCKED"
            raise RevampError(code, f"Nguồn semantic thiếu hoặc không khớp: {name}") from exc

    def doctor(self):
        results = {}
        for name in self.entries:
            try:
                self.load(name)
                results[name] = "VALID"
            except RevampError as exc:
                results[name] = exc.code
        return results
