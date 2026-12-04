# Kiểm chứng Phase B

Case set và rubric cố định: `cases-v1.json`, commit `fe8bd9977467b08dc22710c7e88e96429272ac72`.
Campaign chính thức: `runs/2026-12-04-campaign-01/`. Không xóa, ghi đè hoặc chọn riêng các lượt PASS.

## Kiểm ứng dụng không gọi API thật

```powershell
dotnet restore RevampNext.sln
dotnet build RevampNext.sln --configuration Release --no-restore
dotnet test tests/RevampNext.Tests --configuration Release --no-build --no-restore --filter 'Category!=LiveSmoke&Category!=Qualification'
```

Phiên sandbox hiện tại không truy cập được Credential Manager/HttpListener như phiên Windows thật; chạy các test đó ngoài sandbox. Restore lần này dùng cache `C:\Users\Sheeplark\.nuget\packages`; không đổi dependency. NuGet vulnerability metadata chưa tải được (NU1900); build/test không lỗi.

## Official Q1–Q8

Runner nằm trong `OfficialQualificationTests.cs`, dùng đúng `IssueCoordinator`, `SemanticPackageLoader`, `ContextAssembler`, `OpenAiResponsesAdapter`, validator và `IssueStore` của sản phẩm. Rubric ở case artifact, không đưa vào target input. Q5 có 2 call; Q8 có 2 call và tạo store/coordinator/adapter mới sau khi close. Tối đa 10 call, không retry. Một test runner PASS chỉ chứng minh cấu trúc và persistence; semantic judgment được ghi riêng sau review ngoài target Reasoner.

Không cần chạy lại campaign đã đạt chỉ để xem evidence. Nếu thực sự cần campaign mới theo quyền được cấp, chọn thư mục mới và ghim commit thực tế trước chạy:

```powershell
$env:REVAMP_RUN_QUALIFICATION = '1'
$env:REVAMP_APPLICATION_REVISION = git rev-parse HEAD
$env:REVAMP_QUALIFICATION_ROOT = '<absolute path to a NEW campaign directory>'
dotnet test tests/RevampNext.Tests --no-restore --filter 'Category=Qualification' --logger 'console;verbosity=normal'
```

Credential lấy từ target được cấu hình sẵn trong Windows Credential Manager; không env-key fallback. Cấu hình riêng campaign 300s / 16384 output token / 120000 ký tự không ghi đè config User.

## Đọc evidence

- `campaign.json`: case/rubric/model/provider/package/application revision được chốt trước call đầu.
- `Qn/case.json`: input tự nhiên và rubric; rubric chỉ dùng cho evaluator.
- `Qn/app-data/issues/*/calls/*.json`: input revision, toàn instructions, request body gồm schema, cấu hình timeout/context, provenance và trạng thái call.
- `Qn/app-data/issues/*/results/*.json`: output có cấu trúc đầy đủ, model provider trả về và usage.
- `Qn/evaluation.json`: structural check, semantic judgment, rationale và danh sách result được review. Q8 chấm persistence riêng.
- `verification.json`: đối chiếu 10 snapshot, hash canonical package và scan 36 artifact ứng dụng.
- `readability/`: bản sao dữ liệu và 9 ảnh GUI thật; `check.json` tách quan sát của Codex khỏi xác nhận User.
- `PHASE_B_REPORT.md`: báo cáo A–J và giới hạn bằng chứng.

Không nhập rubric vào GUI hay context của Reasoner khi kiểm tiếp.
