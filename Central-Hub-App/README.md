# Central Hub Desktop App (Tauri + React)

Ứng dụng thông tin độc lập để tìm, kiểm tra, tổng hợp và giải thích thông tin. Application Context và hướng dẫn Shopping, Technical, Media, Food được bundle cùng app; không cần thư mục Central Hub Project, CI, Router, Catalog hoặc package bên ngoài.

Lõi trong `src/hub/orchestrator.ts` nhận yêu cầu cùng lịch sử FULL/BOUNDARY, gọi model để resolve Task, rồi tiếp nhận tối đa một bước SEARCH, READ hoặc RESPOND mỗi lần đánh giá. Task giữ objective và constraints đã tiếp nhận; research chỉ cập nhật EvidenceNeed trong phạm vi đó. Specialist được áp dụng qua một lần đánh giá lại trước hành động phụ thuộc. Câu đơn giản có thể trả lời trong một lần gọi model.

SEARCH dùng Brave Search; READ dùng Rust HTTP transport hiện có. Kết quả tìm kiếm, nguồn thực sự đọc, finding và đánh giá support được lưu riêng, scoped theo EvidenceNeed. Code giữ execution truth, giới hạn, cancellation và việc từ chối kết quả đến muộn. Model đánh giá nội dung; kiểm tra schema/tham chiếu không chứng minh source hỗ trợ claim hoặc câu trả lời đúng về ngữ nghĩa.

Giữ provider/model profiles và transport OpenAI-compatible, Codex CLI, Claude CLI; fallback CLI → API chỉ áp dụng lỗi hạn mức phù hợp, không áp dụng cancellation. Settings cũ vẫn nạp được; các trường Router/AIS mode cũ bị loại khi chuẩn hóa và không được ghi lại. Settings hiện hành gồm ngôn ngữ, Main profile, provider profiles, Brave key reference, giới hạn thời gian AIS và fallback. Tìm kiếm cần Brave key; app báo thiếu công cụ nếu chưa có, không tự chuyển sang CLI tự do vì không thể bảo đảm từng hành động và budget.

## Nguyên tắc bảo mật khi gộp vào Monorepo

- Cài đặt (`settings.json`) và lịch sử hội thoại (`sessions.json`) lưu tại thư mục dữ liệu Windows (`%APPDATA%\com.centralhub.app\`), **nằm hoàn toàn ngoài thư mục Git**.
- Mọi API key lưu trong **Windows Credential Manager** qua lớp Rust (`keyring`) và chỉ được nạp bên trong Rust khi gửi yêu cầu HTTP.
- `hubDir` cũ bị loại khi chuẩn hóa settings. Runtime không phát hiện hoặc đọc thư mục Project.

## Chạy và kiểm thử

```powershell
pnpm install
pnpm test        # Unit test offline + kiểm tra chống lọt key (0 token API)
pnpm build       # Kiểm tra TypeScript + build frontend
pnpm tauri dev   # Chạy ứng dụng desktop ở chế độ phát triển
```

Giới hạn mới: 12 hành động thông tin ngoài mỗi lượt, 6 mỗi EvidenceNeed; mỗi hành động tối đa 2 technical retries, tính cả retries vào budget; output sai hợp đồng được sửa tối đa một lần. Giữ timeout của transport hiện có: API complete 120 giây, Codex complete 180 giây, Claude 240 giây, READ 12 giây và Brave 20 giây. Giữ giới hạn thời gian AIS tùy chọn; không thêm deadline toàn lượt. Có thêm giới hạn số lần đánh giá chỉ thay đổi trạng thái, để model không lặp vô hạn khi không gọi công cụ.

`src/hub/__tests__/informationCore.test.ts` kiểm hợp đồng mới, giới hạn, cancellation, nguồn không hỗ trợ kết luận, rollback proposal, fallback/usage, FULL/BOUNDARY, /AT và dữ liệu cũ. Test transport, native HTTP/CLI, SSRF, credential, storage, import/export, recovery, Markdown, shortcuts và UI còn áp dụng được giữ. Các test chỉ kiểm CI/Router/AIS/package cũ được thay theo quyền người dùng.

Smoke model thật là opt-in trong `informationLive.test.ts`, dùng profile Codex CLI đang chọn và production adapter qua helper Rust test `live_information_core_request`. Không tạo credential hoặc command sản phẩm. Truyền đường dẫn executable test Rust vào `CENTRAL_HUB_LIVE_BINARY`; `CENTRAL_HUB_LIVE_CASES` cho phép chạy lại các ca riêng. Model là thật; SEARCH/READ trong smoke này là quan sát nguồn kiểm soát và tình huống công cụ không khả dụng, không phải xác nhận web thật.

## Điều khiển sản phẩm

Giao diện mặc định là tiếng Anh. Chọn EN/VI ở thanh trên hoặc trong Cài đặt để đổi ngay và lưu cho lần mở tiếp theo. Nội dung hội thoại đã lưu, tên profile/model, đường dẫn và thông báo thô từ native/provider được giữ nguyên.

Mở bảng usage dưới thanh trên để xem phiên hiện tại, hôm nay và từng profile. `usage.json` lưu riêng trong app-data; xóa phiên chat không xóa ledger. Đây là usage quan sát được, không phải hạn mức hay hóa đơn của provider. Dữ liệu thiếu luôn được đánh dấu; phần còn lại khi accounting chưa đầy đủ là cận trên (`≤`). Nếu phục hồi ledger từ backup, dấu `incompleteBefore` giữ tình trạng thiếu dữ liệu qua các lần mở app.

Mỗi profile có ngân sách token cục bộ tùy chọn, chu kỳ ngày/tháng/thủ công và cảnh báo khi phần còn lại đã biết ≤ 20%. Chặn trước dispatch mặc định tắt; khi bật có thể chọn ngưỡng 20% hoặc 0%. Chưa biết usage thì không suy ra phần trăm hay chặn giả. Đặt lại chu kỳ thủ công không xóa ledger.

AIS có timer trực tiếp và giới hạn số giây tùy chọn, mặc định không giới hạn. Hết thời gian chỉ dừng AIS, giữ phần bằng chứng quan sát được và cho Main tiếp tục với khoảng trống. Nút Stop vẫn hủy toàn lượt. Khi yêu cầu đã gửi, phía provider có thể tiếp tục xử lý dù host đã ngừng chờ.

Preset mới gồm Kimi và Gemini qua adapter OpenAI-compatible hiện có; DeepSeek vẫn dùng được từ profile đã lưu hoặc cấu hình tùy chỉnh. Nguồn cấu hình: [Kimi quickstart](https://platform.kimi.ai/docs/get-your-api-key), [Kimi streaming](https://platform.kimi.ai/docs/guide/utilize-the-streaming-output-feature-of-kimi-api), [Gemini OpenAI compatibility](https://aistudio.google.com/docs/openai). Chưa kiểm thử tài khoản Kimi/Gemini thật.

Icon nguồn: `src-tauri/icons/source.svg`. Có thể tái tạo bằng `pnpm tauri icon src-tauri/icons/source.svg --output <thư-mục-tạm>` rồi lấy PNG/ICO tương ứng. `bundle.active` vẫn là `false`.

Fixture desktop riêng: `node scripts/m62-desktop-fixture.mjs` in đường dẫn app-data tạm và endpoint loopback. Đặt `CENTRAL_HUB_APPDATA_DIR` của tiến trình app tới đường dẫn đó trước khi chạy debug/release. Fixture không cần API key; chỉ ghi bộ đếm request và dữ liệu test trong thư mục tạm. Dừng tiến trình fixture khi kiểm tra xong.
