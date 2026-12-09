# Dựng Central Hub trong ChatGPT Project

1. Giải nén ZIP. Giữ nguyên tên file và cây thư mục `Central-Hub-ChatGPT-Project/`.
2. Đặt toàn bộ nội dung `HUB_CI_v2.1.md` vào Project Instructions.
3. Cung cấp 12 file runtime còn lại làm Project Sources: Router, Architecture,
   Catalog, AIS và toàn bộ 8 module dưới `library_modules/`. Giữ tên và đường dẫn
   đã khai báo nếu môi trường cho phép. README, INSTALL và USAGE chỉ là hướng dẫn.
4. Theo hợp đồng hiện hành, tập nguồn được chấp nhận phải cung cấp đúng một binding
   cho mỗi artifact đã ghim. Đối chiếu Module ID, Package ID khi có, runtime role,
   status, version và toàn bộ nội dung với file trong gói. Phải đọc được FULL_FILE;
   kết quả tìm kiếm, tên file hoặc header riêng lẻ chưa đủ.
5. Nếu upload không giữ folder vật lý, giữ tên file chính xác và dùng đường dẫn
   trong Catalog/entrypoint để xác định đúng tệp cần đối chiếu bằng metadata và
   toàn bộ nội dung ở bước 4; đường dẫn không tự cấp danh tính hoặc authority.
   Không tự tạo alias, ID Library, resolver hoặc mapping mới; không
   sửa Router/Catalog để đoán đường dẫn. Chỉ tiếp tục phần việc phụ thuộc khi môi
   trường thực sự phân giải và đọc đầy đủ đúng nguồn. Nếu chưa xác minh được,
   báo binding còn thiếu và chặn phần phụ thuộc theo Router.

Đường dẫn trong ZIP bảo toàn topology nguồn; không tự tạo runtime locator. README
canonical hiện yêu cầu một bản đúng cho mỗi nguồn đã ghim trong tập nguồn được chấp
nhận; không ghim ID Library cá nhân. Quan sát folder Library ở một môi trường cũ
không bảo đảm upload hoặc phân giải trên mọi client.

Cung cấp file không tự kích hoạt module. Hub Router chọn package theo phần việc;
Shopping và Media chỉ đọc lá cần dùng. Hub quyết định nhu cầu bằng chứng và Router
chuyển phần việc tới AIS độc lập. Không nạp tất cả module như một chế độ thường trực.

Sau khi cài, dùng một yêu cầu thật thuộc phạm vi cần thử. Có thể yêu cầu receipt
chẩn đoán như USAGE mô tả để kiểm identity/version, nguồn thực đọc, phần việc được
chọn và blocker. Đối chiếu với file đã cung cấp; receipt do model trả không tự chứng
minh thao tác đọc hoặc tool đã chạy. Ghi nguồn quan sát, môi trường và giới hạn khi
đánh giá. Tác vụ phân phối này không thực hiện các bước cài/kiểm live đó.
