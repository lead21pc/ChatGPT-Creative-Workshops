# Central Hub Desktop App (Tauri + React)

Ứng dụng desktop chạy bộ quy tắc **Central Hub v2.2** trực tiếp từ ổ đĩa, hỗ trợ song song **OpenAI-compatible API** (OpenAI, OpenRouter, DeepSeek, Ollama…), **CLI Subscription** (`codex`, `claude`) với chế độ **Dual-Slot**, **AIS 2.0 Core Service** (3 chế độ: `CLI Native Search` ưu tiên gói thuê bao, `Local Pipeline` và `Local Tool Loop` dùng Brave Search + Rust SSRF-safe fetcher), và **tự động Fallback CLI → API** minh bạch khi CLI chạm hạn mức phiên 5 giờ.

## Nguyên tắc bảo mật khi gộp vào Monorepo

- Cài đặt (`settings.json`) và lịch sử hội thoại (`sessions.json`) lưu tại thư mục dữ liệu Windows (`%APPDATA%\com.centralhub.app\`), **nằm hoàn toàn ngoài thư mục Git**.
- Mọi API key lưu trong **Windows Credential Manager** qua lớp Rust (`keyring`) và chỉ được nạp bên trong Rust khi gửi yêu cầu HTTP.
- Không hardcode đường dẫn cá nhân trong mã nguồn; ứng dụng tự phát hiện `../Central Hub` nếu nằm chung monorepo hoặc cho chọn thư mục trong **Cài đặt**.

## Chạy và kiểm thử (M1)

```powershell
pnpm install
pnpm test        # Unit test offline + kiểm tra chống lọt key (0 token API)
pnpm build       # Kiểm tra TypeScript + build frontend
pnpm tauri dev   # Chạy ứng dụng desktop ở chế độ phát triển
```

## Điều khiển sản phẩm M6.2

Giao diện mặc định là tiếng Anh. Chọn EN/VI ở thanh trên hoặc trong Cài đặt để đổi ngay và lưu cho lần mở tiếp theo. Nội dung hội thoại đã lưu, tên profile/model, đường dẫn và thông báo thô từ native/provider được giữ nguyên.

Mở bảng usage dưới thanh trên để xem phiên hiện tại, hôm nay và từng profile. `usage.json` lưu riêng trong app-data; xóa phiên chat không xóa ledger. Đây là usage quan sát được, không phải hạn mức hay hóa đơn của provider. Dữ liệu thiếu luôn được đánh dấu; phần còn lại khi accounting chưa đầy đủ là cận trên (`≤`). Nếu phục hồi ledger từ backup, dấu `incompleteBefore` giữ tình trạng thiếu dữ liệu qua các lần mở app.

Mỗi profile có ngân sách token cục bộ tùy chọn, chu kỳ ngày/tháng/thủ công và cảnh báo khi phần còn lại đã biết ≤ 20%. Chặn trước dispatch mặc định tắt; khi bật có thể chọn ngưỡng 20% hoặc 0%. Chưa biết usage thì không suy ra phần trăm hay chặn giả. Đặt lại chu kỳ thủ công không xóa ledger.

AIS có timer trực tiếp và giới hạn số giây tùy chọn, mặc định không giới hạn. Hết thời gian chỉ dừng AIS, giữ phần bằng chứng quan sát được và cho Main tiếp tục với khoảng trống. Nút Stop vẫn hủy toàn lượt. Khi yêu cầu đã gửi, phía provider có thể tiếp tục xử lý dù host đã ngừng chờ.

Preset mới gồm Kimi và Gemini qua adapter OpenAI-compatible hiện có; DeepSeek vẫn dùng được từ profile đã lưu hoặc cấu hình tùy chỉnh. Nguồn cấu hình: [Kimi quickstart](https://platform.kimi.ai/docs/get-your-api-key), [Kimi streaming](https://platform.kimi.ai/docs/guide/utilize-the-streaming-output-feature-of-kimi-api), [Gemini OpenAI compatibility](https://aistudio.google.com/docs/openai). Chưa kiểm thử tài khoản Kimi/Gemini thật.

Icon nguồn: `src-tauri/icons/source.svg`. Có thể tái tạo bằng `pnpm tauri icon src-tauri/icons/source.svg --output <thư-mục-tạm>` rồi lấy PNG/ICO tương ứng. `bundle.active` vẫn là `false`.

Fixture desktop riêng: `node scripts/m62-desktop-fixture.mjs` in đường dẫn app-data tạm và endpoint loopback. Đặt `CENTRAL_HUB_APPDATA_DIR` của tiến trình app tới đường dẫn đó trước khi chạy debug/release. Fixture không cần API key; chỉ ghi bộ đếm request và dữ liệu test trong thư mục tạm. Dừng tiến trình fixture khi kiểm tra xong.
