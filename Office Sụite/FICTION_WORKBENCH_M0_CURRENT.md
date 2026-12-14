# Fiction/Worldbuilding Workbench — M0 · 2026-12-13

**R1 LOCAL REPAIR SUPPORTED** trong phạm vi B01/B02/B08 và B05. Đã hoàn tất 20 lượt. R1 chỉ là thử nghiệm.

- SHA-256 của `R1_ECONOMY.boundary.txt` là `7628F82D59453E87E864DA9A614EACDCAAFE15972889C45F7530FFC88C4C3A53`.
- ECONOMY chọn thừa 0/15 (A0 3, A2 15), B05 đạt 5/5. Đủ 40/40 lựa chọn bắt buộc và 100% phụ thuộc cuối. MORTALITY chọn thừa ở B02 tăng từ 4 lên 5 so với A0. Xem `R1_ECONOMY.metrics.json`.
- Giữ `SOL_V1_PRIMARY_BASELINE`. H1 được hỗ trợ trong phạm vi đã thử. H2 = PARTIAL. M0-C = BLOCKED.
- **R1 FULL-DATASET MIXED**. 55 lượt mới so với 55 lượt A0 lưu sẵn. ECONOMY thừa 3→0/50, B05 giữ 5/5. Ngoài tập con cũ cả hai đều 0/35 nên chưa chứng minh được mức giảm ở đó. Recall và độ phủ giữ 100%, precision 79,86%→83,21%, tổng chọn thừa 29→23. ACTOR_RECEPTION 13→8, MORTALITY 4→5, UNDIE 8→10 lần thừa. Xem `R1_ECONOMY_FULL.metrics.json`. Chưa đưa R1 vào nguồn chuẩn, giữ A0, H2 PARTIAL, M0-C BLOCKED. Dừng trước R2.
- **Cục A PASS trong phạm vi thử 2026-12-13**. Chạy `dotnet run --project .FthHost`. WPF .NET 10 dùng Codex CLI 0.173.0 app-server stdio, ChatGPT, thread chỉ đọc. Canon trong phiên, Apply theo vùng chọn, xem trước rồi C# kiểm tra lại Git và SHA-256 trước khi ghi. Một tệp UTF-8 `NN_*_CURRENT.md` (00–89) tại root mỗi lần.
- Build WPF và M0A đạt. `--test` đạt A–H. `--smoke` mở WPF, nhận diện FTH thật, dùng bản sao Git không checkout trong obj cho lore thử, nhận 8 model, chat và chuẩn bị hai bản sửa bằng gpt-6.2-sol/low. Từ chối giữ canon và nguồn, chấp nhận ghi đúng byte. Hai chế độ thử gọi trực tiếp các hàm giao diện, cần đường dẫn FTH cục bộ của máy này. Không kiểm chứng tuân thủ ngữ nghĩa FTH. Không còn blocker trong lát cắt đã thử.

## A2 · 2026-12-14 · PASS trong phạm vi frontend

- Chạy `dotnet run --project .FthHost`. WPF dùng AvalonEdit 6.3.1.120 cho nhiều tab, số dòng, tìm/thay và hoàn tác. Cây nguồn mở tài liệu tham khảo chỉ đọc. Phạm vi ghi lore giữ như Cục A. Kiểm tra Git và SHA-256 trước khi lưu, đề xuất và duyệt. Chat mới giữ canon. Đổi workspace xóa trạng thái phiên.
- Build và A–H cùng kiểm thử phiên đạt. Smoke WPF qua hàm giao diện trên lore tạm trong obj với `gpt-6.1-sol / low` đạt hai lượt chat, sửa nháp, nhận canon, xem diff, từ chối, đề xuất lại, ghi đúng byte và kết nối lại. Kiểm tra trực tiếp cửa sổ hai tab và lưu khi đóng qua hộp thoại. Chưa thao tác thủ công từng bước của toàn luồng.
- Chỉ giữ phiên trong bộ nhớ, mỗi lần duyệt một vùng, không tự gộp thay đổi ngoài ứng dụng. A3 chưa bắt đầu. Không tích hợp Router hay Anti-Drift. Trạng thái Cục B giữ nguyên.

