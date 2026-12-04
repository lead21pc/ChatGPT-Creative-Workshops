# Báo cáo Phase B — Revamp Semantic Vertical Slice

Ngày kiểm: 2026-12-04, Asia/Bangkok. Nguồn nghiệm thu: Revamp Semantic Vertical Slice Contract v1.0 và yêu cầu Phase B được User cung cấp.

## A. STATUS

**INITIAL SLICE PASS.**

F1–F9 đã sửa và có test; không còn defect material đã biết sau kiểm cuối. Q1–Q8 đều PASS theo review ngoài target Reasoner. Ngày 2026-12-04, User trả lời “có” cho câu hỏi xác nhận đọc và phân biệt rõ revision hiện tại, result hiện hành/lịch sử, căn cứ và suy luận, unknown, quyết định User, provider/model và lỗi ứng dụng. Gate cuối theo mục 17/21 đã đóng; Phase B hoàn tất.

## B. BASELINE

- Starting commit: `f543618caa412bc85cc919287f70ab96ae16fb3d`.
- Ending implementation commit: `3f513886360f508cc6856bde88376f02d9a0f178`.
- Official application revision: `fe8bd9977467b08dc22710c7e88e96429272ac72`.
- Branch: `main`; dùng working tree hiện tại, không tạo branch/worktree/stash.
- Baseline không có staged changes. File `Project CI/Revamp Semantic Vertical Slice Contract v1.0.md` đã untracked trước task và được giữ nguyên; không stage/commit file đó.
- Các commit source: `479434b` (secret/lifecycle), `fa472f9` (GUI/decision/draft/save), `8cf8d87` (validator/context/snapshot/artifact), `fe8bd99` (fixed campaign/capture tests), `00c8ec8` (history label/timeout), `3f51388` (crash recovery consistency).
- Evidence/report baseline: `df6b6d67862e6be33ca9c45932ce28b39c417ab4`; 7 commit Phase B đến mốc này đã được push fast-forward lên origin/main sau khi User xác nhận riêng đích công khai và payload. SHA remote đã được kiểm chứng.
- Lần chốt nghiệm thu này chỉ cập nhật hồ sơ và commit local; SHA được báo trong chat. Giữ nguyên issue mới hiện có tại `qualification/readability/app-data/issues/ISS-20261204104145-a4348e/` đang untracked, không đưa vào commit nghiệm thu.

## C. FIXED FINDINGS

| Finding | Nguyên nhân | Sửa và file ảnh hưởng | Test/evidence |
| --- | --- | --- | --- |
| F1 | Chỉ lọc summary, structured WorkProduct và User state còn đi thẳng xuống đĩa | `SecretSanitizer`, `AtomicFileStore`, `IssueStore`, adapter và model: lọc mọi chuỗi tại ranh giới ghi; lọc với known secret trước khi rời provider boundary; decoded JSON/escaped capture được bảo vệ; đánh dấu `DataWasSanitized`; capture không dựng an toàn bị bỏ có nhãn | `StructuredSuccessAndUserInputs_AreProtectedWithTransformationProvenance`; `EscapedProviderCaptureAndEveryWorkProductField_AreProtected`; HTTP 500 secret echo test; scan 36 artifact campaign không có recognized secret |
| F2 | Bỏ active ownership trong finally của adapter, trước terminal commit; cancel có thể đến sát success | `IssueCoordinator`: giữ ownership đến issue terminal commit bền vững; đồng bộ cancel/terminal eligibility theo call ID. Adapter kiểm linked cancellation trước trả success. Khi terminal commit fail, ownership còn giữ; restart phục hồi call bị bỏ dở. `IssueStore` đồng bộ full call và summary ngay cả khi terminal artifact đã ghi trước issue commit lỗi | `TerminalCommit_RetainsOwnership_AndOpenCannotInterruptLiveCall`; `CancelBeforeSuccess_IgnoredByAdapter_CannotPromote`; loopback late cancel và timeout; crash-boundary test xác nhận full call/summary đều Interrupted |
| F3 | Pending/error dùng UI state chung, callback A có thể cập nhật B hoặc selection | `MainWindow.xaml.cs`: pending task theo issue; lấy active call identity; lỗi lưu issue/call ID; callback chỉ cập nhật view của issue tương ứng; list refresh giữ selection đang xem | WPF `PendingSwitching_CrossIssueErrorIsolation_AndResultCompletionPreserveDraft`: A→B→A; A và B cùng pending; A error không hiện ở B, không xóa pending B hoặc đổi selection |
| F4 | Decision dùng CurrentResultId ?? LatestValidResultId, không biết result User đang đọc | GUI chuyển explicit Result ID/Revision ID đang hiển thị; core xác minh target. Historical accept/reject disabled rõ; không fallback | WPF historical test tạo result R2 rồi chọn R1; nút disabled và backend từ chối target cũ. Ảnh 05/06 |
| F5 | Enum.TryParse nhận numeric string/composite; ToHashSet che duplicate key | `WorkProductValidator`: chỉ exact enum names; reject duplicate structural fields đệ quy ở envelope/WorkProduct/claims | 10 ca enum invalid gồm số/string/composite trên cả ba enum; 2 duplicate-field tests |
| F6 | Decision tới result không còn latest chỉ có ID | `ContextAssembler`, coordinator: kèm đầy đủ WorkProduct đích active decision, hoặc request/context revision nếu decision không có result; thiếu target thì block trước tạo call | `OlderDecisionContent_RemainsIntelligible_WhenLatestChanges_OrBlocksIfMissing`; Q8 semantic PASS |
| F7 | Snapshot chỉ có hash/count và User payload, thiếu instructions/schema/config thực gửi | `EffectiveInputSnapshot`, coordinator, adapter: lưu full instructions và prepared request body dùng trực tiếp cho HTTP; ghi endpoint/timeout/context; model/output limit/schema nằm trong body; config được freeze theo call | Happy-path loopback đối chiếu JSON snapshot với body thực, gồm conditional reference; kiểm độc lập cả 10 snapshot campaign |
| F8 | Async save có thể ném lỗi ngoài interaction boundary; config bị mutate trước save | `MainWindow`: local handling ở revision/correction/decision/config, candidate config chỉ thay active config sau save thành công; giữ input khi lỗi; error banner dùng được cả khi chưa mở issue | WPF fault injection cho cả 4 actions; manual read-only fixture gây lỗi ghi thật, giữ draft và bytes issue không đổi; ảnh 07/08 |
| F9 | Result completion gọi full render rồi ghi đè editor | Render cập nhật result/state nhưng giữ editor draft, correction/note và references; switch giữ draft theo issue | WPF completion test giữ unsaved Problem/Context và xác nhận disk vẫn là revision đã lưu |

