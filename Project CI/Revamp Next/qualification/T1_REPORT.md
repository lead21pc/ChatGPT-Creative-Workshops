# T1 — Báo cáo đo lường context

## A. VERDICT

`T1 TOKEN ATTRIBUTION PASS`

Phạm vi kết luận: instrumentation và đo lường bằng fixture cục bộ, adapter thật qua TCP loopback, persistence thật và kiểm thử WPF. Không có xác nhận cached usage từ một call live mới. Regression vẫn có ngoại lệ môi trường được ghi riêng tại J.

## B. STARTING BASELINE

- Repository: `C:\Users\Sheeplark\Desktop\CI Versioning Audit & Changelog`.
- Branch: `main`.
- HEAD: `889eb1fcec47112a63ca8579e74947e2b55c49b0`.
- `82e5e92bc7b6428dfd5b89ad695234548e06d01e` chỉ là baseline GUI lịch sử; không checkout/reset về đó.
- Không có unstaged hoặc untracked lúc bắt đầu. Có sẵn 4 file staged, được giữ nguyên:
  - `Project CI/Revamp Next — Thiết kế giao diện màn lớn v1.0.md`.
  - `Project CI/Revamp Next/qualification/readability/app-data/issues/ISS-20261204104145-a4348e/issue.json`.
  - `Project CI/Revamp Semantic Vertical Slice Contract v1.0.md`.
  - `Project CI/Revamp–Execution Host Boundary Contract v1.0.md`.

## C. IMPLEMENTATION SCOPE

Quyết định đối với đề xuất: `ACCEPT WITH LOCAL CORRECTION`. Làm rõ đơn vị đếm và presence theo ranh giới thực tế; gộp nội dung đích của cả quyết định nhắm result và quyết định nhắm revision vào `decision_target_content`. Không đổi nội dung hoặc cách đóng gói đích.

| File trong Revamp Next | Loại | Lý do và hành vi quan sát được |
| --- | --- | --- |
| `src/RevampNext.Core/ContextAssembler.cs` | Sửa | Đo phần vừa append; giữ nguyên tất cả thao tác dựng prompt cũ. |
| `src/RevampNext.Core/ContextAttribution.cs` | Mới | Recorder chỉ đọc builder; tính UTF-8/SHA-256 và so sánh hai snapshot cùng Issue. |
| `src/RevampNext.Core/Models.cs` | Sửa | Lưu số đo trong snapshot; thêm cached input nullable; non-cached chỉ là giá trị suy ra, không persist như số provider trả. |
| `src/RevampNext.Core/WorkProductValidator.cs` | Sửa | Đọc `usage.input_tokens_details.cached_tokens` khi có; không đổi schema/output validation. |
| `src/RevampNext.App/MainWindow.xaml.cs` | Sửa | Thêm các dòng số đo/usage/so sánh trên Technical hiện có; không thiết kế lại GUI. |
| `tests/RevampNext.Tests/TokenAttributionTests.cs` | Mới | Kiểm thử A–G, golden request trước T1, ranh giới, UTF-8, hash, nhiều đích, legacy, persistence, adapter TCP. |
| `tests/RevampNext.Tests/GuiHardeningTests.cs` | Sửa | Thêm một ca WPF kiểm tra usage, SAME/ADDED và thông báo thiếu số đo của call cũ. |
| `qualification/T1_MEASUREMENTS.json` | Mới | Số đo và so sánh đầy đủ của A–G; không chứa toàn văn prompt. |
| `qualification/T1_REPORT.md` | Mới | Báo cáo này và giới hạn chứng cứ cho T2. |

`PROVIDER INPUT SEMANTICS UNCHANGED`.

## D. SEGMENT MODEL

| Key | Ranh giới nguồn thực sự |
| --- | --- |
| `semantic_core` | CoreText cùng newline mà assembler append. |
| `runtime_envelope` | Dòng trống trước runtime addendum cùng toàn bộ addendum/newline. |
| `conditional_reference:history` | Khối reference history thực sự append, gồm separator/header/path/hash/text/newline. |
| `conditional_reference:architecture` | Khối architecture theo cùng quy tắc. |
| `conditional_reference:verification` | Khối verification theo cùng quy tắc. |
| `conditional_reference:handoff` | Khối handoff theo cùng quy tắc. |
| `issue_metadata` | Tiêu đề context, Issue ID/title/status/revision và package revision/version. |
| `problem_statement` | Header problem, nội dung hoặc `(empty)`, dòng trống. |
| `supplied_context` | Header context, nội dung hoặc `(none supplied)`, dòng trống. |
| `active_corrections` | Header/count, chỉ các correction active hoặc `(none)`, dòng trống. |
| `active_decisions` | Header/count, các dòng metadata quyết định active hoặc `(none)`, dòng trống; loại trừ nội dung đích. |
| `decision_target_content` | Nối các khối đích theo thứ tự gửi: marker + serialized WorkProduct hoặc request/context của revision đích. Không đếm trùng metadata. |
| `previous_semantic_result` | Toàn bộ khối latest relevant result với đúng các field cũ; hoặc header + `(none yet)`. |

