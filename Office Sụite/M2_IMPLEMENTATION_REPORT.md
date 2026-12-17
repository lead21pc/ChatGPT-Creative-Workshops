# M2 — Báo cáo triển khai local

## Phạm vi và quyết định

Triển khai M2 trên working tree `master`, nền HEAD `352240d2b7691cbf228a7a65e6ebe6169bdce4ab`. Người dùng xác nhận tiếp tục trên các thay đổi provider/UI chưa commit có sẵn. Không push, không triển khai independent checker, M2.5 hoặc M3.

Đề xuất được chấp nhận với điều chỉnh tích hợp cục bộ: dùng binding resource tường minh trong catalog thay việc runtime chọn phiên bản từ Router; controlled apply tạo JSON trong chính lượt broker đã kiểm delivery/ACK, tránh chuyển sang một call edit không có bằng chứng đọc control.

## Tệp thuộc thay đổi M2

- `AntiDriftCatalog.json` (mới): owner duy nhất cho metadata Anti-Drift mà Host thực thi; 8 control, binding/payload reference, include/exclude trigger, hard/conditional dependency, 6 shared condition definitions. Được embedded bởi `FthHost.csproj`.
- `AntiDrift.cs` (mới): catalog validation, classifier schema/call, tri-state, pinned union, deterministic fixed point, operation/gate state, trace projection và immutable snapshot.
- `AntiDriftChecks.cs` (mới): fixture cơ chế M2 và 5 qualification contract fixture dùng phản hồi giả lập.
- `RoutingCatalog.cs`: lấy Anti-Drift từ catalog; giữ nguồn/module/bootstrap hiện có. Không còn chọn control bằng metadata Router.
- `RoutingControl.cs`: ranh giới `SourcePlanInput`; production source planner chỉ khai module/source. Host thêm control resource requirements từ kết quả graph Anti-Drift riêng. Compatibility constructor cũ được giữ cho fixture legacy, không được dùng trong đường `Semantic.RunTurnAsync` production.
- `Semantic.cs`, `SemanticRuntime.cs`: classifier chạy trước primary, khóa activation, chặn control chưa được Host chọn, kiểm delivery/ACK trước nghiệm thu, lưu evidence và lỗi.
- `SourceBroker.cs`: xuất bản chụp nội dung/chunk/token/ACK bất biến và trạng thái loaded/ACK/pending; không thay cơ chế đọc/ACK hiện có.
- `Chat.cs`, `Host.xaml`: gate ON/OFF, nhập pinned IDs, Control Trace từ Host, trace riêng theo chat; controlled apply dùng broker và gate bắt buộc ON.
- `ReviewPanel.cs`: nhận canon trong phiên bắt buộc controlled path; thay đổi bản nháp trong lúc kiểm tra làm chặn việc nhận canon.
- `Codex.cs`: chuyển output schema cho call classifier không có công cụ.
- `OpenAiResponsesProvider.cs`, `OpenAiCompatHttpProvider.cs`, `AnthropicHttpProvider.cs`: hỗ trợ output schema classifier; compat truyền output limit khi được yêu cầu.
- `Host.xaml.cs`: entry `--m2-test`.
- `SemanticChecks.cs`, `Verify.cs`: cập nhật fixture canonical binding, kiểm gate bắt buộc của canon và controlled apply cùng lượt ACK.

Các thay đổi provider/UI có sẵn trước nhiệm vụ vẫn được giữ. Danh sách trên là các tệp được M2 tạo hoặc tiếp tục chỉnh sửa, không phải danh sách toàn bộ dirty tree.

## Hành vi

Gate OFF không gọi classifier; trace ghi OFF, NOT RUN, UNCONTROLLED. OFF không cấp trạng thái verified/checked. Các operation typed khác Discussion bắt buộc controlled path; UI hiện có đường nhận canon và controlled apply được nối vào policy này. Không dò keyword để bật gate. VerifiedCurrentLore/FormalAudit có contract typed; ứng dụng chưa có nút operation riêng cho hai loại này.

