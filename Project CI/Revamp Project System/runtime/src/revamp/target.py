"""One bounded text target and its authority gate; no execution capabilities."""
from dataclasses import dataclass
from pathlib import Path
import os
import stat

from .common import RevampError, bounded_path, is_reparse, relative_parts, verify_open_file


@dataclass(frozen=True)
class AuthorityGrant:
    capability: str
    target_id: str
    scope: tuple[str, ...]
    source: str

    def __post_init__(self):
        if self.source not in ("user", "host") or not self.target_id or not isinstance(self.scope, tuple):
            raise RevampError("AUTHORITY_DENIED", "Authority phải do user/host cấp với scope bất biến")
        if not self.scope or not all(isinstance(x, str) for x in self.scope):
            raise RevampError("AUTHORITY_DENIED", "Authority thiếu scope")


class TextRoot:
    operations = frozenset(("LIST_RESOURCE", "READ_RESOURCE"))

    def __init__(self, root, target_id="target-1", file_limit=65536, list_limit=200):
        candidate = Path(root)
        if is_reparse(candidate):
            raise RevampError("INVALID_SCOPE", "Target root không được là symlink/junction")
        self.root = candidate.resolve(strict=True)
        if not self.root.is_dir() or file_limit < 1 or list_limit < 1:
            raise RevampError("INVALID_SCOPE", "Target root hoặc giới hạn không hợp lệ")
        self.target_id, self.file_limit, self.list_limit = target_id, file_limit, list_limit

    def access(self, operation, path):
        try:
            selected = bounded_path(self.root, path, allow_root=operation == "LIST_RESOURCE")
            if operation == "LIST_RESOURCE":
                if not selected.is_dir():
                    raise RevampError("TARGET_ACCESS_FAILED", "Tài nguyên không phải thư mục")
                entries = []
                with os.scandir(selected) as iterator:
                    for entry in iterator:
                        if len(entries) >= self.list_limit:
                            return {"entries": entries, "truncated": True}
                        entry_stat = entry.stat(follow_symlinks=False)
                        blocked = entry.is_symlink() or bool(getattr(entry_stat, "st_file_attributes", 0) & 0x400)
                        entries.append({"name": entry.name, "kind": "blocked_link" if blocked else
                                        "directory" if entry.is_dir(follow_symlinks=False) else "file"})
                return {"entries": sorted(entries, key=lambda item: item["name"]), "truncated": False}
            if not stat.S_ISREG(selected.stat().st_mode):
                raise RevampError("TARGET_ACCESS_FAILED", "Chỉ hỗ trợ tệp thông thường")
            with selected.open("rb") as stream:
                verify_open_file(stream, self.root)
                if os.fstat(stream.fileno()).st_size > self.file_limit:
                    raise RevampError("TARGET_ACCESS_FAILED", "Tệp vượt giới hạn kích thước")
                data = stream.read(self.file_limit + 1)
            if len(data) > self.file_limit or b"\x00" in data:
                raise RevampError("TARGET_ACCESS_FAILED", "Tệp vượt giới hạn hoặc không phải văn bản")
            return {"path": path, "content": data.decode("utf-8"), "size": len(data)}
        except RevampError:
            raise
        except (OSError, UnicodeError) as exc:
            raise RevampError("TARGET_ACCESS_FAILED", "Không đọc được tài nguyên UTF-8 trong scope") from exc


class CapabilityGate:
    def __init__(self, target, grants):
        self.target, self.grants = target, tuple(grants)

    def authorize(self, capability, operation, path):
        if capability != "READ_TARGET" or operation not in self.target.operations:
            raise RevampError("UNSUPPORTED_CAPABILITY", "Capability/operation chưa được triển khai")
        grants = [g for g in self.grants if g.capability == capability and g.target_id == self.target.target_id]
        if not grants:
            raise RevampError("AUTHORITY_DENIED", "Run không có quyền đọc target này")
        parts = relative_parts(path, allow_root=operation == "LIST_RESOURCE")
        allowed = False
        for grant in grants:
            for region in grant.scope:
                prefix = relative_parts(region, allow_root=True)
                if parts[:len(prefix)] == prefix:
                    allowed = True
        if not allowed:
            raise RevampError("INVALID_SCOPE", "Yêu cầu nằm ngoài vùng tài nguyên được cấp")
        # Validate links before dispatch, including a directory LIST.
        try:
            bounded_path(self.target.root, path, allow_root=operation == "LIST_RESOURCE")
        except OSError as exc:
            raise RevampError("TARGET_ACCESS_FAILED", "Không tìm thấy tài nguyên trong scope") from exc

    def execute(self, capability, operation, path):
        self.authorize(capability, operation, path)
        return self.target.access(operation, path)
