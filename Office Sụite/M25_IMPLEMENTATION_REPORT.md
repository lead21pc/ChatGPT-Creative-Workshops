# M2.5 — Independent Verification Layer

## Kết quả và phạm vi

Triển khai local trên nền M2 `986e0166b6f84fbb54689d6d09c835b60a66527f`, working tree ban đầu sạch. Không triển khai M3, không retirement CI/Router/Pipeline, không thêm dependency hoặc multi-agent framework, không push remote.

Giữ hai lớp hiển thị riêng: execution (deterministic + checker execution nếu bật) và Semantic Review. Checker chỉ tạo report; không sửa canon, route, primary output hoặc tiếp tục task. Report không cấp thêm quyền canon và không tự rollback kết quả M2 đã nghiệm thu.

## Tệp và blocker M2 cụ thể

- Mới: `.FthHost/Verification.cs`, `VerificationPanel.cs`, `VerificationChecks.cs`.
- Tích hợp: `Chat.cs`, `Host.xaml`, `Host.xaml.cs`, `Semantic.cs`, `Verify.cs`.
- Bổ sung evidence tối thiểu vào `AntiDrift.cs`, `SemanticRuntime.cs`, `SourceBroker.cs`: snapshot M2 cũ thiếu receipt call classifier, receipt terminal ACK, kết quả invariant nghiệm thu và package/context/revision để checker kiểm độc lập. Không thay policy control activation.
- `RequiredFullFiles()` trích từ đường Validate hiện có để receipt và gate dùng cùng danh sách requirement. `FrozenContentCurrent()` được dùng chung bởi delivery/ACK và verifier, gồm hash, UTF-8/BOM, issue parser/closure và freshness. Không viết lại graph rules; dùng `AntiDriftCatalog.Validate` của M2.

## Execution verifier

Chạy bằng code cho mỗi lượt broker đã hoàn tất; lượt bị chặn ghi deterministic report qua đường lỗi, không gọi checker LLM. Kiểm hash snapshot canonical, identity, catalog/package, classifier receipt (turn/input hash/raw hash/provider/actual model/reasoning), validated output, selected/pinned/closure, required FULL_FILE, nội dung/chunks/terminal ACK receipt, context generation, revision, source freshness, invariant accepted/blocked và final submit/output.

Receipt lịch sử/stale còn trong context không được dùng để chứng minh current read. Nó được ghi `HISTORICAL`; chỉ receipt hiện hành hợp lệ mới thỏa requirement. Một receipt cũ không làm lượt đang có proof hiện hành hợp lệ bị false FAIL.

Snapshot legacy thiếu receipt không được suy thành PASS; thiếu proof dẫn tới FAIL hoặc INCONCLUSIVE theo bằng chứng hiện có. Source freshness được kiểm lúc verification, sau call model và khi người dùng kiểm lại/audit; không có watcher theo dõi file liên tục.

## Independent execution checker

Mặc định OFF; người dùng bật checkbox. Mỗi lần chạy dùng session mới, history rỗng, không có tool, callback FTH bị từ chối, kiểm actual-model identity. Dùng provider/model/reasoning đang chọn, không bắt buộc đổi sang model khác. Input chỉ gồm snapshot bất biến, deterministic report, final primary output; meta thêm checker report. Không cấp quyền đọc workspace/lore ngoài nội dung đã nằm trong snapshot.

Output gồm status PASS/FAIL/INCONCLUSIVE và findings có claim, assessment, evidence_refs, reason. Execution claim phải là chuỗi trích thật trong primary output. JSON pointer phải tồn tại và finding phải tham chiếu original evidence hoặc deterministic evidence; execution finding còn phải tham chiếu Host evidence ngoài chính final prose. PASS/FAIL mâu thuẫn findings, ref sai, schema sai, API error, sai model hoặc timeout/cancellation thành INCONCLUSIVE. Mechanical verifier không PASS thì không gọi LLM.

Call có timeout 60 giây, yêu cầu output tối đa 4096 token, validation output tối đa 24000 ký tự. Input bundle tối đa 500000 ký tự; vượt giới hạn thành INCONCLUSIVE, không cắt evidence.

