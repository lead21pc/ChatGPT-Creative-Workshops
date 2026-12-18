# Sửa planner nhầm nguồn chưa đọc thành gaps

## Nguyên nhân đã xác minh

Trên nền local `75a02d35f0b849079605b94c8d9def8abaf354a2`, working tree ban đầu sạch. Lượt Civil trước sửa (`906ade817b0341d082e3e1ea570af4f4`) chọn `AFM-002` và `91_RECONCILIATION_RECORD.md`, nhưng đồng thời khai hai gaps chỉ nói cần đọc/đối chiếu chính các nguồn đó.

Planner chỉ nhận catalog/header và issue discovery ở trước bước loading. Chỉ dẫn cũ yêu cầu nêu gaps khi chưa đủ dữ liệu quyết định mà chưa phân biệt quyết định chọn nguồn với quyết định nội dung câu trả lời. Schema cũng chưa giải thích sự phân biệt này. `SemanticRuntime.Prepare` chặn mọi gaps trước loading, nên nhu cầu đọc hợp lệ bị biến thành BLOCKED.

## Thay đổi

- `.FthHost/SourcePlanner.cs`: làm rõ thời điểm trước loading trong chỉ dẫn; `modules`/`sources` chứa nhu cầu đọc/đối chiếu để Host nạp sau planning. `gaps` chỉ chứa trở ngại không thể giải quyết bằng việc chọn và nạp nguồn được phép, như không định vị được owner quyết định hoặc nguồn bắt buộc không khả dụng. UNKNOWN về nội dung thuộc việc suy luận trên package của primary. Bổ sung mô tả cùng nghĩa cho các trường trong schema.
- `.FthHost/M3Checks.cs`: mở rộng fixture hiện có để chọn nguồn 91; thêm ca Civil/91 được nạp, ACK và Complete, cùng ca thiếu nguồn 91 phải chặn trước primary. Các ca gaps thật, history/canon authorization, missing source, stale source, stage/revision/ACK tiếp tục chạy.

Giữ nguyên tên và kiểu của bảy trường, validator và cổng chặn gaps. Không xóa gaps bằng dò từ khóa, không bỏ qua kết quả planner, không thêm tầng sửa kết quả hoặc vòng retry. Không đổi provider, SQLite, dependency hoặc quyền đọc/ghi.

## Kiểm thử bằng mã

Build bản thử: `dotnet build .FthHost/FthHost.csproj --no-restore -o .FthHost/bin/PlannerFix/net10.0-windows -v minimal` — PASS, 0 cảnh báo/lỗi.

Build mặc định ban đầu không ghi đè được executable vì cửa sổ FTH cũ đang mở. Bản thử dùng thư mục output riêng, không đóng cửa sổ cũ hoặc đổi project configuration.

| Bộ kiểm thử | Kết quả |
| --- | --- |
| `--m3-test` | PASS, gồm ca nguồn chưa đọc được nạp và ca nguồn 91 thực sự bị thiếu phải BLOCKED. |
| `--m2-test` | PASS. |
| `--m25-test` | PASS. |
| `--semantic-test` | PASS. |
| `--provider-test` | PASS. |
| `--broker-test` | PASS. |
| `--test-en` | PASS. |
| `--test` | PASS khi chạy riêng. Lần đầu chạy song song với UI tiếng Anh gặp `OpenClipboard Failed (0x800401D0 (CLIPBRD_E_CANT_OPEN))`; chạy lại riêng đạt, không sửa hoặc bỏ assertion. |

`git diff --check` — PASS.

## Hồi quy live trên thiết lập cô lập

Đã chạy executable mới qua Windows Computer Use, provider Codex `0.173.0`, model `gpt-6.1-sol`, reasoning `low`, chat mới, operation `VerifiedCurrentLore`, không cấp quyền history/canon/write. Dùng CODEX_HOME riêng và bản sao đăng nhập ChatGPT trong thư mục ACL riêng. Giữ nguyên cổng kiểm tra cô lập của Host.

Gửi nguyên văn câu hỏi Civil của ca trước sửa, không thêm chỉ dẫn về gaps vào câu hỏi. Đối chiếu snapshot xác nhận user input giống hệt và toàn bộ kế hoạch nguồn giống hệt trước sửa ngoại trừ `gaps`:

```json
{"modules":["AFM-002"],"sources":["91_RECONCILIATION_RECORD.md"],"current_required":true,"issue_coverage":"narrow","issue_scopes":["group:civil-baseline","group:implementation-details"],"history_need":"none","gaps":[]}
```

Host đã giao và nhận ACK cho 00, 11, 91; discovery 92 và hai issue groups có proof riêng. Primary gọi `fth_package_ack` rồi `fth_submit_answer`. `accepted=true`, `package_ack=true`, stage/outcome `COMPLETE`; verifier bằng mã `PASS`.

Lượt sau sửa: `05377b836efc4620ac93230d8eb758c9`, revision `1`, evidence hash `F8D40DD514D48084D6CDC29018662B2EC9F4480F4767192B151F740DC00488AB`.

Checker execution độc lập trả `INCONCLUSIVE`: evidence vượt giới hạn 500000 ký tự của checker; Host không cắt evidence hoặc suy thành PASS. Semantic Review và Audit Checker không chạy trong lượt này. Chưa chứng nhận độc lập tính đúng ngữ nghĩa của câu trả lời hoặc độ chính xác planner/classifier trên mọi tác vụ.

Phiên thử đã đóng với exit code 0; bản sao auth.json được xóa. Hash AGENTS.md, config.toml và auth.json gốc không đổi. Không thực hiện chỉnh sửa canon hoặc tệp nguồn hiện hành.

## Evidence local

- `.FthHost/obj/m3-isolated-civil-snapshot.json`: snapshot lỗi trước sửa.
- `.FthHost/obj/planner-fix-live-civil-snapshot.json`: snapshot sau sửa với nguồn/chunks/ACK và output.
- `.FthHost/obj/planner-fix-live-ui-evidence.json`: kết quả hiển thị của verifier và checker.
- `.FthHost/obj/planner-fix-live-launch.json`: executable, hash assembly, PID, trạng thái dọn đăng nhập và hash profile gốc.

Assembly đã test tại `bin/PlannerFix/net10.0-windows/FthHost.dll` có SHA-256 `9c480dcab9961977d607f6b84bb76061ec8a1f44fbbd1c3d46b63d809b67042f`. Cửa sổ bản cũ không tự chuyển sang bản này.

Phạm vi hoàn tất: sửa hợp đồng planner và xác minh lại đúng ca live từng bị chặn. Giới hạn kích thước checker là vấn đề riêng, không sửa trong task này. Chỉ commit local các file đã kiểm chứng; không push remote.
