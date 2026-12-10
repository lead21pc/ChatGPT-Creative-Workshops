# Revamp Next — cleanup và chuẩn bị release, 09/12/2026

**ARCHITECTURE CLEANUP COMPLETE — RELEASE STILL BLOCKED.**

## Architecture cleanup

Nguyên nhân chồng lấn đã xác nhận: Workbench dùng IssueCoordinator để đọc cấu
hình, nút legacy mở MainWindow có quyền authoring, IssueStore trộn đọc với ghi/
recovery, promotion cũ chỉ kiểm integrity/smoke và verifier luôn trả mã 2.

Đã tách RuntimeSettings cho cấu hình/provider credential reference/status;
Workbench và SettingsWindow không còn dùng IssueCoordinator. Hai exception dùng
chung được giữ ở current. App khởi động Workbench và không tạo coordinator Issue.
MainWindow, IssueCoordinator, IssueStore và ContextAssembler của Issue đã rời
source active. Không còn đường tạo Issue/Revision, export/import Host workflow
cũ từ Workbench. Reader nhỏ hiển thị Issue/Revision/call/current result và Host
metadata chỉ đọc; không recovery, replay hoặc ghi dữ liệu.

Models, SourceResolver, WorkProductValidator, ReasonerAdapter,
OpenAiResponsesAdapter, HostPacketFormat, credential, JSON/persistence và helper
compatibility còn cần được giữ tại current. Không đổi semantic M1–M4, provider,
CLI architecture, storage format hoặc migration dữ liệu.

File chính: src/RevampNext.Core/RuntimeSettings.cs, LegacyIssueReader.cs,
ActiveCallExistsException.cs, ContextTooLargeException.cs; App.xaml.cs,
WorkbenchWindow.xaml/.cs, SettingsWindow.cs; Directory.Build.props; tests và
promotion/scan/verifier tooling.

## Archive

33 file nguồn/test/tài liệu chuyển byte-exact vào
`../Source_Archive/RevampNext-Legacy/`; `source-manifest.json` giữ SHA-256.
Gồm 11 file source, 16 file snapshot test và 6 tài liệu/fixture legacy.
Hash kiểm lại đạt 33/33; source/project/solution active không tham chiếu archive.
Archive không có project build, không thuộc solution và không được runtime load.

Preflight chọn đúng Source_Archive đang có với PASS_SHARED. Checker là công cụ
trước move: các lần thử hậu kiểm từ đường dẫn đã move bị từ chối vì nguồn đã
vắng/đã ở archive, không được tính là PASS. Hậu kiểm thực hiện bằng hash, đường
dẫn và reference scan. Không tạo archive root mới hay tái kích hoạt source cũ.

## Public/local boundary

Source/test/verifier/contract, summary đã review và archive source là nhóm có
thể review để track. `.gitignore` giữ raw campaign, journal, app-data, ảnh chưa
review, artifacts/candidate/publish/ZIP, logs và `.env.local` ở local.
Không xóa raw evidence. `git check-ignore` đã đối chiếu các nhóm này.

73 đường dẫn raw qualification/runtime vẫn đang tracked từ trước, gồm một Issue
đã staged; ignore không untrack chúng. Staged baseline ngoài task cũng còn nguyên.
**PUBLICATION BLOCKED**; không tự sửa index hoặc sanitize/xóa archive lịch sử.

## Secret audit

- **OBSERVED SECRET:** không phát hiện leak trong phạm vi scan. Credential vẫn ở
  Windows Credential Manager và `.env.local` local đã ignore; không xuất giá trị.
- **SUPPORTED RISK:** raw runtime material đang tracked; staged baseline ngoài
  scope; snapshot lịch sử có thể có metadata đường dẫn máy cần review public riêng.
- **NO SECRET FOUND IN SCANNED SCOPE:** root/source/test/tools, qualification,
  raw evidence mới của task, index/diff, 585 blob lịch sử reachable từ mọi local
  ref của Revamp Next, archive và bundle cuối. So khớp pattern cùng giá trị env/
  credential thực dùng trong bộ nhớ. Một hằng fixture giả được review riêng bằng
  SHA-256; không bỏ qua exact known credential.
