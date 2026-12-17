# M3 — Executable Control Plane Cutover + Retirement

## Kết quả và phạm vi

Cutover FTH Host trên nền `420cd7c6c2bcede77a0b6c67b2adf97e8f92cbdc`, working tree ban đầu sạch. Một đường production: operation admission → Anti-Drift classifier khi gate ON → bounded source planner → Host resource admission/expansion → prepared package → package terminal ACK → submit → Complete. Không redesign provider layer, không ontology/policy engine tổng quát, không push remote.

Không còn runtime full-file dependency vào CI 3.5, Router 6.0 hoặc Authoring Pipeline v1.1. Chúng bị từ chối ở resource admission, kể cả alias path/case hoặc bản cùng tên ở thư mục khác. Không xóa tài liệu gốc trong corpus/Git. Các harness M0/ablation và báo cáo milestone cũ là tư liệu thí nghiệm/lịch sử, không được import vào executable FTH Host.

## Di chuyển từ CI

- `OperationState` sở hữu operation, scope, yêu cầu gate, quyền history/canon và admission; operation không đổi qua prose primary.
- Các operation controlled buộc ON. Seed/primitive tự đủ có thể OFF; nếu planner phát hiện chúng cần current lore trong khi gate OFF thì chặn chuyển tiếp, không thực thi bằng mode thiếu classifier.
- Source/loading gates, revision và outcome chuyển vào `SemanticRuntime`; đọc/ACK không còn do primary tự chọn/enforce.
- `ModelPolicy.md` ngắn giữ tiếng Việt, scope FTH khác AetherFire, UNKNOWN/DEFERRED/CONFLICTED, own wording không phải evidence, question không phải approval, proposal không phải implementation, source/header không tự cấp authority, history không là current fallback, actor knowledge/authority/causal distinctions.
- Quyền nhận canon đến từ thao tác người dùng trong Host; quyền ghi là user approval tại bước cuối sau preview. `Review.AcceptCanon/AcceptEdit` mặc định từ chối nếu không có grant tường minh. Cơ chế kiểm target/basis/slice/Git/stale source được giữ.

## Di chuyển từ Router

- `AntiDriftCatalog.json` version 3 là owner duy nhất cho control metadata production: ID, trigger/exclusion, 6 conditions, hard/conditional dependencies, payload binding và SHA-256.
- Classifier vẫn là call riêng không có tool/workspace access; tri-state và pin union dùng cùng validator/fixed point M2.
- `SourcePlanner` là call riêng, stateless, không quyết Anti-Drift và không có quyền write/canon. Input là request, operation, bounded conversation reference, module projection và issue discovery. Output chỉ module/source needs, current need, issue coverage/scopes, history need và decisive gaps; schema và allowlist được Host kiểm.
- Module dependencies lấy từ module headers. Node dependency metadata tách riêng; khi chưa chứng minh node closure, đọc FULL_FILE các owner liên quan, không chuyển node edge thành hard module edge. Issue closure tiếp tục dùng parser `GROUP_CLOSURE_V1`. Không có graph database hay ontology engine.
- Source policy chỉ admission module đã biết, 00/92 khi cần current state, 91 khi được planner yêu cầu, 90/93 trong scope history được user cho phép và active semantic payloads. Không search root khác/Source_Archive hoặc fallback lịch sử.
- Nhu cầu current source do planner quyết; chỉ verified current-lore operation bắt buộc có current package. Formal audit/authoring input tự đủ không bị ép mở lore chỉ vì tên operation. Khi cần 92 trong formal audit/apply/canon thì dùng FULL_FILE.
- Discovery generation của 92 được ghim qua planning/preparation/submit. Source hoặc catalog drift làm chặn phần phụ thuộc.

## Di chuyển từ Pipeline

Operation enum có seed extraction, primitive decomposition, candidate comparison, localization, implementation proposal và simulation, bên cạnh discussion/verified lookup/audit/apply/canon. UI chọn operation tường minh; không dùng keyword scan để cấp gate hoặc quyền ghi.

`AuthoringPolicy.md` giữ semantic transformation: seed là functional/causal core; giữ intent và quan hệ quyết định; decomposition không điền slot; so sánh không tự yêu cầu repair; localization là bounded proposal. Dùng input/seed/primitive đã đủ trực tiếp, không ép chuỗi seed→primitive→comparison.

Controlled apply tạo JSON target/basis/replacement trong chính lượt có package ACK; preview và user approval vẫn là điều kiện riêng trước ghi. Không tự chấp nhận canon và không lấy quyền từ model output.