## A2R · 2026-12-14 · PASS trong phạm vi frontend đã kiểm tra

- Một ứng dụng WPF .NET 10. Tách điều hướng, tài liệu, Markdown, chat, duyệt sửa và thiết lập. Giữ AvalonEdit 6.3.1.120, thêm Markdig 1.6.0 để đọc Markdown và DiffPlex 1.9.0 để so sánh theo dòng. Có tìm tệp và văn bản, mục lục, xem chia đôi, nhiều chat, phản hồi dần, lịch sử canon trong phiên, tạo lại đề xuất, so sánh khi tệp đổi và khôi phục tab. Thiết lập ở LocalAppData, không lưu canon hay hội thoại.
- Build sạch, A–H và kiểm thử bổ sung đạt. Đã thao tác trực tiếp trên lore tạm qua các lần chạy, gồm bốn tab, tìm/thay, xem trước, tìm toàn workspace, chat gpt-6.1-sol/low, chọn đoạn vào nháp, nhận canon, từ chối, tạo lại, duyệt ghi, kiểm SHA-256, so sánh ngoài ứng dụng, hủy đóng tab chưa lưu, đổi giao diện và khởi động lại. Đã sửa và thử lại lỗi Enter trong ô tìm làm thay vùng chọn.
- Một lần chuẩn bị bản sửa hết hạn 4 phút, nguồn giữ nguyên. Chạy lại `--smoke` cùng gpt-6.1-sol/low đạt hai lượt chat (16 delta), chuyển chat, từ chối, tạo lại, ghi đúng byte và kết nối lại. Chưa xác định nguyên nhân lần hết hạn.
- Tìm toàn workspace đọc bản trên đĩa. Chat và canon chỉ giữ trong phiên. Khi Git không khả dụng, tài liệu chỉ đọc. Phạm vi ghi không đổi. A3 và tích hợp ngữ nghĩa chưa bắt đầu. Cục B giữ nguyên.

## Cục B · 2026-12-14 · H2 PARTIAL · M0-C STILL BLOCKED

- R2_ACTOR LOCAL SUPPORTED (B01/B02/B04/B07, 20 lượt). ACTOR thừa 10→0, B04 giữ 5/5. R2_ACTOR_FULL CONFIRMED (55 lượt mới). ACTOR thừa 13→0, bắt buộc 10/10. Tổng thừa 29→13, precision 79,86%→89,76%, đủ 80/80 và độ phủ cuối 100%. Xem R2_ACTOR.metrics.json và R2_ACTOR_FULL.metrics.json cùng các tệp khóa. Không đưa R2 vào nguồn chuẩn. Giữ A0. R1 toàn tập vẫn MIXED.
- B02 chiếm 12/13 lượt chọn thừa của R2 toàn tập. MORTALITY thừa 5/5 ngay cả với A4. Chưa tách được cách hiểu câu hỏi về mức chú ý khỏi ảnh hưởng của bối cảnh cứu người. Dừng ở giới hạn dữ liệu. Không thử R3, UNDIE riêng hay tổ hợp. Cần đối chứng độc lập cho B01/B02 trước khi xét lại H2. Không chạy M0-C.

## B2 · 2026-12-14 · H2 PARTIAL · M0-C BLOCKED

- HYP-D được hỗ trợ. B02 để ngỏ vai trò cơ hội cứu và quan hệ AF–RF trong mức chú ý. NEXT STEP = ORACLE / DATASET REPAIR JUSTIFIED. Giữ nguyên oracle cũ.
- V1 có 18/50 phản hồi sau lỗi truyền tải, gồm 13 lượt HARD và 5 lượt CONTESTED. F→M/E/I đổi đúng mục tiêu 2/2 mỗi cặp, F→U 1/1 kèm ba lựa chọn thừa. MCA thiếu 5/6 ở F/FM/FE. N1 dao động UNDIE. Chưa tách A/B, chưa đủ chứng cứ cho C hoặc giới hạn chung E. Xem MATERIALITY_AUDIT.md và MATERIALITY_CONTRASTS.metrics.json.