Presence chỉ sự hiện diện nội dung nguồn. Phần nguồn vắng vẫn có thể có kích thước dương vì placeholder thực sự được gửi. Reference không gửi có size 0/hash của chuỗi rỗng. Provenance cũ vẫn phân biệt sent và packaged-not-sent. Không bổ sung khẳng định một reference chưa được loader kiểm tra là có sẵn vật lý; reference được yêu cầu nhưng thiếu vẫn gây lỗi trước call như trước.

## E. EXACT MEASUREMENTS

Đơn vị ký tự là UTF-16 code unit của .NET, không phải grapheme. Byte và SHA-256 tính trên UTF-8 không BOM của chuỗi thực sự được dựng, giữ nguyên newline. Các khối đích xen kẽ được nối theo thứ tự để đo, không thay thứ tự provider input.

Bảng dưới là kịch bản G: đã có previous result, correction, decision nhắm result và history được chọn. Đây là kích thước fixture, không phải phân bố điển hình của mọi Issue.

| Segment | Ký tự UTF-16 | Byte UTF-8 | Present | SHA-256 đầy đủ |
| --- | ---: | ---: | --- | --- |
| semantic_core | 29355 | 29375 | True | `ef598ff74d75a25106692b158d96279cbb184fd8461fb54c0c18a45d93caec90` |
| conditional_reference:history | 26187 | 26291 | True | `e4a7f3d38fd4f61f85a73d2160a5fb322931ce4012da3e6f6f8e30d464aed01a` |
| conditional_reference:architecture | 0 | 0 | False | `e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855` |
| conditional_reference:verification | 0 | 0 | False | `e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855` |
| conditional_reference:handoff | 0 | 0 | False | `e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855` |
| runtime_envelope | 1551 | 1551 | True | `c5a7cf22972dac964962b634f5c2c239e1055b76a4c14d1259ffe719c39b3b66` |
| issue_metadata | 249 | 250 | True | `e4f22011d9e171517bf89335f200d9f9796fe022011445674b4f61b5c52343ec` |
| problem_statement | 61 | 76 | True | `646cf87a7d027d7e87244157b7e595d37f9169381b00f34f8b3c17a69751e126` |
| supplied_context | 73 | 82 | True | `c5c05f4233fa85dc4fd00efbd86b87964e17f386a6122b969b0b8a83aa52a42c` |
| active_corrections | 127 | 138 | True | `15a23ded3ada1461d7befb5e25b967fb63545835d09ea309fc5502bfba13754f` |
| decision_target_content | 761 | 761 | True | `9d6d25e062a96fd2acd4f29583043bd94c977826129ea92bd28c25a444c711ca` |
| active_decisions | 182 | 185 | True | `8cc6ed0781816b5c5151eef3eeebf84e1b4fc6e81586e4d74001bbd65c442036` |
| previous_semantic_result | 511 | 549 | True | `6ab189674648d4d5b62b495a69c9ee4e8402a31edfd4c8e11fdf1ce93bd5095d` |

Tổng G: **59.057 ký tự / 59.258 byte**. Core trong manifest là 29.373 byte; đoạn thực sự gửi là 29.375 byte vì assembler vốn append CRLF. Hash đoạn gửi vì thế khác hash tài nguyên nguyên bản. Không có tokenizer/dependency/network service mới; không có số token từng segment.

`T1_MEASUREMENTS.json` lưu đầy đủ 13 segment của mỗi kịch bản và cả hai phía của từng so sánh.

