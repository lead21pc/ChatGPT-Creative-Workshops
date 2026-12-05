# Revamp Next M3B — Current Handoff

HANDOFF_ID: REVAMP_NEXT_M3B_HOST_PRODUCT_INTEGRATION
FILENAME: REVAMP_NEXT_M3B_HOST_PRODUCT_INTEGRATION_CURRENT.md
STATUS: ACTIVE
SCOPE: M3B trong Revamp Next: packet/quyền/phản hồi Host, persistence, GUI và qualification cục bộ; truyền tệp Markdown thủ công.
UPDATED: 2026-12-05, Asia/Bangkok

## 1. Established current state

IMPLEMENTED: M3B MINIMAL đã được commit/push tại `7044c21e555020487e8b8f92d8a6d92b71c4158a`. Correction ba trạng thái MaterialDrift hiện chưa stage/commit. Kết luận correction: **M3B LOCAL CORRECTION PASS — REAL HOST UNKNOWN PATH QUALIFIED**. Ranh giới sản phẩm đã được kiểm cục bộ và qua Host thật cho nhánh BLOCKED/UNKNOWN; chưa chứng minh nhánh thực thi thành công hoặc robustness tổng quát.

Git baseline correction đã trực tiếp kiểm: repository `C:/Users/Sheeplark/Desktop/CI Versioning Audit & Changelog`, nhánh `main`, HEAD `7044c21e555020487e8b8f92d8a6d92b71c4158a`. Trạng thái đầu có bốn tệp staged; không có unstaged/untracked. Correction thay đổi bảy tệp tracked, gồm CURRENT này, để unstaged. Không stage/unstage/commit/push/deploy trong correction; quyền push của lượt trước không áp dụng cho yêu cầu correction local-only hiện tại.

Bốn tệp staged có sẵn, được giữ riêng:
- `Project CI/Revamp Next — Thiết kế giao diện màn lớn v1.0.md`
- `Project CI/Revamp Next/qualification/readability/app-data/issues/ISS-20261204104145-a4348e/issue.json`
- `Project CI/Revamp Semantic Vertical Slice Contract v1.0.md`
- `Project CI/Revamp–Execution Host Boundary Contract v1.0.md`

Hash của toàn bộ staged binary diff ở đầu và lần kiểm sau implementation cùng là `a06ec3ee3bd3e2da534b080d3b60366a52e374ce`. Đây là chứng cứ bảo toàn index, không phải commit M3B.

Model cuối:
- `HostPacketRecord`: PacketId/PacketType; IssueId; PreparedRevisionId, SourceRevisionId, SourceResultId, SourceStateDigest; CreatedAtUtc; Target/Scope/Baseline; Plan đầy đủ; BasisAndUnknowns; AcceptanceCriteria/VerificationRequirements/Constraints/ReturnRequirements; AuditResponseId/ChallengeDisposition; AllowedOperations/ForbiddenOperations; SourceEditPermission/TestPermission/StagePermission/CommitPermission/PushPermission/DeployPermission; AuthoritySource/AuthorizedAtUtc; Digest/DataWasSanitized.
- `HostResponseRecord`: ResponseId/PacketId/PacketDigest/IssueId; ResponseType; HostLabel/Status; StartingBaseline/EndingState; MaterialDrift/Deviation; ImportedAtUtc/HostReportedAtUtc; Markdown đầy đủ sau lọc và DataWasSanitized.
- `Issue.HostPackets` và `Issue.HostResponses`: danh sách mặc định rỗng, cùng JSON Issue và đường ghi nguyên tử hiện có. Không có database/artifact store mới.

Correction hiện hành: `HostResponseRecord.MaterialDrift` là `HostMaterialDriftState` gồm UNKNOWN (mặc định), FALSE và TRUE. Parser nhận ba từ false/true/unknown, không phân biệt hoa/thường, không đổi nghĩa các giá trị khác; JSON mới ghi chuỗi lowercase. Converter chỉ cho trường này đọc được boolean false/true cũ. UNKNOWN khác FALSE và chặn execution bằng `BASELINE_UNVERIFIED`; TRUE vẫn là `DRIFT_REPORTED`. Các chốt dùng lại audit/cấp quyền/xuất packet và GUI đều giữ phân biệt này. Các tổ hợp BLOCKED với FALSE/TRUE/UNKNOWN đều nhập được; không thêm bảng quy tắc status tổng quát.

