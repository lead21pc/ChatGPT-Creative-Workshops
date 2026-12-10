# M6 — Hiệu quả context và token

Ngày: 2026-12-10. Phạm vi: thay đổi local trong `Project CI/Revamp Next`.

## Số đo ban đầu

Đã chạy baseline trước tối ưu: [BASELINE.json](BASELINE.json). Tám fixture bao phủ
follow-up, correction, quyết định có điều kiện, nhận evidence, hoàn thiện đề xuất
và handoff, diễn giải execution, kết quả stale và workstream khác. Fixture dùng
chỉ dẫn core/runtime thật, transcript và báo cáo tổng hợp nhân tạo; đây là phép
đo khâu dựng payload, không phải tám lượt gọi provider hoặc một campaign live.

Baseline gồm 75.644 token ngữ nghĩa ước tính, trung bình 9.455,5/lượt. Các nhóm
lớn nhất: chỉ dẫn 61.632; metadata 6.384; hội thoại 4.128; formation 1.517.
Schema/tool contract không đổi được đo riêng bằng adapter hiện tại: 364 token
ước tính/lượt. Khi cộng phần này, baseline là 78.556, trung bình 9.819,5/lượt.
Input/output/cache thực đều **UNKNOWN**, không ghi thành 0.

Ước tính dùng `ceil(UTF-16 characters / 4)` theo từng component, có cả số ký tự,
byte UTF-8 và SHA-256. Đây là thước so sánh ổn định, không phải tokenizer hay
hóa đơn. Escape Unicode và cách đóng gói JSON có thể làm mức giảm token thực
khác mức giảm ước tính. Workload này không tái dựng ngày qualification khoảng
903K input hoặc chứng minh mọi lượt khoảng 28K sẽ giảm cùng tỷ lệ.

## Nguyên nhân

- **OBSERVED DUPLICATION:** cùng reply ở `turn.text` và `turn.output.reply`;
  cùng state ở output gần nhất và snapshot; handoff có thể lặp trong
  `execution.requested`. JSON lưu trữ có thụt dòng và escape Unicode, kể cả
  báo cáo JSON lồng trong chuỗi evidence.
- **REQUIRED CONTEXT:** `FormationSnapshot` là cache suy ra, có thể dựng lại,
  không có bảo đảm bao phủ đầy đủ transcript. Chưa đủ cơ sở bỏ các lượt cũ,
  state cũ, wording đang được trả lời, evidence hoặc excerpt tùy ý. Giữ nguyên
  nguồn, scope, quyết định có điều kiện, unknowns và giới hạn kiểm chứng.
- **CACHE INEFFICIENCY:** chỉ dẫn/schema đã có phần ổn định; chưa có đo thực
  để kết luận tỷ lệ cache thấp do cách đóng gói. Không sửa chính sách cache.
- **EXCESS REQUESTS:** chưa thấy lượt chỉ để định dạng lại. Chuỗi evidence và
  diễn giải execution có ranh giới trách nhiệm cần giữ; không gộp các lượt.
- **UNKNOWN:** phân bố workload thực, mức giảm token provider, output và cache
  sau tối ưu, và tương đương ngữ nghĩa do model thực diễn giải.

## Thay đổi

`ConversationContextAssembler` giữ cách dựng payload đầy đủ làm đường chuẩn.
Payload API dùng JSON gọn, Unicode nguyên dạng; định dạng lưu trữ không đổi.
Chỉ bỏ bản sao khi giá trị bằng nhau, thay bằng tham chiếu tường minh ngay
trong cùng payload. Chỉ dẫn đọc tham chiếu được thêm ở cuối khi thật sự dùng
tham chiếu; lượt đầu không trả chi phí chỉ dẫn này.

Phân loại theo đầu vào thật: `conversation`, `task_reasoning`, `evidence_resume`,
`execution_interpretation`. Không đoán loại hành động tương lai từ từ khóa user.
Evidence resume giữ report, nguồn và giới hạn; execution interpretation có thể
dùng lại handoff chính xác từ lượt nguồn thay vì gửi thêm bản sao trong report.
Kết quả execution stale vẫn được gửi riêng với trạng thái lịch sử và bất định
mutation. Không thay handoff tự đủ chuyển cho CLI. JSON report do M2/M3 tạo được
chuẩn hóa không mất giá trị; source do user cung cấp được giữ nguyên chuỗi.

