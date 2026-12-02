"""Standard-library helpers shared by execution and model-free recovery."""
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path, PureWindowsPath
import re


class RevampError(Exception):
    def __init__(self, code, detail="", state="EXECUTED_FAILED"):
        super().__init__(detail or code)
        self.code, self.detail, self.state = code, detail or code, state


def now():
    return datetime.now(timezone.utc).isoformat()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def json_bytes(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode("utf-8")


def strict_json(text):
    def pairs(items):
        result = {}
        for key, value in items:
            if key in result:
                raise ValueError("duplicate JSON field")
            result[key] = value
        return result
    return json.loads(text, object_pairs_hook=pairs,
                      parse_constant=lambda value: (_ for _ in ()).throw(ValueError("non-finite JSON")))


class Redactor:
    """Known fields/values only; never claims to discover arbitrary secrets."""
    FIELDS = {"authorization", "proxy_authorization", "api_key", "apikey", "openai_api_key",
              "credential", "credentials", "secret", "secret_value", "resolved_credential"}

    def __init__(self, secrets=()):
        self._secrets = tuple(sorted({s for s in secrets if isinstance(s, str) and s}, key=len, reverse=True))

    def text(self, value):
        for secret in self._secrets:
            value = value.replace(secret, "[REDACTED]")
        # Authentication lines must not survive inside text/error captures either.
        return re.sub(r"(?im)(\b(?:authorization|proxy-authorization)\s*[:=]\s*)[^\r\n]+",
                      r"\1[REDACTED]", value)

    def clean(self, value):
        if isinstance(value, dict):
            return {self.text(str(k)): ("[REDACTED]" if str(k).lower().replace("-", "_") in self.FIELDS
                    else self.clean(v)) for k, v in value.items()}
        if isinstance(value, (tuple, list)):
            return [self.clean(v) for v in value]
        if isinstance(value, str):
            return self.text(value)
        return value


def relative_parts(value, allow_root=False):
    if not isinstance(value, str) or "\x00" in value:
        raise RevampError("INVALID_SCOPE", "Đường dẫn không hợp lệ")
    normalized = value.replace("\\", "/")
    if PureWindowsPath(value).drive or normalized.startswith("/") or ":" in normalized:
        raise RevampError("INVALID_SCOPE", "Không cho phép đường dẫn tuyệt đối")
    parts = normalized.split("/")
    if ".." in parts:
        raise RevampError("INVALID_SCOPE", "Không cho phép thành phần ..")
    parts = tuple(p for p in parts if p not in ("", "."))
    if not parts and not allow_root:
        raise RevampError("INVALID_SCOPE", "Đường dẫn tài nguyên rỗng")
    return parts


def is_reparse(path):
    stat = path.lstat()
    return path.is_symlink() or bool(getattr(stat, "st_file_attributes", 0) & 0x400)


def bounded_path(root, value, allow_root=False):
    root = Path(root).resolve(strict=True)
    parts = relative_parts(value, allow_root)
    path = root
    for part in parts:
        path = path / part
        if is_reparse(path):
            raise RevampError("INVALID_SCOPE", "Không cho phép symlink hoặc junction")
    if not path.resolve(strict=True).is_relative_to(root):
        raise RevampError("INVALID_SCOPE", "Tài nguyên nằm ngoài root")
    return path


def verify_open_file(file, root):
    """Validate the opened object before reading bytes (including Windows reparse races)."""
    import os
    if os.name == "nt":
        import ctypes
        import msvcrt
        from ctypes import wintypes
        function = ctypes.WinDLL("kernel32", use_last_error=True).GetFinalPathNameByHandleW
        function.argtypes = [wintypes.HANDLE, wintypes.LPWSTR, wintypes.DWORD, wintypes.DWORD]
        function.restype = wintypes.DWORD
        buffer = ctypes.create_unicode_buffer(32768)
        count = function(msvcrt.get_osfhandle(file.fileno()), buffer, len(buffer), 0)
        if not count or count >= len(buffer):
            raise RevampError("INVALID_SCOPE", "Không xác minh được file handle")
        name = buffer.value
        if name.startswith("\\\\?\\UNC\\"):
            name = "\\\\" + name[8:]
        elif name.startswith("\\\\?\\"):
            name = name[4:]
        actual = Path(name).resolve()
    elif Path("/proc/self/fd").is_dir():
        actual = Path(os.readlink(f"/proc/self/fd/{file.fileno()}")).resolve()
    else:
        actual = Path(file.name).resolve(strict=True)
    if not actual.is_relative_to(Path(root).resolve(strict=True)):
        raise RevampError("INVALID_SCOPE", "File handle nằm ngoài root")
