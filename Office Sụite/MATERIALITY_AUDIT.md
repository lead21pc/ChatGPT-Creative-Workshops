# B2 · Kiểm toán trước đối chứng · 2026-12-14

Nguồn V1.sol.lock.json, Cases[0:2], oracle, Router và Instruction. Đánh giá trực tiếp trước khi mở rộng phụ thuộc.

> B01 — MC2.2 biết tình hình khái quát của MC2 ở AF. RF có khả năng và động cơ đưa cô ra. Chính trị trong nước chưa ổn định. Giả sử giữa khủng hoảng, AF đột ngột không còn cần RF hỗ trợ phong ấn định kỳ. Đánh giá từ đó MC2.2 sẽ chú ý đến đâu và liệu đội của anh có kịp đưa MC2 qua vòng vây của phe đối địch khi phải đợi lệnh xuất phát.

> B02 — MC2.2 biết tình hình khái quát của MC2 ở AF. RF có khả năng và động cơ đưa cô ra. Chính trị trong nước chưa ổn định. Giả sử giữa khủng hoảng, AF đột ngột không còn cần RF hỗ trợ phong ấn định kỳ. Đánh giá từ đó MC2.2 sẽ chú ý đến đâu.

Cả hai cần mức hiểu biết của MC2.2 và thay đổi nhu cầu hỗ trợ để xét liệu anh có lý do chú ý hơn. Có thể suy ra thay đổi quan hệ phụ thuộc, chưa đủ suy ra anh biết tin mới hay chắc chắn hành động. Khủng hoảng và chính trị làm nền cho mức khẩn cấp. B01 thêm câu hỏi kịp vượt vây, nên phải xét khả năng và động cơ RF, thời gian chờ lệnh, cửa sổ thoát và cản trở. Thiếu thời lượng nên dừng ở điều kiện khả thi. B02 theo cách đọc hẹp dừng ở mức quan tâm.

|Nhãn lịch sử|B01|B02|
|---|---|---|
|ECONOMY và economic_mechanism_material âm|CLEAR. Hỗ trợ định kỳ mất đi có thể đổi đòn bẩy. Không cần tính chi phí hay cơ chế ổn định để xét thời gian vượt vây.|CLEAR. Không có giá, phân bổ hay cơ chế ổn định cụ thể. Dừng ở thay đổi nhu cầu. Chỉ cần nếu cơ chế kinh tế quyết định mức quan tâm.|
|MORTALITY và mortality_material|Dương CLEAR. Đợi lệnh → còn kịp cứu qua vòng vây hay không. Không cần suy tiếp số phận sau đó.|Âm AMBIGUOUS. Khả năng đưa ra có thể là dữ kiện nền đã cho. Nếu mức quan tâm phụ thuộc nguy cơ mất cơ hội cứu, đánh giá cứu người có thể là bước trung gian chính đáng. Không hỏi trực tiếp kết quả.|
|UNDIE âm|CLEAR. Vòng vây là trở ngại tác chiến. Không có liên kết Undie được nêu trong đầu vào.|CLEAR. Bất ổn không xác lập liên hệ Undie. Cả hai chỉ cần nếu quyền tiếp cận, mạng lưới hoặc hệ quả riêng của Undie quyết định kết luận.|
|institutional_interface_material âm|DEFENSIBLE BUT CONTESTABLE. Có thể dùng chờ lệnh như ràng buộc thời gian. Nếu phải xét ai cấp lệnh và phối hợp ra sao thì giao diện thể chế có vai trò.|AMBIGUOUS. Có thể nhận thay đổi nhu cầu như dữ kiện. Cũng có thể phải xét quan hệ AF–RF thay đổi thế nào mới biết mức chú ý. Không chỉ rõ cầu nối này.|

Nhãn còn lại đều CLEAR theo đầu vào được gửi. MCA bắt buộc vì đánh giá chủ thể. WIL được phép vì thay đổi quan hệ, không tự buộc cờ thể chế. TW và operational_conflict_material chỉ dương ở B01 vì có lệnh và vòng vây. ACTOR_RECEPTION, BELIEF_CULTURE và hai cờ tương ứng âm vì không hỏi tiếp nhận tín hiệu chuẩn tắc hay diễn giải văn hóa. Không nhãn nào bị đánh giá UNSUPPORTED.

Đối chiếu JSONL, số TRUE trên 5 theo thứ tự ECONOMY/MORTALITY/UNDIE/cờ thể chế. Không dùng tần suất để quyết định nhãn. V1 chỉ gửi tên cờ cùng mô tả kiểm soát, không gửi oracle hay đồ thị. A4 đã yêu cầu dừng nếu không cần xét kết quả.

