"""Đóng gói bộ Central Hub Project đã ghim, không đổi control hoặc chọn version mới."""
from pathlib import Path
import argparse
import zipfile

ROOT = Path(__file__).resolve().parent.parent
PACK = "Central-Hub-ChatGPT-Project"
VERSION = "2.1"
FILES = (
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
)
README = """# Central Hub for ChatGPT Project — v2.1

Đây là Central Hub deployment package for ChatGPT Project: bản phân phối dẫn xuất
của bộ Project hiện hành trong repository. Nguồn canonical vẫn ở
[Central Hub](https://github.com/lead21pc/ChatGPT-Creative-Workshops/tree/main/Central%20Hub).
Sửa nguồn rồi tái tạo package, không sửa bản sao và coi nó là nguồn có thẩm quyền độc lập.

Package này khác Central-Hub-Architecture-Pack (kiến trúc tham chiếu/starter) và
Central-Hub-App (ứng dụng riêng). Nó không chứa App, ImageT, archive hoặc candidate.

| Thành phần | Version |
| --- | --- |
| Hub CI / Router | 2.1 / 2.1 |
| Architecture / Catalog | 2.2 / 2.2 |
| AIS | 2.0 |
| Technical / Authoring / Food | 1.2 / 1.1 / 0.4 |
| Shopping Entry / Search | 1.3 / 1.2 |
| Media Entry / Movie / Music | 1.2 / 1.1 / 1.1 |

Version package theo active Hub CI; mỗi thành phần giữ version riêng.
Xem [cài đặt](INSTALL.md) và [cách dùng hiện hành](USAGE.md), sao nguyên byte từ
`Central Hub/How to use.md`. README/INSTALL là tài liệu phân phối, không phải control.
Tái tạo từ repository: `python -B distribution/build_central_hub_project.py`.

Đã kiểm đóng gói, byte nguồn và hợp đồng tĩnh; chưa cài hoặc kiểm chứng live bộ này
trên ChatGPT Project hay client khác trong tác vụ đóng gói. Không suy kiểm chứng App
hoặc hành vi live từ ZIP. Bằng chứng của revision trước giữ phạm vi ghi tại
[nhật ký nguồn](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/main/Central%20Hub/RUNTIME_EVIDENCE_CHANGELOG.md).
Gói này dùng [giấy phép MIT](LICENSE). Giữ thông báo bản quyền và giấy phép khi phân phối.
"""
INSTALL = """# Dựng Central Hub trong ChatGPT Project

1. Giải nén ZIP. Giữ nguyên tên file và cây thư mục `Central-Hub-ChatGPT-Project/`.
2. Đặt toàn bộ nội dung `HUB_CI_v2.1.md` vào Project Instructions.
3. Cung cấp 12 file runtime còn lại làm Project Sources: Router, Architecture,
   Catalog, AIS và toàn bộ 8 module dưới `library_modules/`. Giữ tên và đường dẫn
   đã khai báo nếu môi trường cho phép. README, INSTALL và USAGE chỉ là hướng dẫn.
4. Theo hợp đồng hiện hành, tập nguồn được chấp nhận phải cung cấp đúng một binding
   cho mỗi artifact đã ghim. Đối chiếu Module ID, Package ID khi có, runtime role,
   status, version và toàn bộ nội dung với file trong gói. Phải đọc được FULL_FILE;
   kết quả tìm kiếm, tên file hoặc header riêng lẻ chưa đủ.
5. Nếu upload không giữ folder vật lý, giữ tên file chính xác và dùng đường dẫn
   trong Catalog/entrypoint để xác định đúng tệp cần đối chiếu bằng metadata và
   toàn bộ nội dung ở bước 4; đường dẫn không tự cấp danh tính hoặc authority.
   Không tự tạo alias, ID Library, resolver hoặc mapping mới; không
   sửa Router/Catalog để đoán đường dẫn. Chỉ tiếp tục phần việc phụ thuộc khi môi
   trường thực sự phân giải và đọc đầy đủ đúng nguồn. Nếu chưa xác minh được,
   báo binding còn thiếu và chặn phần phụ thuộc theo Router.

Đường dẫn trong ZIP bảo toàn topology nguồn; không tự tạo runtime locator. README
canonical hiện yêu cầu một bản đúng cho mỗi nguồn đã ghim trong tập nguồn được chấp
nhận; không ghim ID Library cá nhân. Quan sát folder Library ở một môi trường cũ
không bảo đảm upload hoặc phân giải trên mọi client.

Cung cấp file không tự kích hoạt module. Hub Router chọn package theo phần việc;
Shopping và Media chỉ đọc lá cần dùng. Hub quyết định nhu cầu bằng chứng và Router
chuyển phần việc tới AIS độc lập. Không nạp tất cả module như một chế độ thường trực.

Sau khi cài, dùng một yêu cầu thật thuộc phạm vi cần thử. Có thể yêu cầu receipt
chẩn đoán như USAGE mô tả để kiểm identity/version, nguồn thực đọc, phần việc được
chọn và blocker. Đối chiếu với file đã cung cấp; receipt do model trả không tự chứng
minh thao tác đọc hoặc tool đã chạy. Ghi nguồn quan sát, môi trường và giới hạn khi
đánh giá. Tác vụ phân phối này không thực hiện các bước cài/kiểm live đó.
"""


def build(output):
    source = ROOT / "Central Hub"
    readme = (source / "README.md").read_text(encoding="utf-8")
    if any(f"]({name})" not in readme for name in FILES):
        raise ValueError("Bộ nguồn không còn khớp README active; cần đối chiếu lại trước khi đóng gói.")
    paths = {name: source / name for name in FILES}
    paths["USAGE.md"] = source / "How to use.md"
    for path in paths.values():
        if path.is_symlink() or not path.is_file():
            raise ValueError(f"Nguồn không phải file thường: {path}")
    contents = {name: path.read_bytes() for name, path in paths.items()}
    contents.update({"README.md": README.encode("utf-8"), "INSTALL.md": INSTALL.encode("utf-8")})
    contents["LICENSE"] = (ROOT / "LICENSES/MIT.txt").read_bytes()
    output = Path(output).resolve()
    if output == ROOT / "distribution":
        raise ValueError("Đích chứa bản đã phát hành. Chọn thư mục khác bằng --output.")
    package = output / PACK
    target = output / f"{PACK}_v{VERSION}.zip"
    if package.is_symlink() or target.is_symlink():
        raise ValueError("Từ chối ghi đích symlink.")
    if package.exists():
        for path in package.rglob("*"):
            if path.is_symlink() or (path.is_file() and path.relative_to(package).as_posix() not in contents):
                raise ValueError(f"Nội dung ngoài danh sách tại đích: {path}")
    for name, data in contents.items():
        path = package / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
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
