"""Tái tạo bản phân phối Revamp từ nguồn canonical; chỉ dùng thư viện chuẩn."""
from pathlib import Path
import argparse
import re
import zipfile

ROOT = Path(__file__).resolve().parent.parent
PACK = "revamp-project-system"
PACKAGE_VERSION = "3.1.1"
CI = "Revamp_Project_System_CI_v3.1.md"
SYSTEM = "Revamp Project System"
FILES = [CI] + [f"{SYSTEM}/{name}" for name in (
    "TASK_ROUTER.yaml", "AT_R.md", "ARCHITECTURE_PREFLIGHT.md",
    "FAILURE_ENTRY_MODES.md", "HISTORY_AND_WHAT_NOT_TO_DO.md",
    "PROJECT_VERIFICATION_PHILOSOPHY.md", "HANDOFF_TEMPLATE.md",
    "DEBUG_HANDOFF_TEMPLATE.md", "Handoffs/REVAMP_SYSTEM_CURRENT.md",
)]


def build(output):
    active = (ROOT / "Project CI/CHANGELOG.md").read_text(encoding="utf-8")
    active = active.split("## Trạng thái hiện hành", 1)[1].split("\n## ", 1)[0]
    if f"[{CI}]({CI})" not in active:
        raise ValueError("CI active đã thay đổi; cần đối chiếu lại danh sách đóng gói.")
    sources = {name: ROOT / "Project CI" / name for name in FILES}
    for path in sources.values():
        if path.is_symlink() or not path.is_file():
            raise ValueError(f"Nguồn không phải file thường: {path}")
    contents = {name: path.read_bytes() for name, path in sources.items()}
    header = contents[CI].decode("utf-8").splitlines()
    ci_version = re.fullmatch(r"Revamp Project System CI v([0-9.]+)", header[0])[1]
    if header[1] != "STATUS: ACTIVE" or CI != f"Revamp_Project_System_CI_v{ci_version}.md":
        raise ValueError("Tên/version/status CI không khớp.")
    contents["README.md"] = f"""# Revamp Project System — bản phân phối v{PACKAGE_VERSION}

Gói này dùng [giấy phép MIT](LICENSE). Giữ thông báo bản quyền và giấy phép khi phân phối.

Đây là bản phân phối dẫn xuất của bộ Project CI/Router/AT_R hiện hành.
Nguồn canonical vẫn nằm tại `Project CI/` trong
[repository](https://github.com/lead21pc/ChatGPT-Creative-Workshops/tree/main/Project%20CI).
Package không phải nguồn có thẩm quyền độc lập. Sửa nguồn canonical rồi chạy lại
`python -B distribution/build_revamp_package.py --output <directory>` từ repository để tái tạo.

Dùng toàn bộ nội dung `{CI}` cho Project Instructions.
Giữ nguyên cấu trúc khi copy/upload: CI ở thư mục gốc, Router và các tài liệu
trong `{SYSTEM}/`, CURRENT trong `{SYSTEM}/Handoffs/`.
Không đổi đường dẫn hoặc dồn mọi file vào một thư mục. Nơi nhận phải hỗ trợ
các đường dẫn này; việc tạo ZIP không cài đặt hoặc kiểm chứng khả năng nạp của nơi nhận.

Version bộ v{PACKAGE_VERSION} độc lập với CI v{ci_version}; Router v2.2 và AT_R v1.2
giữ version riêng. Nội dung nguồn canonical được sao nguyên byte. Bản portable skill là một nguồn song song,
không nằm trong package Project này.

CURRENT chỉ là trạng thái tiếp nối có điều kiện, không tự kích hoạt hoặc cấp quyền.
Các dẫn chiếu lịch sử/provenance tới archive, project khác và tài liệu toàn repository
được giữ nguyên trong bản sao nguồn; chúng cần repository gốc khi tra cứu và không
phải dependency vận hành được đóng kèm. Không kèm archive, tests, runtime hoặc
CURRENT của workstream khác. Chưa kiểm chứng hành vi live hoặc khả năng vận hành
trên client khác; đóng gói không phải deployment.
""".encode("utf-8")
    contents["LICENSE"] = (ROOT / "LICENSES/MIT.txt").read_bytes()
    output = Path(output).resolve()
    if output == ROOT / "distribution":
        raise ValueError("Đích chứa bản đã phát hành. Chọn thư mục khác bằng --output.")
    package = output / PACK
    if package.is_symlink():
        raise ValueError(f"Thư mục đích là symlink: {package}")
    if package.exists():
        for path in package.rglob("*"):
            if path.is_symlink() or (path.is_file() and path.relative_to(package).as_posix() not in contents):
                raise ValueError(f"Nội dung ngoài danh sách tại đích: {path}")
    for name, data in contents.items():
        path = package / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    target = output / f"Revamp_Project_System_v{PACKAGE_VERSION}.zip"
    if target.is_symlink():
        raise ValueError(f"ZIP đích là symlink: {target}")
    with zipfile.ZipFile(target, "w", compression=zipfile.ZIP_STORED) as archive:
        for name, data in sorted(contents.items()):
            info = zipfile.ZipInfo(f"{PACK}/{name}", (1980, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            archive.writestr(info, data)
    return target


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    print(build(parser.parse_args().output))
