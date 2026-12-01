# Central Hub New — baseline desktop local

Ứng dụng Tauri + React + TypeScript cho Slice A/B của Model Executor Contract v0.3. Đây là triển khai mới, chưa thay thế hoặc được promotion thành Central Hub hiện hành.

## Chạy và build

Yêu cầu: Node.js 24 trở lên có hỗ trợ TypeScript trực tiếp (đã kiểm bằng Node 26.7), Rust/MSVC, Windows SDK và WebView2. Mở PowerShell tại thư mục này:

```powershell
npm ci --no-audit --no-fund
npm test
npm run native:test
npm run desktop:build
```

Executable local nằm tại `src-tauri/target/debug/central-hub-desktop.exe`. `desktop:build` dùng bản debug để kiểm local, không tạo installer và không xuất bản. `npm run tauri -- dev` là lệnh Tauri trực tiếp; để giữ cache Cargo/TEMP trong dự án khi phát triển, dùng:

```powershell
.\scripts\desktop.ps1 dev
```

Các script dùng đường dẫn Node trực tiếp để tránh lỗi shim npm trên đường dẫn Windows chứa dấu `&`. Validator JSON Schema được biên dịch trước bằng Ajv, không cần `unsafe-eval` trong WebView. `npm run build` và `npm test` tự tạo lại validator từ `src/tools.ts`.

## Cấu hình và thông tin xác thực

Nếu chưa có `config.local.json`, native dùng `config.example.json`. Muốn thay đổi endpoint/model, sao chép example thành `config.local.json`, chỉnh cấu hình rồi khởi động lại ứng dụng. Tệp local được Git bỏ qua. Cấu hình phải tiếp tục nằm trong thư mục dự án này.

Example khai báo endpoint `openai-primary`, model ví dụ `gpt-6.2-astra`, khóa tham chiếu `openai-primary` và tên biến môi trường `OPENAI_API_KEY`. Native đọc giá trị biến môi trường của chính tiến trình ứng dụng. Không lưu giá trị khóa vào cấu hình, source, React state, trường nhập UI hoặc log. Nếu chưa có khóa, ứng dụng vẫn mở và đọc nguồn; nút gửi bị vô hiệu hóa với thông báo rõ ràng.

Các cờ capability là khai báo cho đúng tổ hợp endpoint/model/configuration. Chúng không xác nhận quyền truy cập tài khoản hoặc chứng minh mọi endpoint khác hỗ trợ cùng giao thức. Chỉ bật khả năng đã được xác lập cho target đó. Baseline dùng function tools và self-managed continuation; không dùng hosted tools, `previous_response_id`, conversation phía provider, ảnh hoặc tệp đính kèm.

Native chỉ cho phép thao tác `responses` dưới base URL được cấu hình, kiểm binding của `endpointId`/`apiKeyRef` và origin, rồi mới lấy khóa. Mọi chuyển hướng đều bị từ chối trong baseline. HTTPS là bắt buộc, ngoại trừ địa chỉ loopback dùng cho kiểm tích hợp local. Raw API key không đi qua WebView.

## Nguồn và trách nhiệm

Ứng dụng đọc trực tiếp thư mục Central Hub cha, chỉ đọc. README hiện hành xác lập CI/Router/Architecture/Catalog; Router xác lập exact pins. Mỗi lựa chọn được kiểm metadata, đường dẫn, owner, trạng thái và phiên bản, đọc toàn bộ nguồn. Không có bản Catalog thứ hai hoặc bộ phân loại package bằng từ khóa.

Source resolver hiểu các giao diện inline **hiện tại** của Media và Shopping từ entrypoint đã chọn; không quét inventory lá toàn cục. Một định dạng giao diện mới cần được kiểm tương thích, không có fallback suy đoán. REQUIRES được duyệt theo cạnh khai báo, có kiểm vòng lặp và dependency thiếu; REFINES/COMPLEMENTS không tạo autoload.

Các phần chính:

