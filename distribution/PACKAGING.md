# Đóng gói local

Hai trình đóng gói Project yêu cầu `--output <directory>` khác thư mục gốc `distribution/` để tránh ghi đè bản đã phát hành. Mỗi bản dựng mới kèm `LICENSE` từ `LICENSES/MIT.txt` và liên kết nội bộ trong README. Tên phiên bản hiện tại chỉ xác định bộ nguồn được ghim. Không dùng bản dựng mới để thay thế ZIP cùng tên đã phát hành. Khi phát hành tiếp, chọn phiên bản phân phối mới.

## Central Hub for ChatGPT Project

Chạy `python -B distribution/build_central_hub_project.py --output <directory>` từ repository root.
Script sao nguyên byte 13 file runtime đã ghim trong README canonical và sao
`Central Hub/How to use.md` thành `USAGE.md`; tạo README/INSTALL phân phối riêng.
Không sửa control, không đụng Architecture Pack hoặc App. Các bản đã phát hành trong Git gồm
`distribution/Central-Hub-ChatGPT-Project/` và ZIP
`distribution/Central-Hub-ChatGPT-Project_v2.1.zip`.
Version theo CI 2.1, các component giữ version riêng. Khi nguồn active đổi, đối chiếu
lại pins/danh sách đóng gói; không tự tìm version lớn nhất hoặc đưa candidate vào.

Dùng `--output <directory>` để kiểm hai lần tạo độc lập. ZIP dùng ZIP_STORED,
thứ tự file và metadata cố định như convention hiện có. Chạy:

```powershell
python -B -m unittest discover -s distribution/tests -v
python -B -m pytest -p no:cacheprovider 'Central Hub/tests' -q
git diff --check -- distribution
```

Phép kiểm mới kiểm danh sách đóng, byte nguồn, pin/dependency, YAML, giải nén và
khả năng tái tạo. Không sửa kỳ vọng để che lỗi baseline của bộ kiểm cũ; ghi rõ lỗi
nếu còn tồn tại. Release dùng tag `central-hub-chatgpt-project-v2.1`, tên
`Central Hub for ChatGPT Project — v2.1`, asset ZIP ở trên. Notes ghi các version,
kết quả thực chạy và giới hạn; xuất bản không phải cài Project hoặc live verification.

## Revamp Project System

Chạy `python -B distribution/build_revamp_package.py --output <directory>` từ repository root.
Script sao nguyên byte 10 file canonical được chọn từ `Project CI/`, tạo README riêng,
giữ topology CI → `Revamp Project System/TASK_ROUTER.yaml`, rồi tạo
`<directory>/Revamp_Project_System_v3.1.1.zip` với metadata ZIP cố định và ZIP_STORED.
Hai lần chạy cùng nguồn
phải cho cùng byte. Version bộ v3.1.1 độc lập với CI v3.1, Router v2.2 và AT_R v1.2.
CI được ghim theo mục active trong CHANGELOG; khi CI đổi, phải
đối chiếu lại danh sách trước khi sửa script, không tự chọn version lớn nhất.

Giữ nguyên thư mục và ZIP Revamp v3.1.1 đã phát hành trong `distribution/` và Git.
Tiền nhiệm v3.1 được lưu nguyên byte trong `distribution/source_archive/`; đây là
archive không hoạt động, không là nguồn đóng gói. Release v3.1 trên GitHub giữ nguyên.
Quy tắc output ngoài Git ở phần hai pack 0.1.0 bên dưới chỉ áp dụng cho hai pack đó.
Không sửa trực tiếp bản sao trong package; sửa nguồn rồi tái tạo. Chạy
`python -B -m unittest discover -s distribution/tests -v` để kiểm danh sách, khớp byte,
đường nạp nguồn vận hành, giải nén và tái tạo. Các liên kết lịch sử ngoài package
vẫn cần repository gốc; không đưa archive hoặc tài liệu project khác vào gói.

## Hai pack 0.1.0

Hai thư mục là projection độc lập, không phải deployment hoặc release framework. Không dùng public-release-integration/gitlink, package registry, installer hoặc Actions. Đọc README bên trong từng pack để copy/cài; tệp này dành cho người bảo trì đóng asset.

