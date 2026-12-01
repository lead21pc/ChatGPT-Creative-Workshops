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