## B3 · 2026-12-14 · MATERIALITY_V2

B02 lịch sử còn mơ hồ về MORTALITY và institutional_interface_material. Giữ nguyên nhãn cũ. Bộ độc lập qua rà soát thiết kế, 10 HARD, 0 CONTESTED. SHA-256 của MATERIALITY_V2_FIXTURES.json là `75F3EA35BD480BA0A83C4588D1EE0FA3883E674AE3F57EEC6A3D9AB9E79F9F40` và của MATERIALITY_V2_ORACLE.json là `174E750270CC739BB51997AFBC0AA25C1D89643A348514DE119AA0582379E740`.

Sol V1 EXPERIMENT INCOMPLETE, 20/50 phản hồi. Đúng mục tiêu 7/7 cặp đủ dữ liệu, đúng toàn bộ nhãn 5/7, diễn đạt lại nhất quán 4/4. Không chọn thừa trực tiếp. Cờ thể chế thừa trong 2/2 lượt UNDIE-POS dẫn đến nạp WIL. Chỉ có một cặp MORT hoàn chỉnh. Chưa đủ kết luận lỗi phân biệt còn tồn tại hay đã hết. Không chạy R2. H2 REMAINS PARTIAL. M0-C BLOCKED. Xem MATERIALITY_V2.metrics.json và MATERIALITY_V2_AUDIT.md.

## B4 · 2026-12-14 · MATERIALITY_V2 COMPLETE · H2 PARTIAL · M0-C STILL BLOCKED

- Sol V1 đạt 50/50 (giữ 20, thêm 30, không thử lại ở B4). Recall trực tiếp 35/35, precision 41/41, thừa 0, phủ sau mở rộng 45/45. Cặp mục tiêu 20/20, toàn nhãn 15/20, diễn đạt lại 10/10, ổn định 9/10 ca. Cờ TP/FP/TN/FN = 20/5/275/0, đúng 98,33%, cân bằng 99,11%.
- B02 có thể đã phóng đại lỗi chọn trực tiếp (hỗ trợ một phần). MORT đạt 5/5 cặp rõ thao tác. Mẫu B tại UNDIE-POS, chọn đúng UNDIE nhưng cờ thể chế thừa 5/5 làm nạp thêm WIL, tổng 55 thay vì 50 nếu giữ lựa chọn trực tiếp và dùng cờ oracle. Chưa phân biệt được ảnh hưởng của nhánh nghề với quy tắc truy cập nói chung. CONDITIONAL APPLICABILITY EVIDENCE STOP. Tập nạp thay đổi có hệ thống nên chưa đủ điều kiện cho M0-C dựa trên định tuyến tự động. Xem MATERIALITY_V2_B4.metrics.json và MATERIALITY_V2_B4.transport.jsonl. Metrics B3 ứng với 20 dòng đầu.

## B5 · 2026-12-14 · E — INSUFFICIENT EVIDENCE

CONDITIONAL_APPLICABILITY_V1, 5 HARD, Sol V1 25/25. SHA-256 fixtures `029CCE7CC82C17E143CD61609815D5557E7ABF8FDA60E47030AED8A08E9D50D7`, oracle `1C6DCA67F4FD7FC52F4A7CFB1C34D9F88AAC5508F86C0408C9564451CB6C1ED6`, khóa `9357D9E746BB9FCABE7250B7728BFD6D468AEE6032FB70BCD292ACEBDF672C5E`.

