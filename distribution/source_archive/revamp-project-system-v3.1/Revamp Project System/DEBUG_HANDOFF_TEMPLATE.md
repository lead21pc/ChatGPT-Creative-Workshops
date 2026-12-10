# Bàn giao debug — [vấn đề cần tiếp tục chẩn đoán]

Dùng cho lỗi kỹ thuật còn tồn tại sau nhiều lần sửa. Điền trạng thái có chứng cứ vào các trường dưới đây; bỏ hướng dẫn điền và phần tùy chọn không cần thiết. Dữ kiện cần thiết nhưng chưa biết ghi UNKNOWN; kiểm tra chưa chạy ghi NOT RUN. Không bịa dữ kiện để hoàn thiện mẫu.

Chỉ giữ những lần sửa mà việc bỏ qua có thể làm lặp cách sửa thất bại, nhầm lỗi gốc với hồi quy hoặc hiểu sai chẩn đoán hiện tại. Dẫn tới lịch sử nguồn để xem mã/diff đầy đủ và log/kết quả kiểm thử để xem bằng chứng gốc. Bàn giao này giữ quan hệ chẩn đoán; công việc chung ngoài vụ debug có thể dẫn tới bàn giao workstream riêng nếu có.

Giữ bốn nguyên tắc khi điền:

- Giữ nguồn gốc quan sát. Bằng chứng mới có thể sửa cách diễn giải nhưng không âm thầm viết lại báo cáo gốc như thể quan sát đó chưa từng được ghi nhận.
- Thứ tự sau bản sửa không tự chứng minh quan hệ nhân quả; một bản sửa thất bại không tự bác bỏ giả thuyết đứng sau nó.
- Kết quả được xác minh chỉ áp dụng cho hành vi, điều kiện và mức chứng cứ đã kiểm. Áp bản sửa, build thành công hoặc hết một triệu chứng không chứng minh đã khôi phục toàn bộ hành vi.
- Bàn giao ghi trạng thái và giới hạn, không cấp quyền thực hiện bước tiếp theo. Yêu cầu hiện tại và các kiểm soát tại đích quyết định nhiệm vụ và quyền.

## 1. Đối tượng, phạm vi và nhiệm vụ tiếp nhận

- **Hệ thống/thành phần:** [đối tượng đang debug].
- **Phạm vi lỗi:** [hành vi thuộc vụ việc; phần loại trừ khi cần].
- **Nhiệm vụ tiếp nhận:** [việc được yêu cầu và đầu ra cần trả].
- **Quyền đã được cấp:** [hành động, phạm vi và nguồn cấp quyền; nếu chưa xác định, ghi rõ].

Chỉ thêm ID vụ debug khi cần dẫn chiếu ổn định; chỉ ghi ngày cập nhật khi biết. Không suy quyền sửa hoặc thực thi từ việc nhận tài liệu này.

## 2. Lỗi ban đầu và các mốc đối chiếu

- **Hành vi mong đợi:** [tiêu chí xác định đúng/sai].
- **Quan sát lỗi ban đầu:** [triệu chứng trước các lần sửa; phân biệt báo cáo được cung cấp với quan sát trực tiếp].
- **Điều kiện tái hiện đã biết:** [thao tác/đầu vào, nguồn/runtime và môi trường liên quan; điều chưa rõ].
- **Nguồn báo cáo/bằng chứng gốc:** [người hoặc công cụ quan sát, mốc nguồn/log/kết quả; ghi thời điểm nếu cần phân biệt].
- **Điều chỉnh cách diễn giải, nếu có:** [bằng chứng mới thay đổi kết luận nào; giữ nguyên nguồn gốc báo cáo].

**Mốc đối chiếu — chỉ điền khi có ý nghĩa so sánh; chưa biết ghi UNKNOWN:**

- **Mốc so sánh:** [revision/snapshot/trạng thái nguồn, runtime/cấu hình và lý do chọn]. Mốc này có thể đang lỗi.
- **Trạng thái gần nhất đã kiểm chứng hoạt động tốt:** [nguồn/runtime, hành vi và điều kiện đã kiểm, bằng chứng]. Không gọi mốc so sánh là tốt nếu chưa có chứng cứ; hai mốc không bắt buộc trùng nhau.

