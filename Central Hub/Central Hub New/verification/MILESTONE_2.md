# Milestone 2 — kết quả ngày 2026-12-01

## Baseline và phạm vi

HEAD bắt đầu: `6a4fa35bcb965013375c8ad4bd5e0eb5efd1df2f` — `Add local Central Hub desktop runtime baseline`.

Working tree có sẵn thay đổi của người dùng tại `config.example.json`; index sạch. Tệp đó được giữ nguyên từng byte và bị loại khỏi commit của milestone. Chỉ sửa trong `Central Hub/Central Hub New`; nguồn Hub cũ chỉ đọc.

Đối chiếu đề xuất: **ACCEPT WITH LOCAL CORRECTION** cho phần credential; xử lý CLI theo nhánh **BLOCKED** mà transfer đã cho phép. Kiến trúc Hub không thay đổi. Không có `CliExecutor` giả, runtime thứ hai, proxy hoặc server Hub.

## Khóa API — IMPLEMENTED

- Ô `password` không dùng React state để giữ khóa; gọi native rồi xóa giá trị ngay sau khi native nhận thành công, trước khi làm mới trạng thái.
- Native giữ override trong `Mutex<Option<Zeroizing<String>>>`, chỉ cho `apiKeyRef` của endpoint cấu hình. Khóa phiên ưu tiên hơn biến môi trường; quên khóa phiên trả về môi trường hoặc unavailable.
- `public_config` chỉ thêm `credentialSource`; không trả khóa hoặc `secretEnv`. `set_session_api_key`/`clear_session_api_key` chỉ trả available/source. Không lưu khóa vào file hay storage của WebView.
- Khóa có mặt tạm thời trong WebView/IPC lúc nhập. Không tuyên bố mọi bản sao bộ nhớ được xóa vật lý; native zeroize vùng override khi bỏ/thay thế, thư viện HTTP có thể có bản sao tạm thời.
- Loại bỏ `include_str!` đối với example config: đọc file lúc chạy, tránh nhúng nội dung cấu hình local vào executable. `secretEnv` chỉ là tên biến; chuỗi không hợp lệ không được coi là khóa inline.

## Codex CLI — BLOCKED

CLI thực tế: **Codex CLI 0.160.1**, native binary từ bản npm Windows, **`app-server --stdio`**. Giao thức JSON-RPC qua stdin/stdout, không mở cổng Hub. Phép thử chỉ khởi chạy CLI với endpoint loopback và credential giả; app production không khởi chạy CLI.

`scripts/probe-codex.mjs` tạo thư mục con cô lập trong `.local/milestone2`, chỉ kế thừa các biến Windows/PATH cần cho tiến trình, không kế thừa auth, API key, proxy hay config người dùng. Dùng `ephemeral: true`, `environments: []`, `approvalPolicy: never`, `sandbox: read-only`, `dynamicTools: []`; tắt shell, apps/plugins/hooks, multi-agent, image/view/browser/computer tools, workspace/skill discovery, goals/sleep/code mode, web search, update_plan và request_user_input. Các override cụ thể có trong script.

Quan sát: request thực sự tới fixture có `tools: []`, `instructionSources: []`; stderr có cảnh báo nhưng ca hợp lệ vẫn hoàn tất. Đây chỉ là bằng chứng cho invocation đã thử, không phải bảo đảm mọi chế độ Codex đều bị giới hạn.