Gate ON chạy call classifier riêng với session không có công cụ và không có history. Input gồm request, operation, catalog; giới hạn request 32000 ký tự, timeout 60 giây, output request 2048 token và validation tối đa 16000 ký tự. Codex dùng isolation contract broker hiện có; HTTP không cấp FTH tools. Provider/model identity phải khớp. Schema có đúng selected_ids, đủ 6 conditional_flags và short_reason. ID/condition thiếu hoặc sai làm BLOCKED; không retry tự động. short_reason không được dùng để quyết định activation.

Host lấy selected UNION pinned rồi mở hard/conditional edges tới fixed point. yes và uncertain đều mở cạnh; uncertain được giữ nguyên cùng đường activation trong evidence. no không mở cạnh. Không có điều kiện authorization trong contract applicability.

Primary khai source plan với direct AFM-* và conditions rỗng. Không được thêm control ID, thay conditions hay bỏ pin bằng cancel revision. Source read của control ngoài tập Host chọn bị chặn. Control graph không chứa module/node/issue; adapter route chỉ nhận danh sách resource requirements đã mở rộng.

Trace gồm ON/OFF, classifier state, selected/pinned/expanded, tri-state conditions, nguồn loaded/ACK/pending, revision và ready/blocked/uncontrolled. Trace không đọc prose model, không cấp badge chứng minh chất lượng ngữ nghĩa.

Snapshot là JSON canonical hóa bất biến và EvidenceSha256; persist trong SQLite dưới kind evidence theo hash. Chứa turn/provider/model/reasoning/input/operation/gate, nguyên catalog và hash/version, classifier raw/validated, selected/pinned/expanded/uncertainty, revision, nội dung nguồn thực tế, chunks, token, ACK, thread/binding-generation evidence, tool events/rejections và final result khi đã nghiệm thu. Nội dung không phụ thuộc việc đường nguồn còn nguyên sau lượt.

EOF, ordered chunk completeness, terminal token, ACK, hash/freshness và issue revision binding vẫn dùng cơ chế delivery hiện có. Không coi attachment, độ dài file hay lời model là bằng chứng đọc.

## Kiểm chứng

- `dotnet build .FthHost/FthHost.csproj --no-restore -v minimal`: PASS, 0 warning, 0 error.
- `--m2-test`: PASS; OFF/ON, isolated call, invalid/missing fields, pinned union, hard/conditional expansion, uncertainty evidence, primary override/cancel rejection, delivery ACK, trace, snapshot identity và nội dung nguồn embedded.
- `--semantic-test`: PASS; gồm source delivery, issue closure/fallback, SQLite recovery/transaction và canonical binding.
- `--provider-test`: PASS; transport/provider isolation, identity, cancellation, structured output và fail-closed.
- `--broker-test`: PASS.
- `--test`, `--test-en`: PASS; gồm UI/review, controlled canon khi toggle OFF và controlled apply xuất JSON trong cùng lượt broker.
- `git diff --check`: PASS.

Qualification fixtures incidental mention/material applicability/mixed-domain/uncertain/negative-exclusion dùng output giả lập để kiểm contract. Chưa chạy qualification classifier live; không coi fixture PASS là live semantic accuracy. Chưa xác minh UI ON với từng dịch vụ/model thật. Thiếu thông tin hội thoại được biểu diễn bằng uncertain; M2 chưa thêm relevant-history selection.

## Dependency chuyển tiếp và Git

CI 3.5, Router 6.0 và Pipeline vẫn còn trong runtime/source delivery. Router metadata không còn sở hữu activation Anti-Drift của Host. `fth_route_plan` còn phục vụ module/source/issue planning; full re-entry/source planner cutover và retirement thuộc M3.

Người dùng đã cho phép commit toàn bộ thay đổi local đã kiểm chứng, bao gồm phần provider/UI có sẵn và M2. Báo cáo này được đưa vào cùng commit local với các thay đổi đó. Staged baseline trước commit là rỗng. Không push remote. Giới hạn kiểm chứng live nêu trên vẫn giữ nguyên.
