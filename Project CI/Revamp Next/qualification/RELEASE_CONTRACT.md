# Ranh giới qualification và phát hành

Workbench là UI authoring hiện hành duy nhất. Issue/Revision/Host cũ chỉ được đọc;
reader không recovery, replay hoặc ghi dữ liệu. Source lịch sử ở
`../Source_Archive/RevampNext-Legacy/`, ngoài solution và ngoài payload.

Phiên bản sản phẩm: **1.0.0**. Framework: `net10.0-windows`, servicing tối thiểu
`10.0.16` theo metadata Microsoft ngày 09/12/2026. Trước lần cutover sau phải
đối chiếu lại policy; số patch được ghim không phải cam kết luôn hiện hành.

M5 giữ các gate: regression Debug/Release, GUI happy path và nhiều workstream
có isolation, lịch sử không promote, failure qua app thật, bốn ranh giới restart,
terminal quick-fix → reinspection/API, compatibility không đổi byte và rollback
không hoàn tác target. Fixture không thay bằng chứng live. `CLI_REPORT_ONLY`
không phải xác minh độc lập. Journal đủ cấu trúc không tự chứng minh GUI đạt.

Verifier ghi output mới bằng `--output`; không ghi đè campaign, journal hoặc
verification cũ. Mã 0 là QUALIFIED, mã 1 có FAILED, mã 2 là BLOCKED/NOT_TESTED.
QUALIFIED đòi đủ gate và basis trùng source digest + payload digest, kèm runtime
đã nạp. Không đổi metadata campaign cũ để làm bằng chứng cho binary mới.

Promotion kiểm lại basis source hiện tại, kết quả verifier, servicing đã cài và
scan byte bundle tại thời điểm thao tác. Smoke phải đọc được báo cáo do chính
process tạo: Workbench startup, store mở, hash assembly, version và runtime đã nạp.
Smoke/integrity riêng không cấp authority promotion.

Public được phép chứa source/test/verifier, fixture tổng hợp đã review,
summary đã review, metadata template và source archive. Raw prompt/response,
journal, CLI report, snapshot source riêng, logs, ảnh chưa review, output publish,
candidate, ZIP và credential chỉ local. Ignore không untrack file đã có trong
index; các file raw đã tracked và staged baseline cần disposition riêng trước
publication. Task cleanup không có quyền sửa index.

Bundle runtime chỉ chứa EXE/DLL, deps/runtimeconfig, SemanticPackage và version.
Không PDB, dữ liệu user, source snapshot hoặc raw qualification. Scan kiểm byte
binary thực tế, pattern, giá trị credential local đã biết, đường dẫn máy và file
ngoài danh sách; kết quả không bảo đảm nhận diện mọi secret hoặc mọi dữ liệu riêng.

Rollback: đóng app, giữ nguyên dữ liệu và target, dùng thư mục tạm cùng runtime
root để đổi tên `current` → tạm, `previous` → `current`, tạm → `previous`;
nếu bước thứ hai thất bại thì khôi phục tạm → `current` trước khi mở launcher.
Chỉ đổi binary, không recovery/migration hay hoàn tác mutation. `previous` là
fallback, không phải official thứ hai. Không tự xóa current/previous khi lỗi.