- **NOT CHECKED:** subsystem ngoài Revamp Next, Git object không reachable từ local
  refs, remote artifact chưa có local và mọi dạng dữ liệu riêng ngoài khả năng
  pattern/known-value scanner. Pattern sạch không cấp quyền public raw journal.

Không rotate credential, rewrite history hoặc công bố dữ liệu.

## Runtime / qualification

Core và Windows Desktop Runtime **10.0.16** đã cài, SHA-512 gói Microsoft khớp,
chữ ký hợp lệ. Process mới thực tế nạp CoreCLR/WPF 10.0.16. Installer trả 3010:
Windows vẫn yêu cầu restart; không tự reboot. SDK giữ 10.0.301.
Policy đối chiếu: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core

| Kiểm chứng | Kết quả |
|---|---|
| Build Debug / Release | Đạt, 0 warning / 0 error trong các lượt host cuối |
| Regression hiện hành Debug / Release | **105/105 mỗi cấu hình** |
| Promotion tests | **17/17**, gồm source mismatch, thiếu qualification/gate, digest, atomic swap/rollback fixture |
| Scanner / normalizer / verifier | **7/7**, gồm cả nhánh fixture QUALIFIED và nhánh thiếu evidence BLOCKED, không ghi đè |
| WPF integration dùng API + Codex CLI thật | **1/1**, inspection → handoff → mutation → interpretation |
| GUI process candidate thật | Hai workstream/API riêng, giữ draft/transcript/current, history không đổi journal |
| Legacy UI reader | Đọc Issue/Revision lịch sử tổng hợp trên bản sao; byte giữ nguyên |
| Candidate startup/store/identity/runtime | Smoke đạt từ process thật |
| Candidate và ZIP cuối | Scan đạt; digest và runtime metadata khớp |

245 test trước cleanup và 105 test hiện hành là hai tập khác nhau; xem
`TEST_DISPOSITION.md`. Test authoring cũ được archive, không xóa mất để làm suite
xanh. Các lỗi sandbox ở Credential Manager, loopback, CLI/terminal được giữ cùng
kết quả host; không sửa sản phẩm để né hạn chế môi trường.

Live WPF run giữ Completed / Succeeded / Passed và CLI_REPORT_ONLY; test đọc
byte target độc lập trước teardown. Harness dùng setter/SendAsync trong WPF,
không được nâng thành toàn bộ thao tác GUI process. DLL App/Core của harness
khớp byte candidate cuối. GUI hai workstream chạy trên candidate trước trong
cùng task; payload runtime được chứng minh trùng byte candidate cuối, tooling
source thay đổi sau đó đã được rebuild. Không relabel campaign .NET 8/.NET 10 cũ.

Verifier campaign-final vẫn **BLOCKED**. Đã đạt servicing, regression, multiple
workstreams, history, secret scan, compatibility và candidate basis. Chưa đủ:
GUI process full path có CLI mutation/interpretation; toàn bộ failure thật
(API failure/cancel, CLI timeout/invalid-partial/blocked/verification failure);
bốn restart boundary trên payload hiện hành; terminal quick-fix → API revalidation;
và old-binary data-preservation của campaign mới. Evidence lịch sử/fixture không
được nâng loại để đóng các gate này. Không thêm fault transport để ép gate xanh.

## Candidate

- Path: `artifacts/candidates/release-preparation-1.0.0-20261209-verified/`
- Product: **Revamp Next 1.0.0**; framework `net10.0-windows`; minimum/runtime loaded 10.0.16.
- Commit: `f65365a4f4dc080c3b31fb1e656749341e18b4c7`; workingTreeDirty **true**.
- Source state digest: `21ea6fed1ddc987f648e71e45a1e4c9d5ca73d1bb37616d555a6f36b3af1af50`.
- Payload digest: `b8f1f66deb031f3a9627962a4ac5c07d5627278e3d46b7d2447f52acd4fa843d`.
- Build UTC: `2026-12-09T16:28:13.1424903Z`; smoke UTC: `2026-12-09T16:28:16.3457764Z`.
- qualificationBasis: **NOT_TESTED** trong metadata; assessment riêng vẫn BLOCKED,
  không đổi timestamp smoke thành qualification accepted.