Mỗi payload tối ưu phải khôi phục được mọi giá trị của payload đầy đủ, so sánh
cấu trúc cả report lồng nhau. Nếu không chứng minh được, dùng payload đầy đủ
và ghi `fullerContextFallback` cùng mã lý do. Không tóm tắt bằng AI, không cắt
context, không giới hạn số lượt tùy ý, không tạo dịch vụ hay dependency mới.

`ContextDiagnostics` ghi call/workstream, loại thao tác, provider/model,
trạng thái, usage thực nếu có, tám nhóm context, phần schema/tool của adapter,
nguồn theo loại và sequence, các bản sao đã bỏ, fallback và yêu cầu evidence
lặp bị chặn. Đường dẫn: `conversations/<id>/calls/context-cost/<call-id>.json`.
Chỉ ghi kích thước/hash/định danh; không dump context, reference riêng tư,
stdout/stderr hoặc credential. Bản đồ provenance có phần chồng lấn; chỉ bảng
components dùng để cộng tổng. Telemetry không nằm trong conversation, formation,
decision, evidence hoặc authority; lỗi ghi telemetry không thay kết quả hội thoại.
Usage của phản hồi không đạt validation vẫn được giữ khi provider đã trả usage.

`LiveCampaignBudget` áp dụng khi qualification chủ động truyền vào adapter:
giới hạn request và tổng input ước tính, giữ chung cho các lượt của campaign,
kiểm tra trước HTTP, không cắt payload và không tự retry. Runtime thường không
bị thêm quota. Ba test API hiện hành cần `REVAMP_LIVE_API=1` và cả hai giới hạn;
chỉ chọn filter live không đủ kích hoạt API.

Các file chính thay đổi:

- Core: `ConversationContextAssembler.cs`, `ContextDiagnostics.cs`,
  `LiveCampaignBudget.cs`, `ConversationCoordinator.cs`,
  `ConversationCoordinator.Inspection.cs`, `ConversationStore.cs`,
  `ReasonerAdapter.cs`, `OpenAiResponsesAdapter.cs`.
- Test: `ContextEfficiencyTests.cs`, `LiveApiFactAttribute.cs`,
  `EvidenceAcquisitionTests.cs`, `EvidenceAcquisitionLiveTests.cs`,
  `ExecutionLiveTests.cs`, hai dòng kích hoạt live trong `WorkbenchTests.cs`.
- Công cụ/bằng chứng: `tools/context-cost.py`, thư mục `qualification/m6` và
  hướng dẫn M6 trong `qualification/README.md`.

## Trước / sau

Nguồn: [MEASUREMENTS.json](MEASUREMENTS.json). Đã đối chiếu baseline ghi trước
tối ưu với workload đầy đủ dựng lại: cùng 75.644 token ngữ nghĩa ước tính.

| Chỉ số | Baseline | Tối ưu | Thay đổi |
|---|---:|---:|---:|
| Input ngữ nghĩa ước tính | 75.644 | 69.420 | −6.224; −8,23% |
| Input ước tính gồm schema/tool | 78.556 | 72.332 | −6.224; −7,92% |
| Trung bình/lượt gồm schema/tool | 9.819,5 | 9.041,5 | −778 |
| Lượt reasoner trong replay | 8 | 8 | 0 |
| Input thực do provider báo | UNKNOWN | UNKNOWN | Chưa đo |
| Cached tokens/tỷ lệ cache | UNKNOWN | UNKNOWN | Chưa đo |
| Output tokens | UNKNOWN | UNKNOWN | Chưa đo |

Fixture vòng evidence cố ý yêu cầu A → B → B: trước và sau đều 3 lượt reasoner,
2 lượt inspection, chặn lần lặp thứ ba. Sau M6 có thêm bộ đếm telemetry xác nhận
1 yêu cầu lặp bị chặn; không tăng inspection để tiết kiệm context.

## Kiểm chứng hành vi

Tám scenario khôi phục đủ dữ liệu ngữ nghĩa trước/sau; mọi scenario giảm input
ước tính kể cả chi phí chỉ dẫn tham chiếu. Bảo toàn correction 60 → 180,
quyết định có điều kiện, nguồn và unknowns, handoff, authority/scope/dependency,
verification `Unknown`, blocker, workstream riêng và execution stale.