| Kịch bản | Trạng thái fixture | Tổng ký tự | Tổng byte |
| --- | --- | ---: | ---: |
| A | Call đầu, chưa result/correction/decision | 31.402 | 31.439 |
| B | Lặp lại đúng input A | 31.402 | 31.439 |
| C | Sửa problem/context và revision | 31.419 | 31.464 |
| D | Có previous result | 31.882 | 31.965 |
| E | Thêm active correction | 31.967 | 32.061 |
| F | Thêm active decision nhắm result | 32.870 | 32.967 |
| G | Chọn thêm history | 59.057 | 59.258 |

## F. PROVIDER USAGE MODEL

| Giá trị | Nguồn | Fixture TCP |
| --- | --- | ---: |
| InputTokens | `usage.input_tokens` | 100 |
| CachedInputTokens | `usage.input_tokens_details.cached_tokens` | 80 |
| NonCachedInputTokens | **Suy ra** input − cached; null nếu thiếu một giá trị | 20 |
| OutputTokens | `usage.output_tokens` | 20 |
| TotalTokens | `usage.total_tokens` | 120 |

Các số trên là giá trị fixture trả về, không phải mức tiêu thụ của một call provider live. Parser, adapter và persistence đã được kiểm chứng riêng và nối tiếp theo đường sản phẩm. Kiểm thử bao phủ cached = 0, thiếu field, object rỗng và null; record usage cũ giữ cached/non-cached là null, không suy thành 0.

Dữ liệu local đã có: `qualification/runs/2026-12-04-campaign-01/Q1/app-data/issues/ISS-20261204083807-674e65/results/RES-20261204083824-f5b81d.json` lưu input=5972, output=635, total=6607; cached chưa được lưu. Q2 đầu lưu input=5950, output=762, total=6712. Các response summary trong campaign đã kiểm tra không cung cấp usage object có thể parse lại; không backfill hay di trú record cũ, không suy cached usage từ dashboard.

Số đo segment được chụp trước persistence/sanitization; bản text được lưu có thể đã lọc bí mật. Technical ghi rõ mốc đo này. Số đo là dữ liệu cục bộ gắn với call và revision, không được serialize vào request provider.

## G. CACHE-WRITE LIMITATION

**NO / NOT EXPOSED** trong contract và payload đã kiểm chứng: ứng dụng không xác định được “cache write tokens” từ các field đang đọc. Không thêm `CacheWriteTokens`; không đổi tên non-cached thành cache write. Không có response live mới để mở rộng kết luận.

## H. CALL-TO-CALL ATTRIBUTION

Ví dụ D → E của cùng Issue fixture:

| Segment | D: byte / hash | E: byte / hash | Trạng thái |
| --- | --- | --- | --- |
| semantic_core | 29375 / `ef598ff74d75a25106692b158d96279cbb184fd8461fb54c0c18a45d93caec90` | 29375 / cùng hash | SAME |
| active_corrections | 42 / `e5473009743e61b1b9b66ef0e6436af8a23bd2096511c1c86d99e4dead68adfa` | 138 / `15a23ded3ada1461d7befb5e25b967fb63545835d09ea309fc5502bfba13754f` | ADDED |
| previous_semantic_result | 549 / `6ab189674648d4d5b62b495a69c9ee4e8402a31edfd4c8e11fdf1ce93bd5095d` | 549 / cùng hash | SAME |

A → B: toàn bộ 13 segment SAME. B → C: metadata, problem và supplied context CHANGED. C → D: previous result ADDED. E → F: decision metadata và target ADDED. F → G: history ADDED. Kiểm thử đảo D → C xác nhận REMOVED.

Kiểm thử coordinator thực tạo hai call cùng Issue, lưu xuống JSON, đọc lại và xác nhận core SAME / previous result ADDED; kiểm thử Technical so sánh các call đã lưu. Snapshot cũ thiếu số đo trả kết quả so sánh không khả dụng, không giả thành ADDED. So sánh khác Issue bị từ chối.

## I. GROWTH FINDINGS

- **OBSERVED:** core lớn và ổn định trong A–G; runtime envelope ổn định; history chỉ đóng góp 26.291 byte khi được chọn.
- **OBSERVED:** trong fixture, previous result làm tổng tăng 501 byte; correction thêm 96 byte; quyết định thêm 906 byte (metadata tăng 145 byte và target thêm 761 byte).
- **SUPPORTED MECHANISM:** mỗi correction/decision active được dựng lại ở call tiếp theo; mỗi decision mang nội dung đích riêng. Nhiều decision cùng đích vẫn lặp lại nội dung theo hành vi cũ, đã có kiểm thử hai đích revision.
- **SUPPORTED MECHANISM:** chỉ latest relevant result được dựng trong khối previous result; không tự nhét toàn bộ lịch sử result vào khối này. Nội dung result cũ vẫn có thể xuất hiện riêng qua decision target.
- **NOT OBSERVED:** đường cong tăng trưởng của Issue thật qua sử dụng dài hạn; token từng phần; cached hit theo segment; nguyên nhân của tín hiệu dashboard ~90,2K input. Không suy mức lãng phí từ kích thước.