Candidate này build mới từ source đã chốt, không sửa metadata candidate cũ.
Các candidate/bundle thử trước vẫn local và không được gọi là official.

## Promotion

**Không local promote.** Assert-ReleaseGates thực tế từ chối qualification BLOCKED;
source hiện tại đã được so digest khớp candidate. Gate kiểm source, qualification
cùng payload, servicing và scan lại bundle; smoke riêng không đủ.

Official vẫn bản cũ: SOURCE != OFFICIAL. Không đổi current/previous/launcher,
không tạo GitHub Release. Đây là chuẩn bị local, không phải phát hành.

## Release bundle

`artifacts/releases/RevampNext-1.0.0-preparation-verified-20261209.zip`

ZIP SHA-256: `91af1c02bfee079b7efda79ce8b4fe919157ccd77a371addb904c0903cd582e3`.

12 file runtime: EXE, DLL, deps/runtimeconfig, SemanticPackage, version.json.
Scan trực tiếp các entry byte của ZIP đã đóng đạt; payload digest khớp candidate,
không phát hiện secret, file bất ngờ hoặc đường dẫn máy trong scope scanner.
Không chứa raw qualification, user data, source snapshot, logs hoặc credential.

DLL dùng PathMap/không phát PDB. EXE apphost Microsoft có CodeView build path;
normalizer chỉ rút path trong record RSDS của PE chưa ký thành basename, giữ
GUID/age và kích thước; test parser và smoke sau normalize đạt. Không giả DLL
sạch chỉ vì đã bỏ PDB. Bundle vẫn là **preparation**, không phải official release.

## Data / rollback

Không mở/sửa dữ liệu production. Legacy và conversation không migration thành
nhau; reader không recovery/ghi. Hash 33 snapshot archive và staged diff giữ nguyên.
Mutation live chỉ trên fixture; report/call giữ provenance và không được biến
thành quyền replay. Target tạm được test teardown theo fixture, không phải rollback.

Current/previous official không đổi. Procedure rollback binary tối thiểu ở
`RELEASE_CONTRACT.md`: đóng app, đổi ba tên thư mục cùng root, khôi phục khi swap
lỗi; không rewrite conversation/legacy hoặc hoàn tác mutation target.

## Git state

Không stage, commit, push, branch, tag, GitHub Release hoặc publish/deploy external.
HEAD và branch main không đổi. Staged diff đối chiếu byte-exact với baseline;
không unstage/reset/clean/stash hay dùng worktree để né dirty tree.

## Kiểm tiếp các gate còn thiếu

1. Dùng EXE candidate trên data root tổng hợp mới; giữ nguyên raw campaign này.
2. Qua GUI bind target fixture và Codex, đi đủ inspection → chốt handoff chưa
   chạy → cấp quyền riêng → mutation → interpretation; đối chiếu byte target độc lập.
3. Kiểm từng failure đúng production path; lưu call/run/error/process output và
   hash target trước/sau. Nếu không tạo được lỗi invalid/partial qua transport thật,
   giữ NOT_TESTED; không thay bằng mock hoặc sửa report để khớp schema.
4. Với từng ranh giới Pending API, Running inspection, sau mutation trước
   interpretation và Running execution: chỉ dừng PID fixture đã xác nhận, mở lại
   cùng data root; so Interrupted/Unknown, số call/run không tăng và mutation còn nguyên.
5. Mở terminal trực tiếp trên fixture, sửa ngoài Revamp, xác nhận journal không
   tự đổi; lượt tiếp theo chỉ cho đọc phải reinspection nội dung mới, không nhận
   output terminal làm evidence/verification hoặc tái dùng grant.
6. Trên bản sao data, dùng binary previous/old reader rồi so toàn bộ hash; không
   mở production data. Tạo output verifier mới bằng --output, không ghi đè evidence.

## Final verdict

**RELEASE BLOCKED**
