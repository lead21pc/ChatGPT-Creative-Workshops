# Kết quả triển khai và kiểm chứng — 2026-12-01

## Trạng thái triển khai

Scaffold Tauri/React/TypeScript, Slice A, Slice B, ResponsesApiExecutor, canonical history, cancellation, theo dõi trạng thái thực thi, native credential binding và React UI: **IMPLEMENTED** trong phạm vi baseline local.

Chỉ triển khai self-managed continuation và API executor. Không có CLI, provider-managed continuation, dịch vụ Hub, database hoặc promotion bộ Hub hiện hành.

## STATIC / UNIT

Lệnh chạy tại `Central Hub New`:

```powershell
npm test
```

**21 passed**, ba tệp kiểm thử. Dùng mô hình có kịch bản/transport giả cho các ca điều phối. Bộ đọc nguồn dùng tệp Hub thật. Bao phủ:

- Slice A singleton và Slice B Media/Movie với nhiều vòng công cụ.
- V1: mỗi model item xuất hiện một lần; call trước result; giữ opaque reasoning item và toàn bộ tiền tố input, kể cả runtime context, qua các lượt tiếp nối.
- V2: hoàn tất thường; hủy sau ready call nhưng trước dispatch; hủy trong thao tác đã bắt đầu; timeout sau bắt đầu giữ execution_unknown; EOF thiếu terminal; incomplete; kết thúc sớm không qua routing; giới hạn vòng lặp.
- V4: gắn selection với portion/turn; lượt mới route lại; cache không kích hoạt package; nguồn chưa chọn không được inspect; phần việc độc lập tiếp tục khi owner khác bị chặn; Authoring không kích hoạt từ dòng sau.
- Exact source/interface, binding/version mismatch, dependency closure/missing/cycle, parse Unicode/SSE phân mảnh, partial arguments, output IDs trùng và capability theo target.

```powershell
npm run native:test
```

**7 passed**. Đường Rust thực tế, gồm ba phép thử HTTP loopback với khóa giả; không dùng API thật:

- V3: endpoint/key/path/origin không khớp bị chặn; endpoint được phép nhận đúng thông tin xác thực giả.
- Redirect 307 sang origin loopback khác bị từ chối; origin đích không nhận kết nối.
- Hủy trước dispatch không mở kết nối; hủy khi luồng đã bắt đầu dừng đọc tiếp.
- Hosted tools và provider-managed history bị chặn trong native baseline.
- Đọc nguồn bị giới hạn trong thư mục Hub được phép; không vào archive/candidate hoặc đi ra ngoài root.

## Build

```powershell
npm run build
npm run desktop:build
```

**PASS**: TypeScript kiểm kiểu, Vite build và Tauri debug executable đã được build. Không tạo installer hoặc xuất bản. Cầu nối và định tuyến vẫn tách biệt; Rust chỉ giữ khả năng native.

Đã phát hiện và xử lý lỗi khởi động thật: Ajv biên dịch schema bằng `new Function` không tương thích CSP của WebView. Validator hiện được biên dịch trước lúc build; không thêm `unsafe-eval`. UI đã được kiểm lại trên WebView thật sau sửa.

## LOCAL INTEGRATION

Kiểm tự động trong `tests/responses.test.ts`: Hub + nguồn thật + Responses adapter qua HTTP/SSE loopback có kịch bản cố định: **PASS**. Native HTTP/binding được kiểm riêng bằng Rust.

Kiểm desktop đầy đủ bằng executable Tauri và computer-use: **PASS** qua đường:

```text
React UI
→ Hub runtime
→ ResponsesApiExecutor
→ native authenticated HTTP
→ scripted loopback endpoint
→ Media Entry 1.2
→ Movie 1.1
→ hai lần hub_source_info
→ phản hồi trả dần
→ trạng thái hoàn tất trong UI
```

Lệnh fixture:

```powershell
node scripts/mock-endpoint.mjs
```

Trong phép thử, cấu hình fixture được đưa tạm vào `config.local.json`; native nhận biến môi trường `HUB_FIXTURE_KEY` mang giá trị giả. Không có khóa thật hoặc request tới nhà cung cấp. App không có cơ chế tự rơi về fixture.

Receipt: `desktop-fixture-receipt.json`, nhãn **SCRIPTED LOCAL ENDPOINT; NOT LIVE API**. Có **5 request**, số input item lần lượt **2, 5, 8, 11, 14**, số tool result **0, 1, 2, 3, 4**. Mọi request đều không trùng model item và đúng thứ tự call/result. Request đầu chưa có package/leaf control; request thứ hai có Media; từ request thứ ba có Movie. UI hiển thị rõ kết quả là giả lập.

Receipt chỉ ghi metadata cấu trúc của fixture và quan sát nguồn local; không lưu nội dung prompt, khóa thật hoặc reasoning. Cấu hình fixture tạm thời và các tiến trình thử được dọn sau kiểm chứng.

## LIVE API

**NOT RUN**. Không tìm thấy khóa API trong môi trường hoặc các tệp cấu hình gần target. Không tạo khóa, không gọi API thật và không đổi nhà cung cấp. Kiểm local không chứng minh semantic routing, model compliance hoặc khả năng endpoint/model/tài khoản thực tế. CLI compatibility cũng chưa được kiểm vì chưa triển khai CLI theo phạm vi yêu cầu.

## Khác biệt kiến trúc

Không có khác biệt vật chất so với phạm vi v0.3 được giao. Redirect native chọn chính sách deny cho baseline; capability structuredOutput chưa được sử dụng; công cụ Slice B chỉ inspect nguồn local. Đây là giới hạn đã khai báo của bước đầu, không phải cơ chế thay thế Hub hoặc AIS.

## Toàn vẹn phạm vi

```powershell
npm run verify:scope
```

Đối chiếu hash **1.106 tệp repository** ngoài target và **337 tệp Central Hub cũ**, kể cả tệp bị Git bỏ qua: **không thay đổi**. HEAD giữ nguyên `0e7fc5a88b4d006e42b8a99fab48a32935adf5c0`; index vẫn rỗng. Không stage, commit, push, tạo branch/tag, deploy, publish hoặc thay thế Hub hiện hành.

Dependency/cache/build/TEMP và dữ liệu WebView của app được đặt dưới `Central Hub New`. Lệnh Cargo ban đầu trong sandbox lỗi TLS `SEC_E_NO_CREDENTIALS`; chạy ngoài sandbox với cùng đường dẫn cache local đã tải/biên dịch được. esbuild cũng cần quyền đọc đường dẫn ngoài sandbox trong môi trường kiểm này; không nới CSP hoặc đổi kiến trúc để khắc phục.

## Giới hạn sử dụng còn lại

Cần thông tin xác thực và quyền truy cập endpoint/model để kiểm live. Executable/config/source root hiện gắn với workspace local lúc build; chưa kiểm bản cài portable. Chưa có bằng chứng live để xác nhận mô hình tuân thủ toàn bộ control hoặc diễn giải đúng mọi trường hợp ngữ nghĩa.
