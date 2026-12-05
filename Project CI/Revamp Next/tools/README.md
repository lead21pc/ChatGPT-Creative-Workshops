# Runtime chính thức Revamp Next

Owner của promotion: `tools/promote-runtime.ps1` (PowerShell 7). Không có updater trong app.

Source nằm trong repository; candidate riêng tại `artifacts/candidates/<id>`.
Runtime mặc định ngoài repository: `%USERPROFILE%\Apps\RevampNext\current\RevampNext.App.exe`.
Đường dẫn này ổn định, có thể mở trực tiếp hoặc tự tạo shortcut trỏ đúng EXE đó.
Dữ liệu vẫn ở `%LOCALAPPDATA%\RevampNext`; credential vẫn trong Windows Credential Manager.

```powershell
# Từ bất kỳ working directory nào, dùng đường dẫn tuyệt đối tới script.
$tool = 'C:\Users\Sheeplark\Desktop\CI Versioning Audit & Changelog\Project CI\Revamp Next\tools\promote-runtime.ps1'
& $tool -Mode BuildCandidate
# Dùng candidate path vừa được in ra. Không tự chọn thư mục mới nhất.
$candidate = '<candidate path>'
& $tool -Mode VerifyCandidate -CandidatePath $candidate
& $tool -Mode Status
# Chỉ khi người dùng đã cho phép cập nhật runtime chính thức:
& $tool -Mode Promote -CandidatePath $candidate
& $tool -Mode Status
```

`BuildCandidate` build Release, chạy toàn bộ regression không live, kiểm diff rồi
publish framework-dependent thành thư mục mới. Không single-file/trim/self-contained.
`VerifyCandidate` kiểm dependency, semantic package, SHA-256 toàn bộ payload,
khởi chạy MainWindow với data root thử riêng và đóng cửa sổ bằng CloseMainWindow;
không gọi API hoặc tạo Issue. Chỉ lúc đó ghi `verifiedAtUtc`.

`version.json` chứa `gitCommit`, `workingTreeDirty` (toàn repository),
`sourceStateDigest`, `builtAtUtc`, `configuration`, `candidateDigest`, `verifiedAtUtc`.
`sourceStateDigest` là SHA-256 danh sách đường dẫn + SHA-256 bytes thực tế của
`src`, `tests`, `tools`, solution và `.gitignore`, gồm file tracked và untracked
không bị ignore, loại generated output theo Git ignore. File tracked bị xóa có
dấu DELETED. Không hash/copy qualification data hoặc credential. HEAD không đại diện
đầy đủ source khi dirty. `candidateDigest` hash tất cả file publish ngoại trừ
`version.json`; dấu verify chỉ có ý nghĩa với payload khớp digest. Đây là provenance
cục bộ, không phải chữ ký chống sửa metadata có chủ ý.

`Status` kiểm integrity official, hiển thị HEAD/dirty/digest source và provenance
official. Match yêu cầu cùng HEAD và source digest; thay đổi dirty ở tài liệu/data
ngoài tập input không tự làm binary khác. File/tool source mới làm digest khác.

Promotion từ chối app đang chạy (kể cả bản dev/candidate), candidate thiếu/sai file,
chưa verify, runtime trong repository, path liên kết hoặc candidate/runtime chồng lấn.
Đóng app rồi gọi lại; công cụ không kill process. Candidate được copy hoàn chỉnh
vào `staging`, kiểm lại payload và metadata trước khi chuyển `current` sang `previous`,
rồi đổi `staging` thành `current`. Lỗi đổi tên sẽ khôi phục `previous` thành `current`.
Một previous được giữ; lần promotion tiếp theo mới thay fallback này.
Khóa file ngăn hai promotion đồng thời. Đây là đổi tên thư mục Windows có rollback,
không phải giao dịch chống mất điện: nếu máy dừng giữa hai lần đổi tên và thiếu
`current` nhưng còn `previous`, đóng app rồi đổi tên `previous` thành `current`
trước khi thử lại. Không xóa dữ liệu trong `%LOCALAPPDATA%`.

```text
WRITE SOURCE != PROMOTE RUNTIME
VERIFY CANDIDATE != UPDATE OFFICIAL RUNTIME
DEBUG AUTHORITY != RUNTIME UPDATE AUTHORITY
```

Task chỉ debug/build/test phải dừng ở candidate đã verify. Chỉ chạy Promote khi
người dùng cho phép cập nhật runtime. Script không tự cấp quyền này.

Kiểm thử gate không cần dependency mới: `pwsh -File tools/test-promotion.ps1`.
Fixture kiểm copy/swap lỗi bằng fault injection cục bộ, không đụng runtime thật.
Sau promotion cần smoke EXE tại `current`, đối chiếu payload + metadata candidate,
và chạy Status. Không dùng API live chỉ để kiểm deployment.