Cờ thể chế TRUE theo C1–C5 là 1/5, 5/5, 0/5, 0/5, 5/5. Chỉ C1 vòng 3 nạp thừa WIL qua cờ. Chưa đủ xác nhận A, không thấy mẫu B hay giới hạn chung D, kiểm toán không ủng hộ C. UNDIE cũng bật 7/10 ở nghề du lịch. H2 PARTIAL, M0-C STILL BLOCKED. Mốc bằng chứng tiếp theo là tách phạm vi quy tắc và điểm dừng của UNDIE-POS lịch sử trước khi xét sửa điều kiện. Chưa thực hiện.

## FTHkey · 2026-12-14 · PARTIAL về nghiệm thu tổng

- Đã triển khai Solution A: FTHkey built-in theo từng AvalonEdit lore editor, tự hoạt động khi writable + focused. Baseline hỗ trợ: external Vietnamese OFF trước phiên; không có mode switch FTHkey, global hook hoặc điều khiển EVKey. Case B external Vietnamese ON không được bảo đảm.
- Composer thuần có aa/ee/oo/dd, aw/ow/uw, năm dấu, thay dấu/modifier, qu/gi và nhóm nguyên âm; sáu ví dụ bắt buộc đạt. w đứng riêng giữ nguyên. Phục hồi literal bằng lặp phím: ass → as, aaa → aa, aww → aw; ví dụ worrkspace → workspace, Windowws → Windows. Chuỗi trùng Telex theo Telex; không tự khôi phục tiếng Anh, không spelling/dictionary/language detector.
- Controller dùng TextArea.TextEntering; tắt EnableImeSupport và InputMethod.IsInputMethodEnabled tại TextArea. Reset khi navigation, selection/focus/tab, reload, mutation ngoài, undo/redo và paste. Paste bypass composer; read-only và các ô khác không nhận controller. Giữ Review invalidation hiện có; không thay writable policy hoặc persistence. Selection chữ thường hỗ trợ composition; rectangular selection và overstrike dùng AvalonEdit native, không compose.
- Build cuối đạt, 0 warning/error. --test đạt 88 ca composer và tích hợp WPF (focus, selection, navigation, tab, reload, paste, undo/redo, read-only, Review), cùng regression Host A–H và kiểm thử settings/search/documents/save/stale/chat/canon/diff/workspace. Log: .FthHost/obj/test.log. Restore dùng package cache sẵn có; không đổi dependency.
- Probe desktop bằng --fthkey-probe trên editor thử độc lập dùng cùng AvalonEdit/controller: sau khi người dùng xác nhận external OFF, 28 phím tạo 28 PreviewKeyDown/KeyDown/PreviewTextInput/TextEntering và 28 Document.Changed; TextEntered chỉ xuất hiện cho input native không bị handled. Không chèn đôi/mất ký tự. Log opt-in: .FthHost/obj/FTHkey-probe/input.log. Lượt trước khi external OFF có can thiệp xóa/chèn, không tính là baseline pass.
- Smoke bằng phím thực tế trên editor thử đạt các câu tiếng Việt/English và README.md, snake_case, PascalCase, đường dẫn; dùng repeated-key recovery cho xung đột Telex. Undo/redo usable. Ngoài FTH, aa giữ aa trong ô tìm Explorer; quay lại editor, aa → â tự động. Không cần custom undo. Đây không phải smoke ghi lore đầy đủ trong cửa sổ Host thật.
- Blocker môi trường: Host chạy dưới Sheeplark gặp Git dubious ownership do repository thuộc CodexSandboxOnline, nên giữ read-only; không sửa safe.directory. --smoke live đã qua phần local nhưng dừng vì “Cần đăng nhập Codex bằng ChatGPT. Kết nối lại để mở phiên mới.” (.FthHost/obj/smoke.log); chưa xác minh lại chat/Apply qua kết nối live. Vì vậy chưa tuyên bố toàn bộ acceptance PASS.
- Tại mốc nghiệm thu implementation: chưa stage/commit/push. A3 = NOT STARTED. Không chạy B6 hoặc experiment Anti-Drift; trạng thái Cục B giữ nguyên.