## J. TEST RESULTS

- Release build: **PASS**, 0 lỗi; cảnh báo `NU1900` vì TLS của môi trường không lấy được vulnerability metadata NuGet. Restore thành công nhờ package cache có sẵn, không đổi dependency.
- T1: **14/14 PASS** (13 ca trong TokenAttributionTests, 1 ca Technical WPF).
- Regression non-live cuối: **44 PASS / 8 bị môi trường chặn / tổng 52**. Tiến trình test trả exit 1 vì 8 ca bị chặn; không ghi thành toàn bộ PASS.
- 30/38 ca regression T0 đạt lại trong lần chạy cuối; 8 ca còn lại vẫn bị chặn. 7/7 GuiHardeningTests cũ nằm trong 30 ca này; cộng ca T1 mới thành 8/8 trong lớp GUI.
- 7 ca CoordinatorAndAdapterLoopbackTests dừng ngay constructor `HttpListener.Start()` với `The handle is invalid.`: StructuredSuccessAndUserInputs, HappyPath, ContextAssembly, InvalidAndFailedResponses, StaleResultSafety, Timeout, CancelledCall (tên đầy đủ trong TRX).
- 1 ca CredentialManagerTests dừng tại thao tác ghi Windows Credential Manager.
- Audit dependency ngoại lệ: adapter transport, credential store, coordinator, IssueStore không đổi; ContextAssembler và ParseUsage có đổi nên không viện dẫn nguyên trạng T0 để coi chúng đã được kiểm tra. T1 bổ sung golden request, đầy đủ segment A–G, persistence qua coordinator, parser fixture, adapter thật qua TCP và Technical WPF. Những ca cũ bị chặn vẫn chưa được chạy qua toàn bộ thân test.
- Bộ lọc đầu tiên dùng `Category!=Live` thay vì `LiveSmoke`; 3 ca live bị gọi nhưng đều dừng ở RequireLiveSetup vì thiếu credential, trước invocation. Đã sửa bộ lọc; không gửi request live, không tiêu token provider.
- GUI visual/readability: **DEFERRED**. Kiểm thử WPF xác nhận dữ liệu và tương tác, không thay thế đánh giá đọc trực quan của người dùng.

Lệnh tái hiện:

```powershell
dotnet restore RevampNext.sln -p:RestorePackagesPath=C:\Users\Sheeplark\.nuget\packages
dotnet build RevampNext.sln -c Release --no-restore
$env:REVAMP_T1_MEASUREMENTS_PATH = Join-Path (Get-Location) 'qualification\T1_MEASUREMENTS.json'
dotnet test tests\RevampNext.Tests\RevampNext.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~TokenAttributionTests|FullyQualifiedName~TokenAttribution_Technical' --logger 'trx;LogFileName=t1-focused-final.trx'
dotnet test tests\RevampNext.Tests\RevampNext.Tests.csproj -c Release --no-build --no-restore --filter 'Category!=LiveSmoke&Category!=Qualification' --logger 'trx;LogFileName=t1-nonlive-final.trx'
```

Bằng chứng thực chạy: `tests/RevampNext.Tests/TestResults/t1-focused-final.trx` và `t1-nonlive-final.trx` (TestResults bị Git ignore theo cấu hình có sẵn).

Kiểm tra thủ công trên môi trường Windows cho phép HttpListener/Credential Manager: chạy lại lệnh non-live trên; yêu cầu 8 ca bị chặn đi hết thân test trước khi bỏ ngoại lệ môi trường. Không cần live API. Để xem Technical, mở Issue có call được tạo sau T1; xác nhận chars/bytes/hash, usage nullable và trạng thái so với call liền trước. Call cũ phải hiện thiếu số đo. Cached provider thực tế chỉ xác nhận khi một response đã được phép riêng có trả field đó; milestone này không tự gọi live.

## K. SEMANTIC NON-REGRESSION

