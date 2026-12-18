# Sửa giới hạn truyền evidence cho checker

## Nguyên nhân và phạm vi

Nền local `ebbef383d4f4aa7b375eae61cb8a2a246a91ecf5`, working tree ban đầu sạch. Ca Civil trước sửa đạt COMPLETE và verifier PASS nhưng checker trả INCONCLUSIVE trước khi gọi API vì `bundle.ToJsonString().Length > 500000`.

Evidence giữ cả nội dung nguồn và chunks phục vụ kiểm chứng, cùng metadata, receipts và prepared package. Serializer mặc định escape Unicode làm gói lớn thêm. Giới hạn cố định 500000 của checker thấp hơn mức package mà Host đã chấp nhận; ngay cả JSON Unicode đọc được của ca này vẫn vượt 500000.

## Thay đổi

- `.FthHost/Verification.cs`: dùng `JavaScriptEncoder.Create(UnicodeRanges.All)` khi serialize bundle gửi checker; giữ nguyên toàn bộ trường, giá trị, chuỗi, thứ tự mảng và JSON pointers. Nâng giới hạn tài nguyên cục bộ thành `MaxInputCharacters=2000000`, cùng mức ký tự đang dùng cho prepared package của Host. Thông báo quá giới hạn nêu cả kích thước thực tế và mức giới hạn.
- `.FthHost/VerificationChecks.cs`: thêm ca evidence lớn qua đường Host thật trong fixture, đối chiếu toàn bộ JSON evidence/deterministic sau truyền, toàn bộ output, snapshot bất biến và binding. Kiểm cả execution, semantic và meta. Thêm ca vượt giới hạn mới phải INCONCLUSIVE và không mở phiên/gọi API.

Không bỏ hoặc rút gọn nguồn/chunks/receipts, không lấy mẫu hoặc tóm tắt, không xóa phần trùng, không đổi snapshot hoặc evidence hash. Không chia phán xét thành nhiều model call, không cấp workspace/tools cho checker. Các điều kiện schema, evidence ref, freshness, STALE, timeout/API error và meta depth=1 giữ nguyên. Không đổi provider, dependency hoặc SQLite.

## Tái hiện và kiểm thử

Đã thêm ca lớn trước khi sửa production và chạy `--m25-test`: tái hiện đúng INCONCLUSIVE do giới hạn cũ; assertion yêu cầu evidence đầy đủ đến API thất bại. Sau sửa, cùng ca đạt PASS.

Build: `dotnet build .FthHost/FthHost.csproj --no-restore -o .FthHost/bin/CheckerSizeFix/net10.0-windows -v minimal` — PASS, 0 cảnh báo/lỗi. Dùng output riêng vì cửa sổ FTH cũ vẫn đang mở; không đổi project configuration.

| Kiểm thử | Kết quả |
| --- | --- |
| `--m25-test` | PASS: gói lớn hơn 500000 ký tự đến call cô lập; JSON đầy đủ bằng nhau; snapshot/output/binding nguyên vẹn; semantic/meta nhận cùng evidence; vượt giới hạn mới không gọi API; các ca error/schema/refs/STALE/depth vẫn đạt. |
| `--m3-test` | PASS, gồm hồi quy planner và source/ACK/stage. |
| `--m2-test` | PASS. |
| `--semantic-test` | PASS. |
| `--provider-test` | PASS. |
| `--broker-test` | PASS. |
| `--test` | PASS. |
| `--test-en` | PASS. |

Hai bộ UI chạy lần lượt. `git diff --check`: PASS.

## Kiểm live trên thiết lập cô lập

Đã chạy bản build mới bằng Windows Computer Use, CODEX_HOME riêng, đăng nhập ChatGPT tạm trong thư mục ACL riêng. Codex `0.173.0`, model `gpt-6.1-sol`, reasoning `low`, chat mới, `VerifiedCurrentLore`, không cấp history/canon/write. Gửi nguyên văn câu hỏi Civil đã gây lỗi; bật execution checker và giữ Semantic Review tắt.

Planner vẫn chọn `AFM-002`, nguồn 91 và hai scopes `civil-baseline`/`implementation-details`, `gaps=[]`. Host nạp 00/11/91 cùng discovery và hai nhóm 92; tất cả delivery có ACK. Nguồn 91 vẫn đủ 123016 ký tự nội dung, cùng chunks và receipts. Không dùng nguồn nhỏ hơn để né ca lỗi.

| Hạng mục live | Kết quả |
| --- | --- |
| Host stage/outcome và package ACK | COMPLETE, accepted=true, package_ack=true. |
| Verifier bằng mã | PASS. |
| Checker execution độc lập | PASS, findings=[]. |
| Audit Checker, cùng original evidence | CHECKER_CORRECT, cùng binding, depth=1. |
| Semantic Review | NOT RUN. |

Turn id `15488d4afab14b5181e2e2f2f2b0d503`, revision `1`, evidence hash `F4297C657265FCD1B1460C01B904EB724D573EA28E59ECB19129E40F9F2DA1AB`.

Tái dựng bundle từ snapshot/report live bằng đúng serializer .NET: mặc định 730099 ký tự; Unicode đọc được 556799 ký tự (610695 byte UTF-8). Đối chiếu JSON sau serialize/parse xác nhận cả bundle và original evidence giữ nguyên toàn bộ giá trị. Đây là phép tái dựng cục bộ theo code production, không phải bản bắt dữ liệu mạng. Kết quả model live chứng minh call checker đã hoàn tất cho ca này.

Phiên thử đóng với exit code 0. Bản sao auth.json đã xóa; hash AGENTS.md, config.toml, auth.json gốc không đổi. Không thực hiện sửa canon hoặc nguồn hiện hành.

## Evidence local và giới hạn

Các artifact local trong `.FthHost/obj/`: `checker-size-fix-live-civil-snapshot.json`, `checker-size-fix-live-ui-evidence.json`, `checker-size-fix-meta-ui-evidence.json`, `checker-size-fix-wire-measurement.json`, `checker-size-fix-live-summary.json`, `checker-size-fix-live-launch.json`.

Assembly đã test: `bin/CheckerSizeFix/net10.0-windows/FthHost.dll`, SHA-256 `38cf8dec4d7877b0a951b9bdcb1a3e93cbb46df5471f0a8bf702eb011b7a930e`. Cửa sổ bản cũ không tự chuyển sang bản này.

Giới hạn 2 triệu ký tự là bảo vệ tài nguyên của Host, không phải cam kết mọi provider/model đều chứa được từng đó ngữ cảnh. Gói vượt mức, lỗi API hoặc timeout vẫn INCONCLUSIVE; không cắt evidence và không suy thành PASS. Ca live này xác nhận lớp execution và meta-audit, không chứng minh semantic correctness hoặc mọi kích thước/corpus đều đã được test.

Chỉ commit local các thay đổi đã kiểm chứng. Không push remote.