## Kiểm tra trước đóng gói

Từ repository root, dùng Python và PyYAML đã có trong môi trường kiểm source. Không thay dependencies của runtime pack.

```powershell
python -B -m unittest discover -s distribution/tests -v
Push-Location 'Project Feather Core'
python -B -m unittest discover -s tests -p test_router_candidate.py
Pop-Location
python -B -m unittest discover -s 'Central Hub/tests'
git -c core.longpaths=true diff --check -- README.md distribution
```

FTH test dùng fixtures tạm. Nếu TEMP của môi trường không ghi được, đặt tempfile.tempdir tới workspace ghi được cho riêng process; không sửa source/tests để né sandbox.

## Tạo ZIP lặp lại

Chạy từ repository root. Truyền thư mục output tuyệt đối nằm ngoài tracked source; ví dụ workspace outputs. Không đưa ZIP vào distribution hoặc Git. Đoạn lệnh chỉ dùng standard library và từ chối ghi đè asset đã có. Chạy vào hai output directory mới để đối chiếu hash; không suy reproducibility chỉ vì code có fixed timestamp.

```powershell
@'
from pathlib import Path
import hashlib, sys, zipfile
out = Path(sys.argv[1]).resolve()
out.mkdir(parents=True, exist_ok=True)
for pack in ('FTH-Control-Pack', 'Central-Hub-Architecture-Pack'):
    root = Path('distribution') / pack
    target = out / (pack + '-v0.1.0.zip')
    if target.exists():
        raise SystemExit('Refuse overwrite: ' + str(target))
    with zipfile.ZipFile(target, 'x', compression=zipfile.ZIP_STORED) as archive:
        for path in sorted(root.rglob('*')):
            if path.is_symlink():
                raise SystemExit('Refuse symlink: ' + str(path))
            if path.is_file():
                info = zipfile.ZipInfo(pack + '/' + path.relative_to(root).as_posix(), (1980,1,1,0,0,0))
                info.create_system = 3
                info.external_attr = 0o100644 << 16
                info.compress_type = zipfile.ZIP_STORED
                archive.writestr(info, path.read_bytes())
    print(target.name, hashlib.sha256(target.read_bytes()).hexdigest())
'@ | python -B - '<ABSOLUTE_OUTPUT_DIRECTORY>'
```

`distribution/.gitattributes` giữ nguyên byte vùng phân phối qua checkout, tránh core.autocrlf đổi YAML/LICENSE và làm lệch asset so với nội dung đã kiểm. File này chỉ phục vụ Git của repository nguồn, không nằm trong archive. ZIP_STORED tránh khác biệt do bộ nén; giữ nguyên byte UTF-8/line endings của pack, kể cả TECHNICAL/LICENSE sao byte-exact. Packaging không thay placeholder: asset là adaptation template cần cấu hình, không falsely configured deployment.

## Kiểm archive sau tạo và giải nén

```powershell
python -B distribution/tests/test_release_packs.py --archives '<ABSOLUTE_OUTPUT_DIRECTORY>'
```

Lệnh kiểm duplicate/unsafe paths, inventory allowlist, metadata, CRC, nội dung và giải nén vào TemporaryDirectory để so byte với pack đã kiểm. Tests bảo vệ tracked FTH/Hub bằng hashes baseline toàn subtree; khi source evolve về sau, failure đòi review provenance chứ không tự cho phép cập nhật baseline để làm xanh test.

## Phát hành về sau

Asset names: FTH-Control-Pack-v0.1.0.zip và Central-Hub-Architecture-Pack-v0.1.0.zip. Tag proposal tương ứng: fth-control-pack-v0.1.0 và central-hub-architecture-pack-v0.1.0. Chưa tạo tag, GitHub Release, push hoặc deploy; các thao tác đó cần authorization riêng. Mỗi archive chứa thư mục gốc riêng cùng README/LICENSE/notes/scenarios nên người tải không cần đọc repo history.

Phân biệt SOURCE-DERIVED, STATICALLY VERIFIED, REGRESSION VERIFIED (configuration fixture/source-preservation), PACKAGING VERIFIED và LIVE VERIFIED. Quy trình đóng ZIP không tạo live evidence.