- Core, manifest và cả 4 reference không có diff.
- Loader/routing không có diff; test lựa chọn cả 4 reference theo thứ tự gửi đạt.
- Runtime envelope nguyên văn, toàn bộ append cũ được giữ nguyên.
- Hash toàn request A–G được ghi trước khi sửa mã sản phẩm, sau đó đóng băng trong kiểm thử; sau T1 khớp **7/7**. Chuẩn hóa CRLF → LF chỉ trong golden test trước serialize để hash dùng được đa nền tảng; instrumentation thực tế không chuẩn hóa gì.
- Schema WorkProduct và request builder không đổi; hash request bao gồm cả strict JSON schema.
- TCP loopback nhận body đúng bằng PreparedRequestBody; snapshot text/body khớp invocation; không có contextSegments trong request.
- Không đổi model, giới hạn context/output, xử lý quá giới hạn, quyết định, promotion, history routing hoặc persistence ordering.

Giới hạn token: attribution bao phủ chính xác Instructions + UserPayload; không phân bổ token cho JSON schema/định dạng request hay overhead nội bộ provider. Provider usage là tổng toàn request khi được trả về.

## L. TOKEN REDUCTION STATUS

`NOT ATTEMPTED IN T1`.

Không rút gọn, cắt, tóm tắt, loại bỏ, đổi thứ tự, deduplicate hoặc tối ưu cache/context.

## M. WORKING TREE

- Tracked modifications của T1: 5 file đã nêu tại C.
- New files của T1: 4 file đã nêu tại C.
- Staged: **none added by T1**; 4 file staged có sẵn giữ nguyên, không có unstaged modification trên các file đó.
- Commit: **none**; HEAD vẫn `889eb1fcec47112a63ca8579e74947e2b55c49b0`.
- Push/deploy: **none**.
- Không branch/worktree/stash/reset/cleanup; không sửa dữ liệu qualification cũ.

## N. T2 INPUT

Kích thước dưới đây là A–G fixture, không suy thành phân bố sử dụng thật. Độ tin cậy cao cho byte/hash cục bộ; liên hệ cache provider của từng segment **chưa biết** cho mọi hàng.

| Segment | Kích thước byte fixture | Độ ổn định | Cơ chế tăng | Liên hệ cache provider đã biết? | Độ tin cậy |
| --- | ---: | --- | --- | --- | --- |
| semantic_core | 29375 | SAME A–G | Không tăng trong fixture | Chưa | Cao, fixture |
| runtime_envelope | 1551 | SAME A–G | Không tăng trong fixture | Chưa | Cao, fixture |
| conditional_reference:history | 0 → 26291 | Thay khi được chọn | Tăng theo reference được gửi | Chưa | Cao, fixture |
| conditional_reference:architecture | 0 trong A–G | Vắng trong A–G | Test riêng xác nhận đúng text khi chọn | Chưa | Cao, test riêng |
| conditional_reference:verification | 0 trong A–G | Vắng trong A–G | Test riêng xác nhận đúng text khi chọn | Chưa | Cao, test riêng |
| conditional_reference:handoff | 0 trong A–G | Vắng trong A–G | Test riêng xác nhận đúng text khi chọn | Chưa | Cao, test riêng |
| issue_metadata | 250 | CHANGED khi revision đổi dù size bằng nhau | ID/title/status/revision/version | Chưa | Cao, fixture |
| problem_statement | 61 → 76 | CHANGED ở C | Nội dung người dùng | Chưa | Cao, fixture |
| supplied_context | 72 → 82 | CHANGED ở C | Nội dung người dùng | Chưa | Cao, fixture |
| active_corrections | 42 → 138 | ADDED ở E | Toàn bộ correction active | Chưa | Cao, fixture |
| active_decisions | 40 → 185 | ADDED ở F | Metadata mỗi decision active | Chưa | Cao, fixture |
| decision_target_content | 0 → 761 | ADDED ở F | Nội dung đích mỗi decision, không deduplicate | Chưa | Cao, fixture + test nhiều đích |
| previous_semantic_result | 48 → 549 | ADDED ở D, SAME D–G | Nội dung latest result, không tích lũy mọi result ở đây | Chưa | Cao, fixture |

## O. NEXT OPERATION

`T2 — CONTEXT STABILITY MAY BE PROPOSED`.

Đã dừng ở T1. Chưa đề xuất hay triển khai tối ưu T2/T3; kết luận này không cấp quyền cho milestone sau.