**Blocker:** fixture trả `307 Location: /redirect-sink`; CLI gửi lại request và Authorization giả tới `/redirect-sink`, sau đó báo turn completed. Native API của Hub chặn chuyển hướng cùng origin lẫn khác origin. Schema `ModelProviderInfo` của đúng tag [rust-v0.160.1](https://github.com/openai/codex/blob/rust-v0.160.1/codex-rs/core/config.schema.json) không khai báo tùy chọn redirect policy. Không suy từ `read-only` hoặc `tools: []` rằng binding mạng đã được bảo toàn.

Do không xác lập được toàn bộ giới hạn đích gửi của invocation này, không công bố `controlledExecution = true` hay CLI contract-compliant. UI có API đang hoạt động và CLI bị vô hiệu hóa kèm lý do. Không chuyển CLI sang provider khác hoặc thêm server để né blocker. Native dynamic tools và history replay cũng chưa được đưa vào runtime; field `thread/resume.history` của CLI mang cảnh báo `FOR CODEX CLOUD - DO NOT USE`, nên không dùng như public continuation API.

## UNIT / STATIC

`npm test`: **24 passed**, giữ nguyên 21 ca baseline và thêm 3 ca DOM với jsdom. Dev dependency jsdom chỉ phục vụ kiểm ô nhập/storage; không thay phiên bản dependency có sẵn. zeroize đã nằm trong Cargo lock; bổ sung làm dependency trực tiếp cho vùng nhớ khóa.

`npm run build`: **PASS** (TypeScript và Vite). `npm run desktop:build`: **PASS**, debug executable local, không bundle/installer.

## NATIVE

`npm run native:test`: **14 passed**, giữ nguyên 7 ca baseline và thêm 7 ca credential/public-config/native HTTP.

| Ca | Kết quả |
| --- | --- |
| K1 | DOM: password, xóa sau native acceptance, không xuất hiện trong HTML/diagnostic/URL, localStorage và sessionStorage rỗng; không in raw native error. Desktop thật xác nhận ô nhập xóa và trạng thái phiên cập nhật. |
| K2 | Native loopback HTTP nhận đúng Authorization giả từ session override; serialized public_config và event không chứa khóa. |
| K3 | Cả nguồn session và environment: sai endpoint/key/path/origin bị chặn trước dispatch; 307 cùng origin và khác origin bị chặn, sink không nhận request. |
| K4 | Quên session trả về environment hoặc unavailable; store mới không giữ khóa cũ. Desktop thật xác nhận trạng thái không có khóa và nút quên bị vô hiệu hóa khi không có fallback. |

Các lần chạy `npm run native:test`/desktop build ngoài sandbox chỉ để vượt hạn chế PowerShell/Schannel của môi trường kiểm thử; không sửa execution policy hay cấu hình hệ thống.

## LOCAL INTEGRATION

Ứng dụng desktop thật, nguồn Hub thật, `scripts/mock-endpoint.mjs`, khóa giả nhập qua UI; không có `HUB_FIXTURE_KEY` trong môi trường ứng dụng thử. Tác vụ hoàn tất qua **5 model requests**, gồm route → resolve → hai lần source_info → answer. Toàn bộ request có credential giả đúng, không trùng model item, kết quả công cụ đứng sau call. Nguồn Movie **1.1**, **21 dòng**, `FULL_FILE`.

Receipt: `milestone2-desktop-fixture-receipt.json`. Đã thử quên khóa; đóng các tiến trình thử, gỡ đúng config.local tạm sau đối chiếu hash, dừng fixture. Không ghi đè receipt baseline.

Tái kiểm thủ công: chạy `node scripts/mock-endpoint.mjs .local/milestone2/desktop-fixture-receipt.json`, dùng `.local/fixture-config.json` làm config.local tạm sau khi bảo toàn cấu hình đang có; mở executable mới. Mở Khóa API, nhập `local-fixture-nonsecret`, chọn Dùng cho phiên này: ô phải rỗng và trạng thái phải là Trong phiên ứng dụng. Gửi ví dụ Kiểm tra nguồn chuyên môn: phải hoàn tất và receipt có 5 requests theo thứ tự trên. Quên khóa: trạng thái trở về Chưa có khóa nếu không có biến môi trường. Đóng app và hoàn nguyên cấu hình sau kiểm thử. Không dùng khóa thật với fixture.

## Kiểm CLI local

`node scripts/probe-codex.mjs`: **PASS cho phép thử tái hiện blocker**, verdict **BLOCKED**. Receipt: `milestone2-codex-receipt.json`.

| Ca | Kết quả và giới hạn |
| --- | --- |
| C1 | CLI process nhận model output giả và `turn/completed: completed`; chưa có đường Hub → CliExecutor. App-server được dừng sau terminal vì bản thân là tiến trình phục vụ lâu dài. |
| C2 | Dừng process sau khi fixture nhận request; không có completed. Không suy ra model/remote chưa chạy. Đây là probe process, chưa phải hủy từ Hub CLI. |
| C3 | SSE JSON lỗi dẫn tới failed/model_error, không có completed; process close không được probe diễn giải thành thành công. |
| C4 | **CHƯA KIỂM**: không triển khai continuation CLI do blocker. Canonical API tiếp tục được 21 ca baseline kiểm. |
| C5 | Không công bố công cụ tự hành trong invocation thử, nhưng redirect có Authorization vi phạm giới hạn đích; **KHÔNG ĐẠT toàn bộ contract**. |

Cross-executor/switch boundary: **CHƯA KIỂM/CHƯA TRIỂN KHAI**, vì chỉ API được bật. Không trộn opaque state giữa hai executor.

## LIVE API

**CHƯA CHẠY** với model/credential thật. Fixture không chứng minh quyền tài khoản hoặc tuân thủ ngữ nghĩa của model thật.

## LIVE CLI

Đã chạy binary Codex thật tới model fixture local. **CHƯA CHẠY** model online qua Codex hoặc dùng auth của người dùng.

## Phạm vi và Git

Đối chiếu hash với snapshot lúc bắt đầu: **1.106 tệp ngoài target không đổi**, `config.example.json` dirty có sẵn giữ nguyên từng byte. Checker lịch sử `npm run verify:scope` cho `outside_target_changes: []`, `existing_hub_changes_including_ignored: []` (**337 tệp Hub cũ**, kể cả ignored), nhưng exit 1 vì HEAD đã khác baseline lịch sử trước commit 6a4fa35; không sửa baseline cũ để tạo PASS giả.

Một commit local cho phần đã kiểm chứng; loại config.example của người dùng và mọi `.local`/target/dist khỏi stage. **Không push, branch, tag, deploy hoặc publish.** Không bắt đầu milestone kế tiếp. Milestone 2 còn thiếu CLI/switch thực thi vì blocker đã nêu; không ghi là dual executor hoàn tất.