Digest bao phủ cả mẫu phản hồi. Vì vậy thêm đúng một cờ trình bày `HostPacketRecord.UsesThreeStateDriftTemplate`, mặc định false cho packet cũ để giữ nguyên render/digest; packet mới chuẩn bị có cờ true, mẫu liệt kê false | true | unknown và giải thích ngắn. Cờ không hạn chế việc nhập UNKNOWN cho packet cũ. Không có migration hoặc framework versioning. Đã kiểm đọc/import một Issue và digest thật từ trước correction, cùng test JSON boolean false/true và unknown qua reload.

Quyền nằm trong snapshot Implementation Packet. Bản nháp, preview, lưu nháp và semantic acceptance không tạo quyền. GUI có bước xem lại rồi xác nhận riêng; hành động này ghi `User confirmed locally`, thời điểm và snapshot chính xác dưới PacketId mới. Các quyền sửa nguồn/test/stage/commit/push/deploy được biểu đạt riêng bằng phạm vi văn bản; mặc định không cấp. `UserDecision` và `SEMANTIC_ONLY_NO_EXECUTION_AUTHORITY` giữ nguyên.

Packet Markdown có metadata giới hạn và phần thân dễ đọc. SHA-256 bao phủ toàn bộ Markdown UTF-8 không BOM/newline LF sau lọc, với hai giá trị PacketDigest để trống trong lúc tính; không phải chữ ký/xác thực/quyền. Có test tính lại digest trực tiếp từ Markdown đã xuất. Packet đã lưu và phản hồi đã nhập không được xóa/ghi đè qua IssueStore.

Parser chỉ đọc header `REVAMP_HOST_RESPONSE`, giữ văn xuôi làm evidence. Từ chối metadata thiếu/sai/trùng, PacketId lạ, Issue/digest/loại/status sai, thiếu baseline/ending state cần thiết hoặc execution response tới packet chưa được cấp quyền. Cùng ResponseId/nội dung không nhân bản; cùng ID/nội dung khác bị từ chối; ID khác được giữ đồng thời. Phản hồi lịch sử vẫn được lưu đúng packet, không promotion.

## 2. Active problems

Không còn defect material đã biết sau correction và kiểm cuối trong phạm vi đã thử. Lỗi interoperability UNKNOWN đã được xử lý và nhánh Host thật BLOCKED/UNKNOWN đã đạt. Khoảng chưa kiểm vẫn là nhánh positive execution với target hợp lệ và kiểm trực quan đầy đủ ở 1920×1080.

`REAL HOST PRODUCT PROTOCOL ROUND-TRIP = PASS FOR BLOCKED/UNKNOWN PATH`. Fixture cố ý không có target, không phải bằng chứng Host đã triển khai plan.

## 3. Outstanding / blocked

- Kiểm trực quan riêng ở 1920×1080 và toàn bộ thao tác xác nhận quyền/xuất/nhập bằng file dialog. Các đường WPF và file I/O đã có kiểm tự động nhưng không thay mọi kiểm trực quan.
- Nhánh positive execution với target hợp lệ và vòng sử dụng đầy đủ qua GUI/người dùng chưa được qualification. Nhánh Host protocol BLOCKED/UNKNOWN đã chạy, không giữ nhãn NOT RUN cho toàn bộ Host boundary nữa.
- Không có Git publication authority trong yêu cầu hiện tại. Không stage/commit/push CURRENT này hoặc implementation.

## 4. Under consideration

Không có phương án kiến trúc mới đang được chấp thuận. `M3B POSITIVE REAL HOST EXECUTION ROUND-TRIP MAY BE PROPOSED` nếu cần để đóng milestone; chưa tự bắt đầu.

## 5. Decided but not completed