## Primary và package protocol

Primary chỉ được gọi:

- `fth_package_ack(package_id, revision, terminal_token)`;
- `fth_information_need(need)`;
- `fth_submit_answer(revision, answer)`.

`fth_route_plan`, public source reading/next/ACK và public issue selection đã retire khỏi ToolSpecs. Không có đường cũ được primary gọi song song. Các primitive delivery/parser còn dùng bên trong Host và fixture, không là public routing path.

Host đọc nguồn tới EOF, chuẩn bị đủ ordered chunks, hash và terminal receipts; package có policy payloads, operation/scope/authorization, bounded conversation reference được gắn nhãn không phải canon evidence, active controls và truth/evidence roles. History và semantic policy có vai trò riêng, không trở thành current canon.

Text được gắn vào prompt chưa đủ proof. Primary phải trả đúng terminal package token/id/revision; chỉ lúc đó Host ACK từng delivery đã chuẩn bị đầy đủ. Sai nonce/revision, thiếu chunk, source/hash/freshness thay đổi hoặc thiếu issue closure đều không đủ eligibility. Duplicate ACK hợp lệ không làm mất state; old revision receipt bị từ chối.

InformationNeed hủy submit eligibility của revision hiện tại. Sau khi primary turn kết thúc, Host gọi lại planner/classifier, tạo revision mới, load/ACK package mới rồi resume. Tối đa 3 revision; hết hạn hoặc gap quyết định dẫn BLOCKED. Prose tạm và text delta chưa nghiệm thu không phát ra ngoài; chỉ answer đã Complete mới được chuyển cho caller.

## Stage, outcome và snapshot

Stage gồm ADMISSION/CLASSIFYING/PLANNING/LOADING/PACKAGE_PENDING/EXECUTING/REENTRY/SUBMITTED/COMPLETE/BLOCKED/INTERRUPTED. Outcome COMPLETE là eligibility thực thi, không phải chứng nhận semantic correctness. Nó chỉ được cấp sau tất cả requirement/ACK/revision/freshness; required failure không thể thành COMPLETE. PARTIAL biểu diễn revision đang thiếu thông tin/re-entry, không cấp quyền phát kết luận phụ thuộc. BLOCKED và INTERRUPTED có receipt/lỗi Host thật, kể cả admission denial; không dùng nhầm snapshot thành công của lượt trước.

Snapshot M2 giữ nguyên cơ chế JSON bất biến + evidence hash, bổ sung operation/authorization/stage/outcome, source planner result/generation, typed graph/module-domain navigation projections (không cấp canon authority), actual model instructions và exact prepared package. Package được lưu GZip/base64 để tái dựng chính xác sau khi file thay đổi mà không nhân bản plaintext quá giới hạn checker; nguồn/chunks/ACK vẫn ở dạng đọc được. Đây là field evidence mới trong JSON hiện có, không đổi schema SQLite hoặc thêm dependency. Có giới hạn giải nén 8 MB và package 2 triệu ký tự; quá giới hạn thì chặn, không cắt dữ liệu.

Verifier M2.5 dùng cùng expansion/requirements code, kiểm thêm stage/source plan, exact package hash/scope, terminal ACK và revision. Execution, semantic review và meta-audit vẫn hiển thị riêng. Checker input lớn vượt giới hạn M2.5 vẫn INCONCLUSIVE, không tự tăng cap hay suy thành PASS.

## Semantic payload migration

8 payload trong `SemanticPayloads/*.md` giữ nguyên phần lớn nội dung semantic của body hiện hành: invariants, distinctions, non-implications, exceptions, evidence expectations, reasoning/scope/stopping constraints. Không biến thành keyword list.

`Fixtures/SemanticMigration.json` lưu baseline body cũ, hash và disposition của từng dòng: retained, semantic reword hoặc backend protocol. Fixture tái dựng chính xác payload mới từ mapping, kiểm từng retained line, payload SHA-256, đối chiếu owning body cũ nếu còn trên máy, và kiểm không còn CI/Router/FULL_FILE/PROMPT-stage directives trong payload runtime. Các phần activation, dependency/loading/stage instructions bị loại hoặc thay bằng semantic wording không kế thừa Router. `.gitattributes` giữ LF để payload hash không đổi do checkout CRLF.

