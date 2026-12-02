"""Model-free inspection/export. No execution module or adapter imports."""
import json
import os
from pathlib import Path
import platform
import sys

from . import __version__
from .common import Redactor, RevampError, digest, json_bytes
from .records import artifact_bytes, inspect_record, run_path
from .semantic import SemanticPackage


def doctor(data_root):
    try:
        package = SemanticPackage()
        semantic = package.doctor()
        revision = package.manifest.get("repository_head")
    except RevampError as exc:
        semantic, revision = {"manifest": exc.code}, None
    path = Path(data_root)
    return {"runtime_version": __version__, "python": platform.python_version(),
            "python_compatible": sys.version_info[:2] == (3, 11),
            "semantic": semantic, "semantic_repository_head": revision,
            "data_root_exists": path.is_dir(), "data_root_readable": path.is_dir() and os.access(path, os.R_OK),
            "record_parser": "available", "adapter_module_present": Path(__file__).with_name("model.py").is_file(),
            "OPENAI_API_KEY_present": bool(os.environ.get("OPENAI_API_KEY", "").strip()),
            "provider_contacted": False}


def inspect(data_root, run_id):
    redactor = Redactor((os.environ.get("OPENAI_API_KEY", ""),))
    return redactor.clean(inspect_record(data_root, run_id))


def export_debug(data_root, run_id, destination):
    report = inspect_record(data_root, run_id)
    root = run_path(data_root, run_id)
    destination = Path(destination).resolve()
    if destination.is_relative_to(root):
        raise RevampError("INVALID_SCOPE", "Không export vào bên trong run gốc")
    destination.mkdir(parents=True, exist_ok=False)
    redactor = Redactor((os.environ.get("OPENAI_API_KEY", ""),))
    (destination / "metadata.json").write_bytes(json_bytes(redactor.clean(report["metadata"])))
    (destination / "events.jsonl").write_bytes(b"".join(
        json_bytes(redactor.clean(event)) + b"\n" for event in report["events"]))
    exported, seen = [], set()
    for reference in report["artifacts"]:
        relative = reference.get("relative_path")
        if relative in seen:
            continue
        seen.add(relative)
        try:
            data = artifact_bytes(root, reference)
            # Captured bytes can be partial JSON; apply known-value text redaction without parsing.
            clean = redactor.text(data.decode("utf-8", errors="replace")).encode("utf-8")
            target = destination / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(clean)
            exported.append({"path": relative, "source_sha256": reference["sha256"],
                             "export_sha256": digest(clean), "size": len(clean),
                             "capture_states": reference.get("capture_states", [reference["capture_state"]]),
                             "export_transformed": clean != data})
        except (OSError, ValueError, KeyError, RevampError):
            exported.append({"path": relative, "exported": False, "reason": "artifact invalid or unavailable"})
    manifest = redactor.clean({"format_version": 1, "run_id": run_id, "state": report["state"],
                "metadata_conflict": report["metadata_conflict"], "issues": report["issues"],
                "artifacts": exported, "runtime_version": __version__, "python": platform.python_version(),
                "platform": platform.system(), "durability_claim": "PROCESS-CRASH RECOVERABLE",
                "limits": ["Không tái thực thi", "Không chứng minh hiểu đúng source",
                           "Không khôi phục nội dung đã mất hoặc bị cắt", "Không chứng minh chịu mất điện"]})
    (destination / "manifest.json").write_bytes(json_bytes(manifest))
    (destination / "README.md").write_text(
        "# Debug bundle Revamp M1\n\nDữ liệu được đọc mà không gọi model. "
        "Xem manifest.json cho trạng thái suy từ evidence, corruption và capture states. "
        "Metadata chỉ là index; suffix đọc được không chứng minh chuỗi đầy đủ. "
        "Hash export có thể khác hash nguồn nếu đã lọc thêm. Không tái chạy hành động.\n", encoding="utf-8")
    return {"run_id": run_id, "destination": str(destination), "state": report["state"],
            "artifacts_exported": sum(item.get("exported", True) for item in exported)}