## 3. Trạng thái thực tế hiện tại

- **Nguồn hiện tại:** [revision/snapshot hoặc cách nhận diện đủ dùng; branch/commit chỉ khi áp dụng].
- **Thay đổi chưa commit/chưa lưu có liên quan:** [phạm vi và mốc patch/snapshot/bản sao nguồn/nội dung editor đã thu thập nếu có; không có thì ghi rõ].
- **Thứ thực sự đang chạy:** [chương trình/runtime/binary/build hoặc artifact; cách xác định].
- **Cấu hình/môi trường ảnh hưởng hành vi:** [chỉ các điều kiện có ý nghĩa chẩn đoán].
- **Triệu chứng hiện tại:** [hành vi, nguồn quan sát và bằng chứng gắn với trạng thái chạy này].
- **Quan hệ nguồn ↔ trạng thái thực chạy:** [đã xác nhận khớp, đã xác nhận khác hoặc chưa xác định; căn cứ và phần chưa biết].

Commit chứa bản sửa không tự là nguồn đã tạo quan sát runtime; thời gian gần nhau không đủ xác nhận chúng khớp. Khi bằng chứng hiện tại mâu thuẫn bàn giao cũ, chỉ rõ mệnh đề bị ảnh hưởng và giữ quan sát cũ cùng điều kiện của nó.

Nếu lịch sử nguồn không giữ được thay đổi, dùng mốc bằng chứng sẵn có phù hợp. Nếu không thể tái dựng chính xác, ghi rõ phần thiếu; không gán sang commit gần nhất. Nội dung chưa lưu, nguồn đã build và nguồn đã chạy phải được phân biệt trừ khi có bằng chứng nối chúng. Việc điền mẫu không yêu cầu tạo commit hoặc snapshot.

## 4. Những lần sửa còn ý nghĩa chẩn đoán

Lặp khối dưới đây cho từng lần sửa cần giữ. Chỉ giữ thứ tự khi nó thay đổi cách hiểu chẩn đoán: trạng thái trước/sau sửa, quan sát sau thay đổi nào, thay cấu hình/runtime, hoàn tác, sửa chồng hoặc phân nhánh. Không ép các nhánh thành chuỗi tuyến tính; nếu quan hệ chưa biết, ghi UNKNOWN.

Bỏ trao đổi lặp lại, commit không liên quan, quan sát cũ không còn hệ quả và đường thử không còn nguy cơ bị lặp/hiểu sai. Không cần thời gian chính xác khi quan hệ trước/sau đã đủ.

### Lần sửa [ID cục bộ hoặc tên đủ phân biệt]

- **Trạng thái trước sửa:** [nguồn/runtime/cấu hình liên quan; dẫn tới lần trước nếu đủ, ghi rõ nhánh/hoàn tác khi có].
- **Giả thuyết và tác động dự kiến:** [cơ chế nghi ngờ; bản sửa dự kiến thay đổi hành vi nào].
- **Thay đổi và mốc nguồn:** [mô tả ngắn; commit, diff range, patch, snapshot, file/path, revision hoặc artifact đủ tái dựng thay đổi; thiếu mốc thì nêu giới hạn]. Không chép diff lớn mặc định.
- **Kiểm tra và quan sát:** [đã kiểm gì và kết quả; runtime/build thực chạy, cấu hình/đầu vào; người hoặc công cụ quan sát; hành vi ghi nhận; dẫn bằng chứng gốc]. Tách báo cáo người dùng/người vận hành, log, phép dò tự động hoặc nguồn thực thi khác khỏi suy luận của người viết. Kiểm tra chưa chạy ghi NOT RUN; không biết đã chạy hay chưa ghi UNKNOWN. Chỉ dẫn tới mục 3 hoặc lần khác khi đúng cùng trạng thái đã xác định.
- **Hệ quả chẩn đoán:** [kết quả hỗ trợ hay phản bác điều gì, chưa phân định được điều gì và giới hạn]. Với giả thuyết liên quan, ghi có chứng cứ hỗ trợ, chưa đủ chứng cứ, chưa kiểm hoặc bị bác bỏ dưới điều kiện cụ thể; nếu không biết ghi UNKNOWN. Chưa có hỗ trợ không đồng nghĩa bị bác bỏ; đang điều tra không phải mức chứng cứ; có hỗ trợ chưa chứng minh là nguyên nhân gốc.