Đây là fixture coverage và provenance nội dung, không phải chứng minh model semantic-equivalence bằng API live. Bản body cũ chỉ là dữ liệu fixture, không phải runtime input của primary.

## Tệp chính

- Engine/policy: `Semantic.cs`, `SemanticRuntime.cs`, `SourcePlanner.cs`, `RoutingCatalog.cs`, `RoutingControl.cs`, `AntiDrift.cs`, `AntiDriftCatalog.json`, `SourceBroker.cs`, `Verification.cs`.
- Payload/resources: `ModelPolicy.md`, `AuthoringPolicy.md`, 8 file `SemanticPayloads/*.md`, `Fixtures/SemanticMigration.json`, `FthHost.csproj`, `.gitattributes`.
- UI/authorization: `Chat.cs`, `Host.xaml`, `Host.xaml.cs`, `Lore.cs`, `ReviewPanel.cs`.
- Fixture migration: M2/M2.5/broker/product/issue/UI/provider fixtures; mới `M3Checks.cs`, `CodexTransportChecks.cs`, `CutoverHttpChecks.cs`.

## Kiểm chứng

Build: `dotnet build .FthHost/FthHost.csproj --no-restore -v minimal` — PASS, 0 warning/error.

| Suite | Kết quả / nội dung |
| --- | --- |
| `--m3-test` | PASS: workspace không có cả 3 retired files/AGENTS/body cũ vẫn controlled COMPLETE; forced gate; package/source protocol; re-entry/revision; không phát prose tạm; bounded re-entry; source gap; interruption/admission evidence; history ACL; user canon/write grant; payload mismatch; typed node/module fallback; stale planning; semantic migration coverage. |
| `--m2-test` | PASS: classifier schema/tri-state/pin/dependencies/trace/snapshot, chuyển runtime assertions sang Host package protocol. |
| `--m25-test` | PASS: mechanical negative/healthy cases, checker error/schema/ref/identity, STALE, meta depth=1, semantic healthy/negative contracts. |
| `--semantic-test` | PASS: 91 real >128 KB, chunk cursor fault/retry, EOF, BOM/Unicode, stale/mutation, generation, SQLite WAL/recovery/rollback, module graph admission, issue full/scoped, Codex transport. |
| `--provider-test` | PASS: M1 adapter fixtures cho OpenAI/Anthropic/compatible/Codex, identity/capability/cancellation/compaction/history/redaction. Tool names trung tính `fth_fixture_*` chỉ ở harness; không giữ self-route production để làm test cũ xanh. |
| `--broker-test` | PASS: confinement, archive/junction exclusion, full file, UTF-8/size, binding và retirement independence. |
| `--test`, `--test-en` | PASS: UI/review/FTHkey/provider switching, apply/canon, language, checker và meta behavior. |

Có thêm mock HTTP đi qua adapter OpenAI thật → classifier → planner → M3 package ACK/submit → M2.5 checker, trong workspace thiếu retired files: PASS. Đây không phải API live.

Các assertion cũ yêu cầu successful primary self-route, CI loading hoặc cross-turn model-owned ACK reuse được thay bằng rejection/package-stage/Host re-entry tương ứng. Các primitive EOF/chunk/terminal/ACK/hash/freshness/scoped separation, pending-vs-Complete, cancellation/native-tool isolation và SQLite được giữ/port; không tắt suite để che lỗi cutover.

`git diff --check`: PASS. Không đổi provider implementations hoặc package dependencies. Không push remote.

## Trạng thái retirement và giới hạn còn lại

- CI 3.5 runtime full-file dependency: RETIRED.
- Router 6.0 runtime full-file dependency/metadata authority: RETIRED.
- Authoring Pipeline v1.1 runtime full-file dependency: RETIRED.
- Primary đọc old control file do Host nạp: KHÔNG; source body có thể còn nhắc tên tài liệu cũ như dữ liệu, không cấp authority/protocol.
- Cutover test với old files không thể đọc: PASS.
- Blocker về old runtime dependency: không còn trong executable FTH Host đã kiểm thử.
- API/provider live acceptance, độ chính xác source planner/classifier và đánh giá semantic-equivalence trên model thật: CHƯA KIỂM CHỨNG. Không dùng fixture xanh để khẳng định các điểm này.
- Node-level closure chưa được chứng minh dùng FULL_FILE owner fallback; không giả danh node proof. PARTIAL không phát kết luận phụ thuộc khi chờ re-entry.

M3 dừng ở cutover local đã kiểm chứng và commit local. Không publish remote.