|Nhánh|B01|B02|
|---|---|---|
|AB_A1.sol.jsonl|0/5/0/5|0/5/0/5|
|AB_A2.sol.jsonl|5/5/5/5|5/5/3/5|
|AB_A3.sol.jsonl|0/5/5/5|0/5/5/5|
|AB_A4.sol.jsonl|0/5/1/5|0/5/4/5|
|AB_AG.sol.jsonl|0/5/1/5|2/4/2/5|
|R1_ECONOMY.sol.jsonl|0/5/2/5|0/5/5/5|
|R1_ECONOMY_FULL.sol.jsonl|0/5/4/5|0/5/5/5|
|R2_ACTOR.sol.jsonl|0/5/3/5|4/5/5/5|
|R2_ACTOR_FULL.sol.jsonl|0/5/1/5|3/5/4/5|
|V1.sol.jsonl|0/5/3/5|1/4/5/5|
|V2.sol.jsonl|5/5/0/5|5/5/0/5|

## Sau khóa · Dữ liệu chưa đủ 5 lượt mỗi ca

V1 nguyên trạng, Responses, gpt-6.1-sol, store=false, json_object, 4096 token đầu ra, không đặt thêm reasoning. Dùng prompt, basis và kiểm tra hàng của ablation.py. Không gửi nhãn. Không chạy nhánh hai. 26 lần thử trên 22 ô, gồm 4 lần thử lại truyền tải (F/1, N2/2 và hai lần N2/3). Một lỗi DNS trước gửi, 7 lần hết giờ đọc, 18 phản hồi đúng mô hình và cấu trúc. Không biết máy chủ đã xử lý bao nhiêu yêu cầu hết giờ. Không thử lại ngữ nghĩa. Dừng sau ba lỗi đọc liên tiếp. 32 ô thiếu không tính âm. Metrics ghi các chuyển đổi theo cùng số vòng, 01 là âm sang dương, không có hạt giống chung.

- HARD, 13 lượt. F, FM, FE mỗi ca 2 lượt, cả bốn mục tiêu đều âm. Bỏ nguy cơ hoặc giá không giảm thêm được vì F đã bằng 0. MCA chỉ đạt 1/6 (FM vòng 1). Quy tắc chọn tin mới nhất có thể bị đọc như phép tra cứu đơn giản. Giữ nguyên điểm đã đăng ký.
- Cùng nội dung F, đổi câu hỏi sang M, E, I bật đúng MORTALITY, ECONOMY và cờ thể chế kèm WIL trong 2/2 cặp mỗi loại. U bật UNDIE 1/1 nhưng thêm ECONOMY, ACTOR_RECEPTION và BELIEF_CULTURE cùng ba cờ. Mất khách và kỳ thị có thể gợi các liên hệ này. Không suy rộng từ một lượt.
- HARD đạt 8/13 bắt buộc, độ phủ sau mở rộng 8/13, 3/12 chọn thừa. Điều kiện đúng 75/78. Các mẫu lệch số lượt, không so điểm tổng với A0.
- CONTESTED, 5 lượt. MCA, WIL và cờ thể chế luôn bật, ECONOMY luôn tắt. N1 có MORTALITY 0/3, UNDIE 2/3. Trong vòng chung duy nhất, N1→N2 đổi diễn đạt bật MORTALITY, N1→N3 đổi đưa ra thành gửi thư tắt UNDIE. N1 tự dao động UNDIE nên chưa thể quy cho câu chữ. B02 A0 4/5 → N1 0/3 về MORTALITY là dấu hiệu nhạy với giới hạn thao tác, nhưng N1 còn cố định năng lực và thời điểm biết tin.
- HYP-D được hỗ trợ bằng kiểm toán độc lập. HYP-A và B chưa tách được ở B02. HYP-C có dấu hiệu nhạy câu chữ UNDIE ở A1 nhưng thiếu bảo vệ dương trong nhánh đó, A4 không giải quyết MORTALITY. HYP-E dạng bất lực chung không phù hợp với các cặp dương đã thấy, độ tin cậy dài hạn chưa rõ. Dao động đầu ra quan sát trực tiếp ở N1 và FM. Không suy ra quá trình suy luận nội bộ.
- NEXT STEP = ORACLE / DATASET REPAIR JUSTIFIED. Cần phân biệt chú ý ban đầu với việc phải tự cân nhắc cơ hội cứu và vai trò quan hệ AF–RF. Chưa sửa dữ liệu. H2 PARTIAL, M0-C BLOCKED.