### Ma trận diễn tiến — tùy chọn

Chỉ giữ khi nhiều hành vi qua nhiều trạng thái khó đối chiếu từ các bản ghi. Thay/thêm cột theo trạng thái nguồn/runtime thực tế đã định danh; mỗi ô PASS/FAIL cần tiêu chí và dẫn chứng tại ô hoặc bản ghi tương ứng. Dùng NOT TESTED nếu chưa kiểm, UNKNOWN nếu không xác định được, NOT APPLICABLE nếu không áp dụng. Không suy PASS từ việc chưa có báo cáo lỗi. Nếu bản ghi đã rõ, bỏ ma trận.

| Hành vi / tiêu chí | [Mốc nguồn/runtime] | [Mốc nguồn/runtime] |
| --- | --- | --- |
| [Hành vi cần đối chiếu] | [Kết quả + dẫn chứng] | [Kết quả + dẫn chứng] |

## 5. Chẩn đoán hiện tại và giới hạn chứng cứ

- **Hành vi thực sự đã xác minh:** [hành vi/tiêu chí, kết quả, trạng thái chạy/điều kiện và bằng chứng; có thể dẫn tới lần sửa]. Phân biệt kiểm tra tĩnh/build, chạy có kiểm soát và vận hành thực tế; không nâng kết quả mức này thành chứng cứ mức khác.
- **Lỗi gốc và phần chưa giải quyết:** [lỗi gốc còn tồn tại hay đã hết trong phạm vi nào; triệu chứng hiện tại còn mở].
- **Phân loại triệu chứng:** [còn phù hợp lỗi gốc / hồi quy đã xác nhận / nghi là hồi quy / có thể do tương tác / chưa phân loại; căn cứ cho từng triệu chứng cần phân biệt]. Triệu chứng xuất hiện sau bản sửa chưa chứng minh do bản sửa gây ra. Khẳng định hồi quy do bản sửa phải có bằng chứng nhân quả phù hợp hệ thống.
- **Trạng thái nguyên nhân và giả thuyết hiện tại:** [điều đã xác lập, suy luận còn điều kiện; từng giả thuyết cần tiếp tục cùng mức chứng cứ và tham chiếu lần sửa liên quan]. Dùng các phân biệt ở mục 4; không chọn chẩn đoán chỉ vì nó mới nhất.
- **Đường đã bác bỏ còn cần nhớ:** [đường thử, điều kiện bác bỏ và bằng chứng; chỉ giữ khi bỏ đi có nguy cơ lặp hoặc hiểu sai]. Không bác bỏ cả giả thuyết chỉ vì một bản sửa triển khai nó thất bại.
- **Điều chưa biết/giới hạn:** [mâu thuẫn, thiếu bằng chứng hoặc trạng thái không tái dựng được đang hạn chế kết luận].

## 6. Tiếp tục từ đâu và với giới hạn nào

Chỉ điền điều ảnh hưởng bước tiếp theo; dẫn lại mục 1 hoặc 5 thay vì lặp trạng thái.

- **Chướng ngại hiện tại:** [phần đang ngăn nhiệm vụ tiếp nhận; nếu không có, ghi rõ].
- **Phép kiểm phân định tiếp theo:** [câu hỏi cần phân định, bằng chứng còn thiếu, cách kiểm phù hợp và kết quả sẽ thay đổi quyết định nào].
- **Điều kiện cần giữ/kiểm lại:** [nguồn/runtime/cấu hình/đầu vào cần cố định hoặc xác nhận trước khi so sánh].
- **Giới hạn tiếp tục:** [cách sửa thất bại không nên lặp nguyên trạng, bằng chứng cần có trước kết luận hoặc bản sửa tiếp theo, giới hạn quyền của yêu cầu hiện tại].

Khi nhiệm vụ cần tiếp tục debug, kiểm nguồn/runtime hiện tại trước khi dựa vào diễn tiến cũ, đối chiếu những lần sửa liên quan rồi chọn bước có căn cứ trong phạm vi được phép. Không buộc điều tra nguyên nhân gốc nếu nhiệm vụ tiếp nhận không yêu cầu hoặc không cho phép.
