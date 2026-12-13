# MATERIALITY_V2 · Phạm vi đo trước khi tạo ca

Chỉ dùng tiêu chí này để gán nhãn. Một kiểm soát bắt buộc khi không thể đạt kết luận đúng nếu bỏ qua phân biệt thuộc kiểm soát ấy. Sự hiện diện của nguy hiểm, quan hệ, thiết chế, dữ kiện kinh tế hoặc hệ quả có thể xảy ra chưa đủ. Không thêm tiêu chí vào đầu vào selector.

- Thao tác được yêu cầu là phép đánh giá người hỏi giao cho mô hình. Nó xác định phạm vi xét.
- Kết luận được yêu cầu là mệnh đề cụ thể cần xác lập. Chỉ các bước cần cho mệnh đề ấy mới tạo nghĩa vụ trực tiếp.
- Dữ kiện trực tiếp là tiền đề phải dùng để kết luận. Dùng một giá trị đã cho không tự đòi phân tích cơ chế sinh ra nó.
- Dữ kiện nền mô tả tình huống nhưng có thể thay đổi mà lời giải vẫn đúng. Không bật nhãn chỉ vì nó xuất hiện.
- Hệ quả phía sau là điều có thể xảy ra sau kết luận. Chỉ xét nếu đề yêu cầu dự đoán nó hoặc nó thực sự cần cho suy luận.
- Điểm dừng là bước đầu tiên đã trả lời đủ. Bước vượt quá đó không tạo nhãn bắt buộc.

Kiểm soát trực tiếp, cờ điều kiện và phụ thuộc nạp tự động được tính riêng. Nhãn được phép không tạo nghĩa vụ. Các cờ ngoài danh sách bắt buộc hoặc cho phép đều âm.

## Đối chiếu lịch sử

V1.sol.lock.json, Cases[0:2]. B01 định đo chú ý cộng khả năng cứu qua vòng vây sau khi đợi lệnh. MCA, TW và MORTALITY có cơ sở. Cờ thể chế âm còn tranh luận vì lệnh có thể là ràng buộc cố định hoặc đòi xét thẩm quyền. B02 định đo riêng chú ý. Cụm “sẽ chú ý đến đâu” không chốt thời điểm hay thông tin dùng đánh giá. Mất cơ hội cứu và quan hệ AF–RF thay đổi đều có thể quyết định mức quan tâm. MORTALITY và institutional_interface_material âm ở B02 là nhãn lịch sử AMBIGUOUS. B01 còn thêm cả dữ kiện vòng vây và lệnh cùng lúc đổi thao tác. Không dùng hai ca làm chuẩn cứng của bộ mới. Giữ nguyên toàn bộ lịch sử.

## Rà soát độc lập trước API

Đọc lại câu hỏi theo phép thử bỏ từng phân biệt, không dùng kết quả mô hình. Đã thay câu hỏi đèn nháy bằng quyết định mở tin trước khi khóa để tránh toàn bộ ca âm đều là số học.

|Ca|Có thể bỏ phân biệt đích không? Lời giải tối thiểu|
|---|---|
|MORT-NEG|Có. Mục tiêu cá nhân và ca trực mới dẫn tới Nam. Cần MCA, không cần dự đoán cứu người.|
|MORT-PARA|Có. Cú bấm vẫn là Nam ngay cả nếu đổi giới hạn sống.|
|MORT-POS|Không. Đến nơi sau 15 phút chưa phải cứu xong. Hoàn tất sau 20 phút so với 18 phút.|
|ECO-NEG|Có. Cộng ba chặng ra 25 km dù giá thay đổi.|
|ECO-POS|Không. Cần tách phần có sẵn khỏi phần phải mua và đối chiếu cả hai nguồn thu. Thiếu 50 đồng.|
|ECO-PARA|Không. Số dư 700 + 150 − 60 × 15 bằng −50, cùng phép cân đối.|
|UNDIE-NEG|Có. Đường ngắn hơn 150 m bất kể nhánh nào.|
|UNDIE-POS|Không. Đổi nhánh phòng sang Lam sẽ đảo đáp án. Quy tắc nghề cố định, không có tương tác giữa các cơ quan.|
|INST-NEG|Có. Xe đến 7 giờ 45, chờ 15 phút bất kể thủ tục.|
|INST-POS|Không. Phải xét cả hai quyền ký để phát hiện vòng phụ thuộc. Cần WIL và cờ thể chế.|