- `src/hub.ts`: trạng thái lượt/phần việc, một canonical log, điều phối, quyền gọi công cụ và kết thúc/hủy.
- `src/sources.ts`: đọc và kiểm nguồn thật, interface package/lá và dependency.
- `src/contract.ts`, `src/responses.ts`: ModelExecutor và chuyển đổi giao thức Responses/SSE.
- `src/native.ts`, `src-tauri/src/`: cầu nối Tauri; native giữ mạng, credential và đọc tệp trong phạm vi cho phép.
- `src/main.tsx`: giao diện tiếng Việt, đầu ra trả dần, hủy và dấu vết cấu trúc.

`hub_route` nhận lựa chọn ngữ nghĩa có cấu trúc từ mô hình. `hub_resolve_portions` nhận lựa chọn lá và đánh giá kết hợp sau khi entrypoint đã được đọc. `hub_source_info` là công cụ local an toàn: chỉ đọc metadata/số dòng của nguồn đã được chọn cho phần việc đang hợp lệ. Nó không đọc tệp người dùng tùy ý và không chứng minh nội dung bên ngoài.

Tất cả đầu vào hội thoại, thông báo dữ liệu ngữ cảnh, model output opaque và tool result nằm theo thứ tự trong một log. Mỗi model output được commit một lần; tool result đứng sau call. Nguồn trong cache không tự kích hoạt chuyên môn ở lượt sau. Log chỉ ở bộ nhớ; đóng ứng dụng sẽ mất hội thoại. WebView cache và các thư mục dữ liệu app được đặt trong `.local/app-data`, không chứa bản lưu hội thoại do ứng dụng tạo.

## Giới hạn baseline

Chưa có CLI, tiếp nối phía provider, AIS/search, shell, ghi tệp, database hoặc tác vụ nền sau khi app đóng. Nếu câu trả lời phụ thuộc công cụ/bằng chứng ngoài khả năng hiện có, mô hình phải giữ phần đó bị chặn và nêu giới hạn. Việc dùng đúng source trong request không tự chứng minh mô hình tuân thủ ngữ nghĩa.

Native cancellation dừng yêu cầu/luồng local, không chứng minh nhà cung cấp đã dừng xử lý phía máy chủ. Tool đã bắt đầu giữ trạng thái thực tế đã quan sát; timeout không được đổi thành kết luận chưa chạy. Runtime giới hạn 12 lần gọi mô hình cho một tác vụ, không tự đổi provider hoặc tự thử lại thao tác có kết quả chưa rõ.

Đường dẫn nguồn/config hiện được gắn với workspace lúc build. Đây là baseline local trong repository, chưa phải ứng dụng portable độc lập hoặc bản cài đặt.

## Kiểm chứng

```powershell
npm test
npm run native:test
npm run build
npm run desktop:build
npm run verify:scope
```

Xem `verification/RESULTS.md` để phân biệt kiểm unit, tích hợp local qua endpoint giả lập và phần live API chưa chạy.

`scripts/mock-endpoint.mjs` chỉ là fixture kiểm tích hợp. Nó không được app tự khởi động hoặc tự chọn. Khi chạy có chủ ý, script tạo `.local/fixture-config.json`; muốn kiểm desktop phải dùng cấu hình đó tạm thời, biến môi trường native `HUB_FIXTURE_KEY` có giá trị giả `local-fixture-nonsecret`, và hoàn nguyên cấu hình sau phép thử. Không đưa khóa thật vào fixture. Fixture ghi receipt cấu trúc tại `verification/desktop-fixture-receipt.json`, không lưu prompt, giá trị khóa hoặc nội dung reasoning.

`verification/baseline.json` và `scripts/verify_scope.py` kiểm hash nguồn repository bên ngoài thư mục mới cùng mọi tệp Central Hub cũ đã có, kể cả tệp bị Git bỏ qua. Không stage, commit hoặc sửa lịch sử trong tác vụ này.