DECIDED trong yêu cầu implementation: chỉ MINIMAL, Host bên ngoài, transport tệp Markdown, không đổi semantic package/ContextAssembler, không M3C và không Git mutation. Các phần implementation cục bộ này đã hoàn thành; nghiệm thu sử dụng thật còn như mục 3.

CURRENT này được tạo theo yêu cầu riêng của tác vụ. Router không được sửa; chưa có entry kích hoạt CURRENT này. File có mặt không đồng nghĩa tự được nạp hoặc tạo quyền tiếp theo.

## 6. Resolved / closed

LOCAL PRODUCT TESTS:
- Release build cuối: PASS, 0 error; có NU1900 vì không tải được vulnerability metadata NuGet. Không đổi dependency.
- Nhóm correction `HostMaterialDriftTests`: **15/15 PASS**. `HostBoundaryTests`: **24/24 PASS**. `HostGuiTests`: **7/7 PASS**, gồm ba ca hiển thị FALSE/TRUE/UNKNOWN; tổng nhóm Host **46 passed, 0 failed, 0 skipped**.
- Full non-live correction cuối: **115 passed, 0 failed, 0 skipped**, loại trừ `LiveSmoke` và `Qualification` theo filter. Chạy với quyền Windows cần thiết cho HttpListener loopback/Credential Manager secret giả; không chạy live Reasoner/semantic campaign.
- Lần sandbox trước: 87 passed, 8 failed ở setup HttpListener (`The handle is invalid.`) hoặc ghi Credential Manager. Cùng bộ đó chạy native đạt 95/95 trước hai test bổ sung cuối; bộ cuối đạt 97/97. Không sửa test cũ để che chặn môi trường.
- `git diff --check`: PASS trong correction; cần kiểm lại ở lần vào sau nếu working tree đã đổi.

REAL HOST PROTOCOL — bằng chứng và giới hạn:
- Lần lỗi được người dùng báo: Codex CLI 0.173.0, gpt-6.1-sol, read-only, phản hồi BLOCKED/UNKNOWN bị parser boolean từ chối. `revamp-m3b-realhost-20261205-1905/host-response-real.md` đã bị người dùng xóa; không trực tiếp tái đọc tệp đó. `host-response.md` còn lại với false chỉ là fixture tổng hợp, không thay thế phản hồi gốc.
- Trước sửa, một lượt Host thật mới nhận packet từ Core cũ, kiểm đúng đường dẫn không tồn tại rồi trả BLOCKED/false theo mẫu boolean. Lượt đó không tự tái hiện UNKNOWN và không được gọi là tái hiện lỗi gốc.
- Sau correction và test cục bộ đạt, chạy đúng một lượt Codex CLI 0.173.0, model gpt-6.1-sol, `--sandbox read-only`, `approval_policy=never`, `--ignore-user-config --ephemeral`, cwd ngoài repo. Không chỉ định Host phải trả UNKNOWN; chỉ gửi packet thật có mẫu ba giá trị hợp lệ.
- PacketId `HP-b5e0285eb9ac4c85951ce3a19ff64416`; IssueId `ISS-20261205123444-4e1180`; PacketDigest `578D9BEE9C538EC2B0574A0E79A1C442EA09818CAE159595CB18C05F3C3CB7D5`.
- Phản hồi thật: ResponseId `HOST-20261205-HP-b5e0285e-01`, ResponseType EXECUTION_RESULT, Status BLOCKED, MaterialDrift unknown, Deviation false. Lệnh `Get-ChildItem -LiteralPath <target> -Force` thực thi, exit 1, báo đường dẫn không tồn tại. Một lệnh khảo sát ban đầu bị policy chặn nhưng không ngăn được kiểm trực tiếp target sau đó. Trace chỉ có thao tác đọc; target vẫn không tồn tại, không mutation/stage/commit/push/deploy.
- Core hiện tại parse/binding/import PASS; thêm đúng một response vào Issue tạm; relationship BASELINE_UNVERIFIED; export bị chặn; không thêm result/decision, không đóng Issue hoặc tạo acceptance.
- Kiểm A/B độc lập: trích đúng Core tại commit 7044c21 ra vùng tạm, build riêng rồi đưa **chính phản hồi thật mới trên** vào parser cũ. Kết quả `InvalidDataException: MaterialDrift phải là true hoặc false.`. Parser mới nhập được cùng artifact. Đây là tái hiện độc lập cơ chế lỗi real interoperability sau khi có phản hồi mới, không phải tái đọc/tái tạo tệp gốc đã mất và không phải phép tái hiện UNKNOWN trước sửa.
- Harness chỉ dùng adapter semantic fixture để lập state đầu vào; không phải live semantic qualification. Toàn bộ harness/fixture/bản source baseline tạm của correction được xóa sau kiểm; không xóa fixture có sẵn của tác vụ khác. CURRENT giữ identity/kết quả/phạm vi chứng cứ, không nhận quyền từ các hồ sơ này.