Regression hiện hành kiểm tra thêm response đến muộn, cancellation/restart,
drift, authority không đủ, handoff tự đủ, nhận report, evidence loop, GUI và CLI
sandbox thật. Không sửa assertion của các contract để hợp với payload mới.
Đây là bằng chứng local/replay và đường truyền loopback; chưa phải chứng minh
ý nghĩa phản hồi từ model thực hoặc độ bền trong hội thoại thực dài ngày.

## Regression

- Baseline host trước chỉnh sửa: 105/105, loại live bằng filter.
- M6 tập trung: 9/9.
- Build Debug/Release: đạt, không warning/error.
- Toàn suite mặc định cuối: **114 đạt, 3 bỏ qua, 0 lỗi**, cả Debug và Release.
  Ba ca bỏ qua là API opt-in, không bị xóa.
  Kết quả trên mã cuối: `m6-verified-debug-host.trx` và
  `m6-verified-release-host.trx` trong thư mục TestResults local.
- Một lượt Debug trước đó: 113 đạt, 3 bỏ qua, 1 lỗi chia sẻ file trong
  `ExecutionTests.WaitForMutation`, lúc fixture Python đang ghi `task.txt`.
  Helper chưa có xử lý tranh chấp file; file test này không sửa trong M6.
  Kết quả lỗi được giữ ở `m6-final-debug-host.trx`; lượt chạy lại nguyên bộ ở
  `m6-final-debug-host-recheck.trx`. Chưa chứng minh đã loại được lỗi chập chờn.
- Lượt sandbox ban đầu không chạy được một số phép thử Windows; baseline và
  kết quả cuối nêu trên đều chạy trên host. Không dùng lỗi sandbox để loại test.
- `git diff --check` cho các file đang theo dõi trong phạm vi: đạt.
- Công cụ preflight: nhận workload 8 lượt trong giới hạn; trả mã 2 khi giới hạn
  request là 7 hoặc giới hạn token là 1. Không gọi API trong các phép thử này.
- Bộ kiểm tra release/scanner/verifier: 7/7. Bộ kiểm tra promotion: 17/17,
  chỉ swap/rollback dữ liệu nhân tạo trong thư mục TEMP riêng; runtime thật
  không được promote hoặc thay đổi. Các verdict QUALIFIED/BLOCKED trong output
  của bộ này là fixture, không phải qualification của M6 hay sản phẩm hiện tại.

## Sử dụng live API

**0 request, 0 token live đã dùng để kiểm chứng M6.** Usage trong adapter fixture
là số nhân tạo phục vụ test accounting, không tính là usage provider thực.
Không đổi provider/model hay cơ chế cache. Hiệu ứng cache thực là NOT RUN.

## Giới hạn còn lại

Chỉ dẫn là thành phần lớn nhất và giữ nguyên nội dung. Transcript, evidence
và source excerpt chưa có metadata đủ mạnh để chọn bỏ theo mức liên quan.
Routing hiện chỉ áp dụng những khác biệt chứng minh được bằng cấu trúc; chưa
thực hiện chính sách bỏ lịch sử dựa vào formation hoặc lựa chọn excerpt theo
ngữ nghĩa. Giữ đầy đủ ở đây là giới hạn an toàn, không phải kết luận mọi nguồn
đều cần trong mọi tình huống.

Phép khôi phục chứng minh dữ liệu không mất; model thực vẫn có thể đọc tham
chiếu khác so với đọc bản sao. Tương đương câu trả lời, token thực, cache thực
và tác động trên workload qualification lớn vẫn cần campaign nhỏ có kiểm soát
nếu muốn đưa ra kết luận ở mức đó. Chưa chạy lại gate M5, phát hành hoặc cài
đặt runtime; không dùng M6 để đóng các gate ấy.

## Trạng thái Git

Repository cha, branch `main`, HEAD
`0a3dc4e4c2bf9dacc8c3992138a018d714df97f3` không đổi. Bốn staged path có sẵn
không đổi; không reset/discard, stage, commit, push, tạo branch/tag, release
hoặc deploy. Bảo toàn thay đổi có sẵn, kể cả phần cleanup và `WorkbenchTests`.

## Kết luận

**M6 ACCEPTED WITH DOCUMENTED LIMITS** ở phạm vi triển khai local, giảm context
ước tính và bảo toàn dữ liệu/ngăn hồi quy bằng fixture hiện hành. Không coi đây
là bằng chứng giảm hóa đơn, tăng cache hoặc tương đương hành vi model live.
Không bắt đầu milestone kế tiếp.