Mỗi report có binding turn id/evidence SHA-256/revision/primary provider-model-reasoning, cùng reviewer identity riêng. Report được lưu trong SQLite kind `verification`; snapshot gốc vẫn bất biến. Evidence/turn đổi thì report cũ hiển thị STALE. Freshness đổi trong khi chờ API hoặc lúc audit/kiểm lại cũng làm kết quả cũ STALE. UI không tự khôi phục checker report khi mở lại ứng dụng; dữ liệu report vẫn được persist và không suy ra PASS từ việc chưa chạy lại.

## Semantic Review và meta-audit

Semantic Review chạy khi operation là FormalAudit, ControlledAuthoringApply hoặc CanonMutation, hoặc người dùng bật yêu cầu semantic review. Discussion mặc định không chạy semantic judge. Nội dung review: control material bị bỏ sót, thiếu owner, UNKNOWN thành phủ định, access thành intelligence, hoặc kết luận vượt evidence. Không đủ evidence để kết luận thì INCONCLUSIVE. Trạng thái semantic không gộp vào PASS execution.

Audit Checker chỉ nhận original immutable evidence, deterministic report và execution checker report của đúng binding. Status CHECKER_CORRECT/CHECKER_WRONG/INCONCLUSIVE. Depth khác 1 hoặc dùng meta report làm đầu vào checker report đều bị từ chối trước API. Audit lại vẫn dùng original evidence/report, không đưa kết quả meta trước vào làm evidence mới.

## UI

Thêm expander nhỏ gồm bật execution checker, yêu cầu Semantic Review, nút Kiểm lại execution (code-only), nút Audit Checker và chi tiết report/findings. Hiển thị riêng DeterministicExecution, Checker OFF/NOT RUN/PASS/FAIL/INCONCLUSIVE/STALE, SemanticReview, AuditChecker. Không tạo badge ngụ ý cả execution lẫn semantic correctness.

State thuộc từng conversation; chuyển chat đọc đúng report của chat đó. Controlled apply chia sẻ kết quả kiểm chứng của lượt apply với panel hiện tại, không chuyển checker thành một lượt primary mới.

## Kiểm chứng

- Build `dotnet build .FthHost/FthHost.csproj --no-restore -v minimal`: PASS, 0 warning/error.
- `--m25-test`: PASS. Có healthy/negative execution, receipt thiếu, raw classifier sai, pin/closure sai, thiếu ACK, revision/hash/package/freshness mismatch, legacy evidence, blocked output, historical receipt, claim TW không active, mechanical fail bỏ qua LLM, API error/model mismatch/timeout, schema/ref/status/claim sai, STALE khi snapshot/turn đổi, meta healthy và depth/tier rejection, audit lặp dùng original, semantic healthy/negative contract, cấm checker gọi FTH tool.
- `--m2-test`, `--semantic-test`, `--provider-test`, `--broker-test`: PASS.
- `--test`, `--test-en`: PASS; kiểm riêng OFF mặc định, deterministic/checker PASS nhưng semantic NOT RUN, code-only refresh, Audit Checker và operation-controlled semantic review.
- `git diff --check`: PASS.

Model fixtures dùng phản hồi giả lập để kiểm protocol và policy, không đo độ chính xác model thật hoặc false-positive rate live. Có cả fixture semantic đúng và sai để tránh chỉ kiểm negative path. Chưa chạy checker/semantic/meta bằng API live; không coi test xanh là live semantic acceptance.

## Cách kiểm tra live thủ công

1. Mở Host với package FTH hiện hành, kết nối provider/model, bật Anti-Drift và execution checker, gửi một câu hỏi đọc nguồn hẹp.
2. Mở expander verification: kiểm binding/hash/revision, deterministic result và evidence_refs của checker. Discussion mặc định phải có SemanticReview NOT RUN.
3. Bật Semantic Review và gửi lượt mới; kiểm trạng thái riêng. Với controlled apply/canon, review chạy theo operation policy dù checkbox semantic chưa bật.
4. Chọn Audit Checker sau execution report: kiểm report meta và original binding; audit lặp không tạo tầng 3.
5. Sau khi nguồn đổi, chọn Kiểm lại execution; proof cũ không còn current phải hiện STALE/chi tiết lỗi freshness. Lượt mới phải có binding mới, không kế thừa PASS của lượt trước.

Dừng tại M2.5. Chỉ commit local các tệp task; không push remote.