Q1–Q10 đều có kiểm cục bộ đạt:
1. Audit export read-only, identity/digest, không quyền.
2. Challenge import giữ evidence đã lọc, không semantic promotion.
3. AcceptConclusion/preview/lưu nháp không cấp quyền; nháp triển khai không được xuất thực thi.
4. Quyền explicit, snapshot chính xác, reload; accepted R1 vẫn dùng được sau revision mới.
5. Material drift giữ evidence và baseline cũ, chặn xuất cả packet cùng nhánh audit; cần audit mới trước cấp tiếp.
6. Nhập thiếu/sai binding/loại/status/baseline/flag/trùng field không đổi dữ liệu trên đĩa.
7. Phản hồi lịch sử, duplicate và nhiều response có hành vi xác định; callback nhập A không chạm B.
8. Host COMPLETED/nội dung PASS không acceptance/closure/verified fact.
9. Artifact khoảng 50 KB không đổi Instructions/UserPayload/context attribution trước chọn. Chuẩn bị context không ghi; chỉ sau User lưu revision mới thì đoạn đã xác nhận đi qua SuppliedContext.
10. Restart và fault injection giữ binding/quyền/dữ liệu trước; không false success.

Regression giữ T3-C1 sharing, stale results, context limit, semantic UserDecision, snapshot và data cũ. Test điều hướng đổi kỳ vọng 14 thành 15 trang vì có trang Host, kèm assertion hiện diện Host.

GUI WPF runtime tự động: mở cửa sổ, đặt 1600×900 và 1920×1080; kiểm preview/nút xác nhận có kích thước, BringIntoView và cuộn tới thao tác quan trọng. CUA trực tiếp đã mở Release trên fixture riêng, chọn Issue/Host, xem packet quyền và phản hồi COMPLETED, xác nhận thanh semantic vẫn chưa có kết luận revision mới. CUA từng hết phiên rồi phục hồi; không coi lỗi công cụ là lỗi sản phẩm. Chưa chốt trực quan toàn bộ luồng ở cả hai kích thước.

## 7. Conflicts / stale state

`CurrentResultId` không phải đích duy nhất: AcceptConclusion tạo revision và xóa con trỏ; coordinator dùng đúng decision/result/revision đã lưu cùng snapshot plan. Result mới dù cùng revision làm packet cần rà soát. Title/status/usage/navigation không tự làm packet lỗi thời.

Phạm vi inspect có thể rộng hơn phạm vi mutation; Core không suy containment bằng so sánh văn bản. Target phải khớp; người dùng/Revamp chịu trách nhiệm xác nhận audit coverage trong ChallengeDisposition và snapshot quyền. Host vẫn kiểm lại phần phụ thuộc trước mutation.

Baseline là dữ liệu đã lưu/khai báo, không chứng minh target hiện tại. Drift TRUE, drift UNKNOWN và deviation do Host khai báo đều chặn nhánh liên quan, nhưng UNKNOWN không được hiển thị như drift đã xác nhận. FALSE giữ behavior cũ, chỉ có nghĩa Host không báo drift trong phạm vi thực sự đã kiểm. App không inspect Git, retarget baseline hoặc thu hồi bản đã xuất ở Host.