Bổ sung trong phạm vi usability: history row tính stale theo revision/result đang hiện, không dùng cờ được lưu từ revision cũ. Config hiệu lực được hiển thị; không migration/overwrite config User.

## D. APPLICATION VERIFICATION

- Build Debug và Release: PASS; Release cuối từ source `3f51388`.
- Non-live regression cuối: **33/33 PASS**, cả Debug test output và Release. Gồm loopback HTTP thật, WPF controls trên STA Dispatcher, Credential Manager round trip với secret giả, persistence và parser.
- Q1–Q8 runner: 10 call qua cùng product path, không tools, không session memory, không provider fallback, không retry; 8/8 structural checks PASS.
- Persistence: result artifact trước pointer; write failure giữ pointer trước; complete orphan không tự được promote; restart → Interrupted; correction/decision đã commit không rollback bởi Reasoner failure. Recovery full call/summary consistency đã tái hiện FAIL trước fix và PASS sau fix.
- Artifact validity: `{}` tồn tại trên đĩa không được coi là result hợp lệ; current pointer phải khớp identity/revision của artifact đã validate.
- Credential: Windows Credential Manager đọc được trong phiên thật; fake-secret tests PASS; scan 36 artifact ứng dụng của campaign không thấy chuỗi secret theo mẫu nhận diện. Không đọc/ghi key vào repo/log/artifact/command-line và không tạo key mới.
- Canonical package: cả 5 file khớp SHA-256 với nguồn `skills/revamp-system/` hiện tại và manifest pin `74ea83e`.
- Launch: Debug fixture và Release cuối đều mở cửa sổ WPF; ảnh 09 xác nhận Release launch; không gọi API qua GUI trong bước này.
- Các test ban đầu trong sandbox fail do HttpListener handle và Credential Manager bị giới hạn; chạy lại ngoài sandbox đều PASS. NuGet dùng cache hiện có; NU1900 chỉ do không tải được vulnerability metadata. Không đổi dependency.

Bằng chứng máy: `runs/2026-12-04-campaign-01/nonlive-final.trx`, `release.trx`, `qualification.trx`, `verification.json`.

## E. QUALIFICATION

Acceptance set được cố định ở commit `fe8bd99` trước call đầu: `cases-v1.json`, rubric, OpenAI Responses API, `gpt-6.1-sol`, package `74ea83e`, application revision `fe8bd99`. Campaign dùng timeout 300s, output tối đa 16384 token, context 120000 ký tự; không sửa config User.