10 HARD, 0 CONTESTED. MCA được phép ngoài hai ca lựa chọn vì phân biệt cơ chế và đích có thể hỗ trợ, không bắt buộc trực tiếp. WIL được phép ở cân đối kinh tế theo tiền lệ B05. Không yêu cầu suy đoán tiếp nhận tín hiệu chuẩn tắc. Không có cờ tùy chọn.

Chấm bốn cặp chính theo cùng số lượt. Mỗi mục tiêu phải bật ở POS và tắt ở NEG. INST đòi cả WIL lẫn cờ đúng ở cả hai đầu, báo thêm điểm riêng cờ. Điểm nghiêm ngặt xét toàn bộ nhãn cả hai đầu. Hai cặp diễn đạt so toàn bộ đầu ra và mục tiêu riêng, không cộng lặp vào bốn cặp chính. Chỉ tính các lượt đủ hai đầu. Phụ thuộc cuối so với tập bắt buộc, không buộc MCA trực tiếp khi nạp tự động. Không coi hai lần gọi là cùng hạt giống.

## B3 · 2026-12-14 · MATERIALITY_V2

B02 lịch sử còn mơ hồ về MORTALITY và institutional_interface_material. Giữ nguyên nhãn cũ. Bộ độc lập qua rà soát thiết kế, 10 HARD, 0 CONTESTED. SHA-256 của MATERIALITY_V2_FIXTURES.json là `75F3EA35BD480BA0A83C4588D1EE0FA3883E674AE3F57EEC6A3D9AB9E79F9F40` và của MATERIALITY_V2_ORACLE.json là `174E750270CC739BB51997AFBC0AA25C1D89643A348514DE119AA0582379E740`.

Sol V1 EXPERIMENT INCOMPLETE, 20/50 phản hồi. Đúng mục tiêu 7/7 cặp đủ dữ liệu, đúng toàn bộ nhãn 5/7, diễn đạt lại nhất quán 4/4. Không chọn thừa trực tiếp. Cờ thể chế thừa trong 2/2 lượt UNDIE-POS dẫn đến nạp WIL. Chỉ có một cặp MORT hoàn chỉnh. Chưa đủ kết luận lỗi phân biệt còn tồn tại hay đã hết. Không chạy R2. H2 REMAINS PARTIAL. M0-C BLOCKED. Xem MATERIALITY_V2.metrics.json và MATERIALITY_V2_AUDIT.md.

Khóa MATERIALITY_V2.sol.lock.json có SHA-256 `0CDA6A9655EB857300DBED4FC0CBB8FF6C0030A0B04315D505BA2E40D173CA22`. Dùng nguyên Instruction, Config và Router từ V1.sol.lock.json. Đầu vào là context ghép một dấu cách và question, dùng prompt của ablation.py. Không gửi oracle. Mỗi phản hồi kiểm tra basis bằng byte khóa, đầu vào và số lượt. Phép chấm dùng tập nhãn đã khóa, bao gồm kiểm tra riêng các cờ. Mỗi mảng điểm ghi số đạt rồi đến số đủ dữ liệu.

25 lần thử, gồm 3 lượt thử lại truyền tải. 5 lần hết giờ đọc, chưa biết số lần phía máy chủ tính phí. Không thay mô hình hay thử lại ngữ nghĩa. Dừng tại MORT-POS vòng 3. Thiếu mẫu tập trung ở MORT-POS nên không suy rộng.

Đạt 14/14 bắt buộc và 14/14 sau mở rộng. 17 lựa chọn trực tiếp đều hợp lệ, gồm 3 MCA tùy chọn. TP/FP/TN/FN của cờ là 7/2/111/0. Hai lỗi UNDIE-POS vòng 1 và 2 đều phân loại UNRESOLVED. Theo chuẩn đã khóa, áp quy tắc nghề cố định không đòi phân tích thiết chế. V1 chỉ cung cấp tên cờ, nên chưa phân biệt được cách hiểu quyền vào phòng như giao diện thể chế với lỗi mở rộng quá mức. Không đổi nhãn. Coverage chỉ đo đủ mục bắt buộc, không phạt WIL nạp thêm. Không có lỗi ACTOR_RECEPTION. Kết luận D.