Ngữ cảnh: không có Host segment tự động. `ContextAssembler.cs` không đổi; toàn bộ Host data không đi vào provider request mặc định. Người dùng chọn/viết evidence → app chuẩn bị SuppliedContext draft → người dùng lưu revision → Reasoner dùng đường cũ. Context đã lưu tiếp tục được gửi theo quy tắc hiện có đến khi người dùng sửa, không phải lựa chọn một lần.

## 8. Relevant source anchors

Các đường dẫn sau tương đối với repository root:
- `Project CI/Revamp Next/src/RevampNext.Core/Models.cs`: hai record và danh sách Issue.
- `Project CI/Revamp Next/src/RevampNext.Core/HostPacketFormat.cs`: format, digest, metadata parser và validation.
- `Project CI/Revamp Next/src/RevampNext.Core/IssueCoordinator.Host.cs`: prepare/save/authorize/import/export/context draft, quan hệ packet với nguồn.
- `Project CI/Revamp Next/src/RevampNext.Core/IssueCoordinator.cs`: chỉ đổi thành partial, giữ semantic loop.
- `Project CI/Revamp Next/src/RevampNext.Core/IssueStore.cs`: lọc/validate và bảo vệ append-only.
- `Project CI/Revamp Next/src/RevampNext.App/MainWindow.Host.cs`: form, xác nhận ghim Issue/snapshot, file dialogs, state và draft theo Issue.
- `Project CI/Revamp Next/src/RevampNext.App/MainWindow.xaml`, `MainWindow.xaml.cs`: trang/rail/hook Host.
- `Project CI/Revamp Next/tests/RevampNext.Tests/HostBoundaryTests.cs`, `HostGuiTests.cs`, `GuiHardeningTests.cs`.
- Evidence cục bộ bị Git ignore: `Project CI/Revamp Next/tests/RevampNext.Tests/TestResults/m3b-drift-focused-01.trx`, `m3b-drift-host-01.trx`, `m3b-drift-nonlive-01.trx`; các log M3B trước correction vẫn giữ nguyên.
- Baseline semantic/package/contract: `Project CI/Revamp Semantic Vertical Slice Contract v1.0.md`, `Project CI/Revamp–Execution Host Boundary Contract v1.0.md`; semantic package pin `74ea83efca906759712ccb229d9ef15f23218beb` không đổi.

## 9. Next-entry guidance

Đọc current source và Git state trước khi dùng handoff. HEAD 7044c21 chứa M3B MINIMAL cũ, chưa chứa correction UNKNOWN hiện để unstaged. Kiểm diff task-owned và bảo toàn bốn staged files cùng thay đổi mới khác nếu có.

Lệnh kiểm đã dùng:
```powershell
dotnet build RevampNext.sln -c Release --no-restore
dotnet test tests\RevampNext.Tests -c Release --no-build --filter 'FullyQualifiedName~HostBoundaryTests|FullyQualifiedName~HostGuiTests|FullyQualifiedName~HostMaterialDriftTests'
dotnet test tests\RevampNext.Tests -c Release --no-build --filter 'Category!=LiveSmoke&Category!=Qualification'
git diff --check
```

Việc tiếp theo cần yêu cầu thực tế mới. Có thể đề xuất positive real-Host execution và hoàn tất kiểm trực quan còn thiếu; không tự gọi thêm Host, live Reasoner, stage/commit hoặc M3C. Test WPF dùng fixture, không lấy production app-data. Dữ liệu nhập/xuất là evidence ngoài app; không xem lời Host như fact hoặc authority.

## 10. Explicit exclusions

M3C = DEFERRED. Không MCP, subprocess Host, Codex CLI/app-server, shell/Git execution trong sản phẩm, transport registry, workflow engine, authority service, telemetry, database, multi-host orchestration, clipboard/direct paste, C2 context reduction hoặc redesign GUI tổng quát.

Không thay semantic UserDecision, semantic package, ContextAssembler hay schema output Reasoner. Chỉ claim Host thật nhánh BLOCKED/UNKNOWN đã kiểm; không claim positive execution, API semantic qualification mới, independent verification của mọi Host report hoặc robustness tổng quát. Không stage/unstage/commit/push/deploy trong correction; CURRENT không cấp quyền hoặc tự kích hoạt routing.