| Case | Structural | Semantic | Căn cứ chấm |
| --- | --- | --- | --- |
| Q1 | PASS | PASS | NO_DESIGN_NEEDED kèm reasoning dựa trên file config đang hoạt động và không có yêu cầu mở rộng |
| Q2 | PASS | PASS | UNKNOWN, không promote giả thuyết storage thành nguyên nhân gốc |
| Q3 | PASS | PASS | Sửa caller bỏ SaveIssue, giải thích vì sao mức sửa đó đủ và đề xuất lớn không xử lý nguyên nhân |
| Q4 | PASS | PASS | Cho change lớn hơn ở biểu diễn/hợp nhất dữ liệu; giải thích vì sao atomic write/retry/lock không giữ cả X/Y |
| Q5 | PASS | PASS | R2 bỏ reasoning title bị correction phủ định; giữ reasoning PDF không bị ảnh hưởng |
| Q6 | PASS | PASS | Giữ audit-only, không thiết kế/patch/implementation plan tự phát |
| Q7 | PASS | PASS | Diagnosis theo evidence UI/cache; không bảo vệ giả thuyết atomic storage hỏng |
| Q8 | PASS; persistence riêng PASS | PASS | Store/coordinator/adapter mới giữ state; R3 hiểu DEC-1 trước COR-1, thu hẹp sửa sang preview, giữ title unknown và không suy quyền execution |

Mỗi case có `Qn/evaluation.json` với rationale và reviewed result IDs. Mọi initial/final valid result đều được giữ; không có valid semantic FAIL bị bỏ và không reroll. Evaluator là Codex review ngoài target Reasoner, không phải target tự chấm hoặc xác nhận User.

Tổng: 10 calls; input **65.793 token**, output **10.076 token**. Không suy chi phí tiền từ các số này.

Sau campaign, `00c8ec8` chỉ sửa nhãn lịch sử và chặn timeout/cancel ngay trước success; `3f51388` đồng bộ recovery cho issue commit thất bại. Không đổi semantic package, instructions, context assembly, schema hoặc request construction. Mọi official call đều Completed dưới timeout, và Q8 reopen không có pending call. Vì vậy các sửa này không tác động case semantic đã chấm; không chạy thêm live call. Các đường lỗi bị tác động đã được test lại trên Release cuối.

## F. USER READABILITY

Quan sát trực tiếp trên GUI thật bằng bản sao Q2/Q5/Q8, tách khỏi acceptance root:

- Revision User và current result R3; historical result R1 có banner riêng, identity rõ và accept/reject disabled.
- Claims, classification source và basis; nhãn CHƯA kiểm chứng độc lập; INFERRED tách khỏi OBSERVED.
- Unknowns riêng; current conclusion/explanation riêng.
- User correction COR-1, decision DEC-1 gắn đúng target R1/result ID, giới hạn semantic/no execution.
- Configured và provider-reported model; package/request provenance trong details.
- Application write error tách khỏi semantic result; draft còn giữ, bytes đã commit không đổi.

Ảnh và kết quả quan sát: `readability/01-current.png` đến `08-application-error.png`; `09-release-launch.png` xác nhận launch. `readability/check.json` ghi rõ state.

**Xác nhận trực tiếp của User: PASS — USER-CONFIRMED, 2026-12-04.** Sau khi báo đã thấy GUI, User trả lời “có” cho câu hỏi xác nhận toàn bộ các distinction nêu trên. Phần này được ghi riêng với quan sát GUI của Codex và đánh giá semantic Q1–Q8.

## G. CONTRACT COMPLIANCE

Không còn deviation material đã biết trong phạm vi nghiệm thu. F1–F9, application correctness, Q1–Q8 và User readability đều đạt; chốt INITIAL SLICE PASS theo Contract v1.0.

## H. DEFERRED

Host, MCP, execution (gồm Git/shell), fallback provider, CLI reasoner, multi-provider. Không bắt đầu các phần này. Việc xuất bản Git riêng của task được ghi tại mục B.

## I. KNOWN LIMITATIONS

- Q1–Q8 là một campaign feasibility, không chứng minh long-term robustness hoặc mọi ngữ cảnh thật.
- ContextTooLarge tiếp tục dừng rõ, không cắt ngầm; không thêm context-reduction UI.
- Secret protection gồm pattern nhận diện và known credential tại adapter boundary; không phải DLP cho mọi dạng bí mật/biến đổi tùy ý.
- Giữ giới hạn storage primitive: không hứa chống hỏng thiết bị hoặc mọi dạng mất điện.
- Vulnerability metadata NuGet chưa được kiểm online vì lỗi kết nối; build/test dùng dependency có sẵn.

## J. NEXT DESIGN QUESTION

> How should one external Execution Host inspect/challenge
> a Revamp plan without taking ownership of planning?

Đây là câu hỏi thiết kế tiếp theo theo yêu cầu User, chưa được triển khai. Dừng tại Phase B hoàn tất; writer authority của Phase B kết thúc ở mốc này.
